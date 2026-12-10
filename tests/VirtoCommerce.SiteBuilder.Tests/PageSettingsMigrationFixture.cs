using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using VirtoCommerce.ContentModule.Core.Services;
using VirtoCommerce.Platform.Core.Events;
using VirtoCommerce.Platform.Core.Jobs;
using VirtoCommerce.Platform.Core.Security;
using VirtoCommerce.SiteBuilder.Core.GitContent;
using VirtoCommerce.SiteBuilder.Core.Models;
using VirtoCommerce.SiteBuilder.Core.Services;
using VirtoCommerce.SiteBuilder.Core.Theme;
using VirtoCommerce.SiteBuilder.Data.BackgroundJobs;
using VirtoCommerce.SiteBuilder.Data.GitContent;
using VirtoCommerce.SiteBuilder.Data.Models;
using VirtoCommerce.SiteBuilder.Data.Repositories;
using VirtoCommerce.SiteBuilder.Data.Services;
using VirtoCommerce.SiteBuilder.Data.Theme;
using VirtoCommerce.SiteBuilder.Data.Validation;
using VirtoCommerce.StoreModule.Core.Model;
using VirtoCommerce.StoreModule.Core.Services;
using Xunit;

namespace VirtoCommerce.SiteBuilder.Tests;

internal sealed class PageSettingsMigrationFixture : IAsyncDisposable
{
    public const string StoreId = "s1";
    public const string BaseBranch = "dev";
    public const string Repository = "o/r";
    public const string ReadyCatalog = """{ "sections": { "breadcrumbs": {}, "page-heading": {} } }""";

    private readonly SqliteConnection _anchor;
    private readonly string _connectionString;

    private PageSettingsMigrationFixture(string connectionString, SqliteConnection anchor)
    {
        _connectionString = connectionString;
        _anchor = anchor;
        Lock = new InProcessDistributedLock();
        Jobs = new Mock<IBackgroundJob>();
        Jobs.Setup(x => x.Enqueue<PageSettingsMigrationJob>(It.IsAny<object>(), It.IsAny<EnqueueOptions>(), It.IsAny<CancellationToken>()))
            .Callback((object payload, EnqueueOptions _, CancellationToken _) => Payloads.Add((PageSettingsMigrationJobPayload)payload))
            .ReturnsAsync("job");
    }

    public FakeBlobStorage Blobs { get; } = new();
    public FakeRepository Git { get; } = new();
    public PathHistory GitHistory { get; } = new();
    public RecordingContentHistory History { get; } = new();
    public InProcessDistributedLock Lock { get; }
    public Mock<IBackgroundJob> Jobs { get; }
    public List<PageSettingsMigrationJobPayload> Payloads { get; } = [];
    public HookedEvents PageEvents { get; } = new();
    public IGitContentPolicy Policy { get; set; } = new FakeGitContentPolicy(enabled: false);
    public IAuthorizationService Authorization { get; set; } = new FakeAuthorizationService(allowed: true);
    public string Catalog { get; set; } = ReadyCatalog;
    public IStoreService Stores { get; set; } = new FakeStoreService(new Store { Id = StoreId, Name = StoreId });

    /// <summary>The user the platform resolves for a request: under login on behalf, the operator rather than <see cref="User"/>.</summary>
    public string CurrentUserName { get; set; } = "anna";

    /// <summary>Between the backup of a document and its write.</summary>
    public Action AfterBackup { get; set; }

    /// <summary>Between the read of a page group and its write.</summary>
    public Func<string, Task> BeforeReplace { get; set; }

    public IContentPathResolver PathResolver { get; set; }
    public ClaimsPrincipal User { get; } = new(new ClaimsIdentity([new Claim(ClaimTypes.Name, "anna"), new Claim(ClaimTypes.Email, "anna@example.com")], "test"));

    public static async Task<PageSettingsMigrationFixture> CreateAsync()
    {
        var connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = $"migration-{Guid.NewGuid():N}",
            Mode = SqliteOpenMode.Memory,
            Cache = SqliteCacheMode.Shared,
            DefaultTimeout = 10,
        }.ToString();
        var anchor = new SqliteConnection(connectionString);
        await anchor.OpenAsync(TestContext.Current.CancellationToken);
        var fixture = new PageSettingsMigrationFixture(connectionString, anchor);
        await using var context = fixture.CreateContext();
        await context.Database.EnsureCreatedAsync(TestContext.Current.CancellationToken);

        return fixture;
    }

    public ValueTask DisposeAsync() => _anchor.DisposeAsync();

    public SiteBuilderDbContext CreateContext() => new(new DbContextOptionsBuilder<SiteBuilderDbContext>().UseSqlite(_connectionString).Options);

    public SiteBuilderRepository CreateRepository() => new(CreateContext());

    public GroupedPageService CreatePages() =>
        new(CreateRepository, () => throw new NotSupportedException(), new TestPlatformMemoryCache(), PageEvents, NullLogger<GroupedPageService>.Instance);

    public PageSettingsMigrationRunService CreateRunService() => new HookedRunService(CreateRepository, Lock, AfterBackup);

    public PageSettingsMigrationRunner CreateRunner()
    {
        var options = Options.Create(new GitContentOptions { Enabled = true, Organization = "o", Token = "t", BaseBranch = BaseBranch });
        var connection = GitHubConnections.CreateService(options.Value);
        var paths = PathResolver ?? Blobs;
        var live = new GitLivePageService(Git, GitHistory, connection, paths, Blobs, Blobs, Blobs);
        var runService = CreateRunService();
        var databasePages = new PageSettingsMigrationDatabasePages(CreateRepository, new HookedReplacement(CreatePages(), BeforeReplace), runService,
            NullLogger<PageSettingsMigrationDatabasePages>.Instance);
        var filePages = new PageSettingsMigrationFilePages(Policy, Git, GitHistory, live, connection, options, paths, Blobs, Blobs, Blobs, runService,
            NullLogger<PageSettingsMigrationFilePages>.Instance);

        return new PageSettingsMigrationRunner(runService, databasePages, filePages, History,
            new ThemeStorageFactory(Blobs.StoreService, Blobs, Blobs, Blobs, TestServices.ThemeMigration()), Blobs, Blobs, NullLogger<PageSettingsMigrationRunner>.Instance);
    }

    public PageSettingsMigrationOperationService CreateOperations()
    {
        ISchemaCatalogService catalogs = Catalog == null ? new TestServices.NoSchemaCatalogs() : new TestServices.CurrentSchemaCatalog(Catalog);

        return new PageSettingsMigrationOperationService(Authorization, new SiteBuilderStoreRequestValidator(Stores), RequestValidators.MigrationDocuments(StoreId),
            Stores, catalogs, CreateRunService(), CreateRunner(), Jobs.Object, Mock.Of<IUserNameResolver>(x => x.GetCurrentUserName() == CurrentUserName));
    }

    public Task<SiteBuilderOperationResult<PageSettingsMigrationRun>> StartAsync(bool dryRun = false) =>
        CreateOperations().StartAsync(new PageSettingsMigrationOperationRequest { StoreId = StoreId, DryRun = dryRun }, User, TestContext.Current.CancellationToken);

    public Task<SiteBuilderOperationResult<PageSettingsMigrationRun>> StartRollbackAsync() =>
        CreateOperations().RollbackAsync(new SiteBuilderOperationRequest { StoreId = StoreId }, User, TestContext.Current.CancellationToken);

    public async Task<PageSettingsMigrationStatus> GetStatusAsync()
    {
        var result = await CreateOperations().GetStatusAsync(new SiteBuilderOperationRequest { StoreId = StoreId }, User, TestContext.Current.CancellationToken);
        Assert.True(result.Succeeded);

        return result.Value;
    }

    public Task ExecuteJobAsync(CancellationToken cancellationToken = default) =>
        new PageSettingsMigrationJob(CreateRunner(), Mock.Of<IUserNameResolver>()).Execute(Payloads[^1], context: null, cancellationToken);

    public Task<(PageSettingsMigrationRun Run, IList<PageSettingsMigrationDocument> Documents)> CheckAsync() => RunAsync(() => StartAsync(dryRun: true));

    public Task<(PageSettingsMigrationRun Run, IList<PageSettingsMigrationDocument> Documents)> MoveAsync() => RunAsync(() => StartAsync());

    public Task<(PageSettingsMigrationRun Run, IList<PageSettingsMigrationDocument> Documents)> RollbackAsync() => RunAsync(StartRollbackAsync);

    private async Task<(PageSettingsMigrationRun Run, IList<PageSettingsMigrationDocument> Documents)> RunAsync(
        Func<Task<SiteBuilderOperationResult<PageSettingsMigrationRun>>> start)
    {
        var started = await start();
        Assert.True(started.Succeeded, started.Error);
        await ExecuteJobAsync(TestContext.Current.CancellationToken);
        var run = (await GetStatusAsync()).Run;
        Assert.Equal(started.Value.Id, run.Id);

        return (run, await CreateRunService().GetDocumentsAsync(StoreId, run.Id, TestContext.Current.CancellationToken));
    }

    /// <param name="pages">Their statuses and contents; a page's id is the group's id and its status.</param>
    public async Task AddGroupAsync(string id, params (string Status, string Content)[] pages)
    {
        await using var context = CreateContext();
        var now = DateTime.UtcNow.AddDays(-1);
        context.Add(new GroupedSiteBuilderPageEntity
        {
            Id = id,
            StoreId = StoreId,
            Name = $"Page {id}",
            Permalink = $"/{id}",
            CultureName = "en-US",
            CreatedDate = now,
        });
        context.AddRange(pages.Select((x, i) => new SiteBuilderPageEntity
        {
            Id = $"{id}-{x.Status}",
            GroupId = id,
            StoreId = StoreId,
            Status = x.Status,
            CreatedDate = now.AddMinutes(i),
            ModifiedDate = now.AddMinutes(i),
            Content = new SiteBuilderContentEntity { Id = $"{id}-{x.Status}", PageContent = x.Content },
        }));
        await context.SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    public async Task<string> ReadPageAsync(string pageId)
    {
        await using var context = CreateContext();

        return await context.Set<SiteBuilderContentEntity>().Where(x => x.Id == pageId).Select(x => x.PageContent)
            .SingleOrDefaultAsync(TestContext.Current.CancellationToken);
    }

    public async Task WritePageAsync(string pageId, string content)
    {
        await using var context = CreateContext();
        await context.Set<SiteBuilderContentEntity>().Where(x => x.Id == pageId)
            .ExecuteUpdateAsync(x => x.SetProperty(page => page.PageContent, content), TestContext.Current.CancellationToken);
    }

    public async Task UpdateRunAsync(string runId, PageSettingsMigrationState state, DateTime heartbeat)
    {
        await using var context = CreateContext();
        await context.Set<PageSettingsMigrationRunEntity>().Where(x => x.Id == runId)
            .ExecuteUpdateAsync(x => x.SetProperty(run => run.State, state.ToString()).SetProperty(run => run.HeartbeatDate, heartbeat),
                TestContext.Current.CancellationToken);
    }

    /// <summary>Calls back before a save commits, as an editor who saves in between would.</summary>
    public sealed class HookedEvents : IEventPublisher
    {
        public List<IEvent> Events { get; } = [];

        public Action<IEvent> OnPublish { get; set; }

        public Task Publish<T>(T @event, CancellationToken cancellationToken = default) where T : IEvent
        {
            Events.Add(@event);
            OnPublish?.Invoke(@event);
            return Task.CompletedTask;
        }
    }

    private sealed class HookedRunService(Func<IPageSettingsMigrationRepository> repositoryFactory, InProcessDistributedLock distributedLock, Action afterBackup)
        : PageSettingsMigrationRunService(repositoryFactory, distributedLock)
    {
        public override async Task<IList<string>> AddBackupsAsync(string runId, IEnumerable<PageSettingsMigrationBackupWrite> documents,
            CancellationToken cancellationToken)
        {
            var ids = await base.AddBackupsAsync(runId, documents, cancellationToken);
            afterBackup?.Invoke();

            return ids;
        }
    }

    private sealed class HookedReplacement(IGroupedPageContentReplacementService inner, Func<string, Task> beforeReplace) : IGroupedPageContentReplacementService
    {
        public async Task ReplaceContentAsync(string storeId, string groupId, IList<GroupedPageContentReplacement> replacements,
            CancellationToken cancellationToken = default)
        {
            if (beforeReplace != null)
            {
                await beforeReplace(groupId);
            }

            await inner.ReplaceContentAsync(storeId, groupId, replacements, cancellationToken);
        }
    }

    public sealed class PathHistory : IGitContentHistory
    {
        public Dictionary<string, GitPageHistory> Histories { get; } = [];

        public Exception Failure { get; set; }

        public Task<GitPageHistory> GetHistoryAsync(string repository, string repoPath, GitHistoryQuery query, CancellationToken cancellationToken = default) =>
            Failure == null ? Task.FromResult(Histories.GetValueOrDefault(repoPath) ?? new GitPageHistory()) : Task.FromException<GitPageHistory>(Failure);

        public void Invalidate(string repository, string repoPath) { }
    }

    public sealed class FakeRepository : IGitContentRepository
    {
        public Dictionary<(string Path, string Ref), string> Files { get; } = [];

        public List<(string Path, string Branch, string Content, string Message, GitCommitAuthor Author)> Commits { get; } = [];

        public string BaseHead { get; set; } = "head";

        public Action BeforeCommit { get; set; }

        public Task<string> ReadFileAsync(string repository, string path, string gitRef, CancellationToken cancellationToken = default) =>
            Task.FromResult(Files.GetValueOrDefault((path, gitRef)));

        public Task<string> GetBranchHeadShaAsync(string repository, string branch, CancellationToken cancellationToken = default) => Task.FromResult(BaseHead);

        public void InvalidateRead(string repository, string path, string gitRef) { }

        public async Task<string> CommitFileIfUnchangedAsync(string repository, string path, string content, string branch, string message, GitCommitAuthor author,
            Func<string, Task<bool>> isExpected, CancellationToken cancellationToken = default)
        {
            BeforeCommit?.Invoke();
            if (!await isExpected(Files.GetValueOrDefault((path, branch))))
            {
                throw new SiteBuilderContentConflictException();
            }

            Files[(path, branch)] = content;
            Commits.Add((path, branch, content, message, author));
            return "sha";
        }

        public Task CreateBranchAsync(string repository, string branch, string fromRef, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task SetBranchAsync(string repository, string branch, string sha, string pagePath, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task DeleteBranchAsync(string repository, string branch, string pagePath, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<string> CommitFileAsync(string repository, string path, string content, string branch, string message, GitCommitAuthor author,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<string> DeleteFileAsync(string repository, string path, string branch, string message, GitCommitAuthor author,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }
}
