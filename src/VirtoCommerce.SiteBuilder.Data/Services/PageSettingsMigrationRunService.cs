using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using VirtoCommerce.SiteBuilder.Core.Models;
using VirtoCommerce.SiteBuilder.Data.Models;
using VirtoCommerce.SiteBuilder.Data.Repositories;
using VirtoCommerce.Platform.Core.Common;
using VirtoCommerce.Platform.Core.DistributedLock;

namespace VirtoCommerce.SiteBuilder.Data.Services;

/// <summary>Keeps the runs of the page settings move, one active run per store at a time, and the originals of what they wrote.</summary>
public class PageSettingsMigrationRunService(Func<IPageSettingsMigrationRepository> repositoryFactory, IDistributedLock distributedLock)
{
    /// <summary>For how long a run may tell nothing before it counts as interrupted.</summary>
    public static readonly TimeSpan SilenceLimit = TimeSpan.FromMinutes(10);

    /// <summary>Azure Blob Storage reports when a blob changed in whole seconds, dropping the fraction.</summary>
    private static readonly TimeSpan _storageTimePrecision = TimeSpan.FromSeconds(1);

    private static readonly TimeSpan _lockTimeout = TimeSpan.FromSeconds(30);

    private static readonly JsonSerializerOptions _jsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private static readonly string[] _activeStates = [nameof(PageSettingsMigrationState.Queued), nameof(PageSettingsMigrationState.Running)];

    public static bool IsActive(PageSettingsMigrationRun run) => run?.State is PageSettingsMigrationState.Queued or PageSettingsMigrationState.Running;

    /// <summary>Whoever decides by the runs of the store what to start or to claim does it in here.</summary>
    public virtual Task<T> ExecuteExclusiveAsync<T>(string storeId, Func<Task<T>> operation, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(storeId);

        return distributedLock.ExecuteAsync($"sitebuilder:page-settings-migration:{storeId.ToLowerInvariant()}", _ => operation(), _lockTimeout,
            cancellationToken);
    }

    public virtual async Task<PageSettingsMigrationRun> GetLatestAsync(string storeId, CancellationToken cancellationToken)
    {
        using var repository = repositoryFactory();

        // without the report, which can be megabytes
        var entity = await repository.PageSettingsMigrationRuns.AsNoTracking()
            .Where(x => x.StoreId == storeId)
            .OrderByDescending(x => x.CreatedDate)
            .Select(x => new PageSettingsMigrationRunEntity
            {
                Id = x.Id,
                Action = x.Action,
                State = x.State,
                CreatedBy = x.CreatedBy,
                CreatedDate = x.CreatedDate,
                HeartbeatDate = x.HeartbeatDate,
                FinishedDate = x.FinishedDate,
                ProcessedCount = x.ProcessedCount,
                TotalCount = x.TotalCount,
                Error = x.Error,
                Summary = x.Summary,
            })
            .FirstOrDefaultAsync(cancellationToken);

        return entity == null ? null : ToModel(entity);
    }

    /// <returns><c>null</c> when the store has no such run.</returns>
    public virtual async Task<IList<PageSettingsMigrationDocument>> GetDocumentsAsync(string storeId, string runId, CancellationToken cancellationToken)
    {
        using var repository = repositoryFactory();
        var run = await repository.PageSettingsMigrationRuns.AsNoTracking()
            .Where(x => x.Id == runId && x.StoreId == storeId)
            .Select(x => new { x.Report })
            .FirstOrDefaultAsync(cancellationToken);

        if (run == null)
        {
            return null;
        }

        return string.IsNullOrEmpty(run.Report) ? [] : JsonSerializer.Deserialize<List<PageSettingsMigrationDocument>>(run.Report, _jsonOptions);
    }

    public virtual async Task<PageSettingsMigrationRun> CreateAsync(string storeId, PageSettingsMigrationAction action, string userName,
        CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        var entity = new PageSettingsMigrationRunEntity
        {
            Id = Guid.NewGuid().ToString("N"),
            StoreId = storeId,
            Action = action.ToString(),
            State = nameof(PageSettingsMigrationState.Queued),
            CreatedBy = userName,
            CreatedDate = now,
            HeartbeatDate = now,
        };

        using var repository = repositoryFactory();
        repository.Add(entity);
        await repository.UnitOfWork.CommitAsync();

        return ToModel(entity);
    }

    public virtual async Task DeleteAsync(string runId, CancellationToken cancellationToken)
    {
        using var repository = repositoryFactory();
        await repository.PageSettingsMigrationRuns.Where(x => x.Id == runId).ExecuteDeleteAsync(cancellationToken);
    }

    /// <returns>
    /// <c>false</c> when the run is not to be executed: it was executed already, or waited for so long that it counts as interrupted and another one
    /// may have started.
    /// </returns>
    public virtual Task<bool> TryClaimAsync(string storeId, string runId, CancellationToken cancellationToken)
    {
        return ExecuteExclusiveAsync(storeId, async () =>
        {
            var now = DateTime.UtcNow;
            var oldestAlive = now - SilenceLimit;

            using var repository = repositoryFactory();
            var claimed = await repository.PageSettingsMigrationRuns
                .Where(x => x.Id == runId && x.State == nameof(PageSettingsMigrationState.Queued) && x.HeartbeatDate > oldestAlive)
                .ExecuteUpdateAsync(x => x
                    .SetProperty(run => run.State, nameof(PageSettingsMigrationState.Running))
                    .SetProperty(run => run.HeartbeatDate, now), cancellationToken);

            return claimed > 0;
        }, cancellationToken);
    }

    /// <param name="documents"><c>null</c> keeps the stored report.</param>
    /// <returns><c>false</c> when the run counts as interrupted by now, so that another one may have started: it has to stop.</returns>
    public virtual Task<bool> SaveProgressAsync(PageSettingsMigrationRun run, IList<PageSettingsMigrationDocument> documents,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(run);

        return SaveProgressInternalAsync(run, documents, cancellationToken);
    }

    private async Task<bool> SaveProgressInternalAsync(PageSettingsMigrationRun run, IList<PageSettingsMigrationDocument> documents,
        CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        var oldestAlive = now - SilenceLimit;
        var summary = SerializeSummary(run);

        using var repository = repositoryFactory();
        var alive = repository.PageSettingsMigrationRuns.Where(x => x.Id == run.Id && _activeStates.Contains(x.State) && x.HeartbeatDate > oldestAlive);
        var saved = await alive.ExecuteUpdateAsync(x => x
            .SetProperty(entity => entity.HeartbeatDate, now)
            .SetProperty(entity => entity.ProcessedCount, run.ProcessedCount)
            .SetProperty(entity => entity.TotalCount, run.TotalCount)
            .SetProperty(entity => entity.Summary, summary), cancellationToken);

        if (saved > 0 && documents != null)
        {
            var report = JsonSerializer.Serialize(documents, _jsonOptions);
            await alive.ExecuteUpdateAsync(x => x.SetProperty(entity => entity.Report, report), cancellationToken);
        }

        return saved > 0;
    }

    public virtual Task FinishAsync(PageSettingsMigrationRun run, PageSettingsMigrationState state, IList<PageSettingsMigrationDocument> documents,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(run);

        return FinishInternalAsync(run, state, documents, cancellationToken);
    }

    private async Task FinishInternalAsync(PageSettingsMigrationRun run, PageSettingsMigrationState state, IList<PageSettingsMigrationDocument> documents,
        CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        var summary = SerializeSummary(run);
        var report = JsonSerializer.Serialize(documents, _jsonOptions);

        using var repository = repositoryFactory();
        await repository.PageSettingsMigrationRuns.Where(x => x.Id == run.Id).ExecuteUpdateAsync(x => x
            .SetProperty(entity => entity.State, state.ToString())
            .SetProperty(entity => entity.HeartbeatDate, now)
            .SetProperty(entity => entity.FinishedDate, now)
            .SetProperty(entity => entity.ProcessedCount, run.ProcessedCount)
            .SetProperty(entity => entity.TotalCount, run.TotalCount)
            .SetProperty(entity => entity.Error, run.Error)
            .SetProperty(entity => entity.Summary, summary)
            .SetProperty(entity => entity.Report, report), cancellationToken);
    }

    /// <summary>The backups a rollback covers: those of the store since its last completed rollback, newest first.</summary>
    public virtual async Task<IList<PageSettingsMigrationBackup>> GetBackupsAsync(string storeId, CancellationToken cancellationToken)
    {
        using var repository = repositoryFactory();
        var backups = await (await GetCoveredBackupsAsync(repository, storeId, cancellationToken))
            .Select(x => new { x.Id, x.Kind, x.DocumentId, x.Version, x.WrittenContentVersion })
            .ToListAsync(cancellationToken);

        return backups
            .Select(x => new PageSettingsMigrationBackup(x.Id, Enum.Parse<PageSettingsMigrationKind>(x.Kind), x.DocumentId,
                Enum.Parse<PageSettingsMigrationVersion>(x.Version), x.WrittenContentVersion))
            .ToList();
    }

    public virtual async Task<bool> HasBackupsAsync(string storeId, CancellationToken cancellationToken)
    {
        using var repository = repositoryFactory();

        return await (await GetCoveredBackupsAsync(repository, storeId, cancellationToken)).AnyAsync(cancellationToken);
    }

    /// <summary>Whether a move or a rollback that a rollback covers was running at the time.</summary>
    public virtual async Task<bool> WasRunningAtAsync(string storeId, DateTime time, string excludedRunId, CancellationToken cancellationToken)
    {
        var oldestAlive = time - SilenceLimit;
        var latestStart = time.Ticks % _storageTimePrecision.Ticks == 0 ? time + _storageTimePrecision : time.AddTicks(1);
        using var repository = repositoryFactory();

        return await (await GetCoveredRunsAsync(repository, storeId, cancellationToken))
            .Where(x => x.Id != excludedRunId && x.Action != nameof(PageSettingsMigrationAction.Check) && x.CreatedDate < latestStart)
            .AnyAsync(x => x.FinishedDate != null ? x.FinishedDate >= time : x.HeartbeatDate >= oldestAlive, cancellationToken);
    }

    public virtual async Task<IDictionary<string, string>> GetOriginalContentsAsync(IEnumerable<string> backupIds, CancellationToken cancellationToken)
    {
        var ids = backupIds.ToArray();
        using var repository = repositoryFactory();

        return await repository.PageSettingsMigrationBackups.AsNoTracking()
            .Where(x => ids.Contains(x.Id))
            .ToDictionaryAsync(x => x.Id, x => x.OriginalContent, cancellationToken);
    }

    /// <summary>Before the document is written, so that whatever a dying run wrote can be rolled back.</summary>
    /// <returns>The ids of the backups, in order.</returns>
    public virtual async Task<IList<string>> AddBackupsAsync(string runId, IEnumerable<PageSettingsMigrationBackupWrite> documents,
        CancellationToken cancellationToken)
    {
        using var repository = repositoryFactory();
        var ids = new List<string>();
        foreach (var document in documents)
        {
            var entity = new PageSettingsMigrationBackupEntity
            {
                Id = Guid.NewGuid().ToString("N"),
                RunId = runId,
                Kind = document.Kind.ToString(),
                DocumentId = document.DocumentId,
                Version = document.Version.ToString(),
                OriginalContent = document.OriginalContent,
                WrittenContentVersion = PageSettingsMigrationContent.GetContentVersion(document.WrittenContent),
            };
            repository.Add(entity);
            ids.Add(entity.Id);
        }

        await repository.UnitOfWork.CommitAsync();

        return ids;
    }

    /// <summary>Of documents that were not written after all: a rollback would report them as edited.</summary>
    public virtual async Task DeleteBackupsAsync(IList<string> ids, CancellationToken cancellationToken)
    {
        using var repository = repositoryFactory();
        await repository.PageSettingsMigrationBackups.Where(x => ids.Contains(x.Id)).ExecuteDeleteAsync(cancellationToken);
    }

    private static async Task<IQueryable<PageSettingsMigrationBackupEntity>> GetCoveredBackupsAsync(IPageSettingsMigrationRepository repository, string storeId,
        CancellationToken cancellationToken)
    {
        var runs = await GetCoveredRunsAsync(repository, storeId, cancellationToken);

        return repository.PageSettingsMigrationBackups.AsNoTracking()
            .Join(runs, backup => backup.RunId, run => run.Id, (backup, run) => new { Backup = backup, run.CreatedDate })
            .OrderByDescending(x => x.CreatedDate)
            .ThenBy(x => x.Backup.Id)
            .Select(x => x.Backup);
    }

    /// <summary>The runs of the store since its last completed rollback.</summary>
    private static async Task<IQueryable<PageSettingsMigrationRunEntity>> GetCoveredRunsAsync(IPageSettingsMigrationRepository repository, string storeId,
        CancellationToken cancellationToken)
    {
        var lastRollback = await repository.PageSettingsMigrationRuns
            .Where(x => x.StoreId == storeId && x.Action == nameof(PageSettingsMigrationAction.Rollback) && x.State == nameof(PageSettingsMigrationState.Completed))
            .MaxAsync(x => (DateTime?)x.CreatedDate, cancellationToken);

        var runs = repository.PageSettingsMigrationRuns.AsNoTracking().Where(x => x.StoreId == storeId);

        return lastRollback == null ? runs : runs.Where(x => x.CreatedDate > lastRollback);
    }

    private static PageSettingsMigrationRun ToModel(PageSettingsMigrationRunEntity entity)
    {
        var summary = string.IsNullOrEmpty(entity.Summary) ? new RunSummary() : JsonSerializer.Deserialize<RunSummary>(entity.Summary, _jsonOptions);
        var run = entity.ToModel(AbstractTypeFactory<PageSettingsMigrationRun>.TryCreateInstance());
        run.HasProductTemplate = summary.HasProductTemplate;
        run.Totals = summary.Totals ?? AbstractTypeFactory<PageSettingsMigrationTotals>.TryCreateInstance();

        if (IsActive(run) && entity.HeartbeatDate <= DateTime.UtcNow - SilenceLimit)
        {
            run.State = PageSettingsMigrationState.Interrupted;
        }

        return run;
    }

    private static string SerializeSummary(PageSettingsMigrationRun run) =>
        JsonSerializer.Serialize(new RunSummary { HasProductTemplate = run.HasProductTemplate, Totals = run.Totals }, _jsonOptions);

    private sealed class RunSummary
    {
        public bool HasProductTemplate { get; set; }

        public PageSettingsMigrationTotals Totals { get; set; }
    }
}
