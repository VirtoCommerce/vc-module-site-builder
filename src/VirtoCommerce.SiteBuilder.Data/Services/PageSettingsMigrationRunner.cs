using System.Security.Claims;
using Microsoft.Extensions.Logging;
using VirtoCommerce.SiteBuilder.Core;
using VirtoCommerce.SiteBuilder.Core.History;
using VirtoCommerce.SiteBuilder.Core.Models;
using VirtoCommerce.SiteBuilder.Core.Theme;

namespace VirtoCommerce.SiteBuilder.Data.Services;

/// <summary>Executes a queued run page by page: a page that fails is reported and never stops it.</summary>
public class PageSettingsMigrationRunner(
    PageSettingsMigrationRunStore runStore,
    PageSettingsMigrationDatabasePages databasePages,
    PageSettingsMigrationFilePages filePages,
    IContentHistory contentHistory,
    IThemeStorageFactory themeStorageFactory,
    ILogger<PageSettingsMigrationRunner> logger)
{
    /// <summary>The product template of Page Builder, which the storefront does not read: publishing it could change every product page.</summary>
    private const string ProductTemplateFile = "content/templates/product.json";

    private const string UnexpectedError = "The run stopped on an unexpected error, which the platform log has.";

    private static readonly TimeSpan _progressInterval = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan _reportInterval = TimeSpan.FromSeconds(30);

    public virtual async Task RunAsync(string storeId, string runId, PageSettingsMigrationAction action, ClaimsPrincipal user, CancellationToken cancellationToken)
    {
        if (!await runStore.TryClaimAsync(storeId, runId, cancellationToken))
        {
            logger.LogWarning("Page settings run {RunId} of store {StoreId} was not executed: it is not queued any more, or waited for too long.", runId, storeId);
            return;
        }

        var run = new PageSettingsMigrationRun { Id = runId, Action = action };
        var documents = new List<PageSettingsMigrationDocument>();
        try
        {
            var context = CreateContext(storeId, runId, action, user);
            var pages = await ListPagesAsync(context, run, cancellationToken);
            if (!await ProcessAsync(context, run, pages, documents, cancellationToken))
            {
                logger.LogWarning("Page settings run {RunId} of store {StoreId} stopped: it was silent for so long that another one may have started.", runId, storeId);
                await runStore.FinishAsync(run, PageSettingsMigrationState.Interrupted, documents);
                return;
            }

            await runStore.FinishAsync(run, GetFinalState(run), documents);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            await runStore.FinishAsync(run, PageSettingsMigrationState.Interrupted, documents);
            throw;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Page settings run {RunId} of store {StoreId} failed.", runId, storeId);
            run.Error = UnexpectedError;
            await runStore.FinishAsync(run, PageSettingsMigrationState.Failed, documents);
        }
    }

    /// <summary>What a rollback would do now, without a run.</summary>
    public virtual async Task<PageSettingsMigrationTotals> PreviewRollbackAsync(string storeId, ClaimsPrincipal user, CancellationToken cancellationToken)
    {
        var context = new PageSettingsMigrationContext(storeId, RunId: null, DryRun: true, user, History: null);
        var backups = await runStore.GetBackupsAsync(storeId, cancellationToken);
        var totals = new PageSettingsMigrationTotals();
        // the database pages in batches: this answers a request
        foreach (var document in await databasePages.PreviewRestoreAsync(await databasePages.ListBackedUpAsync(backups, cancellationToken), cancellationToken))
        {
            totals.Add(document);
        }

        foreach (var page in await ListBackedUpFilePagesAsync(context, new PageSettingsMigrationRun(), backups, cancellationToken))
        {
            foreach (var document in await ProcessPageAsync(context, page, cancellationToken))
            {
                totals.Add(document);
            }
        }

        return totals;
    }

    private PageSettingsMigrationContext CreateContext(string storeId, string runId, PageSettingsMigrationAction action, ClaimsPrincipal user)
    {
        var summary = action == PageSettingsMigrationAction.Rollback
            ? ModuleConstants.GitHistory.PageSettingsRolledBackSummary
            : ModuleConstants.GitHistory.PageSettingsMovedSummary;

        return new PageSettingsMigrationContext(storeId, runId, DryRun: action == PageSettingsMigrationAction.Check, user,
            new PageSettingsMigrationHistory(contentHistory, storeId, summary, user));
    }

    /// <summary>Everything is listed before the first page is written, so that a storage that cannot be listed leaves the store as it is.</summary>
    private async Task<IList<PageToProcess>> ListPagesAsync(PageSettingsMigrationContext context, PageSettingsMigrationRun run, CancellationToken cancellationToken)
    {
        run.HasProductTemplate = await HasProductTemplateAsync(context.StoreId);

        return run.Action == PageSettingsMigrationAction.Rollback
            ? await ListBackedUpPagesAsync(context, run, cancellationToken)
            : await ListStorePagesAsync(context, run, cancellationToken);
    }

    private async Task<IList<PageToProcess>> ListStorePagesAsync(PageSettingsMigrationContext context, PageSettingsMigrationRun run,
        CancellationToken cancellationToken)
    {
        var databaseList = await databasePages.ListAsync(context.StoreId, cancellationToken);
        var fileList = await filePages.ListAsync(context.StoreId, cancellationToken);
        var git = await GetGitAsync(context, run, fileList.Count, cancellationToken);

        return
        [
            .. databaseList.Select(x => new PageToProcess(x, () => databasePages.MoveAsync(context, x, cancellationToken))),
            .. fileList.Select(x => new PageToProcess(x, () => filePages.MoveAsync(context, git, x, cancellationToken))),
        ];
    }

    private async Task<IList<PageToProcess>> ListBackedUpPagesAsync(PageSettingsMigrationContext context, PageSettingsMigrationRun run,
        CancellationToken cancellationToken)
    {
        var backups = await runStore.GetBackupsAsync(context.StoreId, cancellationToken);
        var databaseList = await databasePages.ListBackedUpAsync(backups, cancellationToken);

        return
        [
            .. databaseList.Select(x => new PageToProcess(x.Page, () => databasePages.RestoreAsync(context, x.Page, x.Backups, cancellationToken))),
            .. await ListBackedUpFilePagesAsync(context, run, backups, cancellationToken),
        ];
    }

    private async Task<IList<PageToProcess>> ListBackedUpFilePagesAsync(PageSettingsMigrationContext context, PageSettingsMigrationRun run,
        IList<PageSettingsMigrationBackup> backups, CancellationToken cancellationToken)
    {
        var fileList = filePages.ListBackedUp(backups);
        var git = await GetGitAsync(context, run, fileList.Count, cancellationToken);

        return fileList.Select(x => new PageToProcess(x.Page, () => filePages.RestoreAsync(context, git, x.Page, x.Backups, cancellationToken))).ToList();
    }

    private async Task<PageSettingsMigrationGit> GetGitAsync(PageSettingsMigrationContext context, PageSettingsMigrationRun run, int filePageCount,
        CancellationToken cancellationToken)
    {
        if (filePageCount == 0)
        {
            return PageSettingsMigrationGit.None;
        }

        var git = await filePages.GetGitAsync(context.StoreId, cancellationToken);
        if (git.Error != null)
        {
            run.Error = $"The pages stored as files were left as they are, because the store's repository cannot be used: {git.Error}";
        }

        return git;
    }

    /// <returns><c>false</c> when the run has to stop because another one may have started.</returns>
    private async Task<bool> ProcessAsync(PageSettingsMigrationContext context, PageSettingsMigrationRun run, IList<PageToProcess> pages,
        List<PageSettingsMigrationDocument> documents, CancellationToken cancellationToken)
    {
        run.TotalCount = pages.Count;
        var alive = await runStore.SaveProgressAsync(run, documents: null, cancellationToken);
        var progressDate = DateTime.UtcNow;
        var reportDate = progressDate;

        try
        {
            for (var i = 0; alive && i < pages.Count; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var processed = await ProcessPageAsync(context, pages[i], cancellationToken);
                documents.AddRange(processed);
                foreach (var document in processed)
                {
                    run.Totals.Add(document);
                }

                run.ProcessedCount = i + 1;

                var now = DateTime.UtcNow;
                if (now - progressDate >= _progressInterval)
                {
                    var withReport = now - reportDate >= _reportInterval;
                    alive = await runStore.SaveProgressAsync(run, withReport ? documents : null, cancellationToken);
                    progressDate = now;
                    reportDate = withReport ? now : reportDate;
                }
            }
        }
        finally
        {
            // the pages written before a shutdown get their versions too
            await context.History.FlushAsync(CancellationToken.None);
        }

        return alive;
    }

    private async Task<IList<PageSettingsMigrationDocument>> ProcessPageAsync(PageSettingsMigrationContext context, PageToProcess page,
        CancellationToken cancellationToken)
    {
        try
        {
            return await page.Process();
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogError(ex, "The settings of page {PageId} of store {StoreId} could not be processed.", page.Page.Id, context.StoreId);

            return
            [
                PageSettingsMigrationContent.Report(page.Page, PageSettingsMigrationVersion.Published, PageSettingsMigrationOutcome.Failed,
                    PageSettingsMigrationReasons.WriteFailed),
            ];
        }
    }

    /// <summary>A rollback with failures is not completed: its backups stay covered, and it can be run again.</summary>
    private static PageSettingsMigrationState GetFinalState(PageSettingsMigrationRun run)
    {
        if (run.Action != PageSettingsMigrationAction.Rollback || run.Totals.Failed == 0)
        {
            return PageSettingsMigrationState.Completed;
        }

        run.Error ??= "Some pages could not be rolled back. Roll back again to restore them.";

        return PageSettingsMigrationState.Failed;
    }

    private async Task<bool> HasProductTemplateAsync(string storeId)
    {
        try
        {
            var theme = await themeStorageFactory.OpenAsync(storeId);

            return await theme.ExistsAsync(ProductTemplateFile) || await theme.ExistsAsync(theme.GetDraftPath(ProductTemplateFile));
        }
        // only a hint of the report
        catch (Exception ex)
        {
            logger.LogWarning(ex, "The theme of store {StoreId} could not be searched for a product template.", storeId);
            return false;
        }
    }

    private sealed record PageToProcess(PageSettingsMigrationDocument Page, Func<Task<IList<PageSettingsMigrationDocument>>> Process);
}
