using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using VirtoCommerce.SiteBuilder.Core.Models;
using VirtoCommerce.SiteBuilder.Core.Services;
using VirtoCommerce.SiteBuilder.Data.Repositories;
using VirtoCommerce.Platform.Core.Common;
using static VirtoCommerce.SiteBuilder.Core.ModuleConstants.PageStatuses;

namespace VirtoCommerce.SiteBuilder.Data.Services;

/// <summary>
/// Moves and restores the settings of database pages: the drafts and the published contents, each on its own. An archived page is neither read
/// nor written.
/// </summary>
public class PageSettingsMigrationDatabasePages(
    Func<ISiteBuilderRepository> repositoryFactory,
    IGroupedPageContentReplacementService contentReplacementService,
    PageSettingsMigrationRunService runService,
    ILogger<PageSettingsMigrationDatabasePages> logger)
{
    private const int GroupBatchSize = 500;
    /// <summary>Fewer than in a list: every group of a batch is held with its contents and the contents of its backups.</summary>
    private const int ContentBatchSize = 100;
    private const char DocumentIdSeparator = '/';

    /// <summary>The page groups of the store with a draft or a published page.</summary>
    public virtual async Task<IList<PageSettingsMigrationDocument>> ListAsync(string storeId, CancellationToken cancellationToken)
    {
        using var repository = repositoryFactory();
        var groups = await repository.GroupedSiteBuilderPages.AsNoTracking()
            .Where(x => x.StoreId == storeId && x.Pages.Any(page => page.Status == Draft || page.Status == Published))
            .OrderBy(x => x.CreatedDate)
            .ThenBy(x => x.Id)
            .Select(x => new { x.Id, x.Name, x.Permalink, x.CultureName })
            .ToListAsync(cancellationToken);

        return groups.Select(x => Describe(x.Id, x.Name, x.Permalink, x.CultureName)).ToList();
    }

    public virtual Task<IList<PageSettingsMigrationDocument>> MoveAsync(PageSettingsMigrationContext context, PageSettingsMigrationDocument page,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(page);

        return MoveInternalAsync(context, page, cancellationToken);
    }

    private async Task<IList<PageSettingsMigrationDocument>> MoveInternalAsync(PageSettingsMigrationContext context, PageSettingsMigrationDocument page,
        CancellationToken cancellationToken)
    {
        var documents = new List<PageSettingsMigrationDocument>();
        var writes = new List<DatabaseWrite>();
        var contents = await ReadContentsAsync(context.StoreId, page.Id, cancellationToken);
        foreach (var content in contents)
        {
            var conversion = PageSettingsConverter.Convert(content.Content);
            var document = PageSettingsMigrationContent.Report(page, GetVersion(content.Status), conversion);
            documents.Add(document);
            if (conversion.Status == PageSettingsConversionStatus.Converted)
            {
                writes.Add(new DatabaseWrite(content, conversion.Content, document));
            }
        }

        if (context.DryRun || writes.Count == 0)
        {
            return documents;
        }

        var backups = writes.Select(x => new PageSettingsMigrationBackupWrite(PageSettingsMigrationKind.DatabasePage,
            $"{page.Id}{DocumentIdSeparator}{x.Stored.PageId}", GetVersion(x.Stored.Status), x.Stored.Content, x.Content));
        var backupIds = await runService.AddBackupsAsync(context.RunId, backups, cancellationToken);
        if (!await TryWriteAsync(context, page.Id, contents, writes, PageSettingsMigrationReasons.ChangedMeanwhile, cancellationToken))
        {
            // a backup of a document that was not written would make a rollback report it as edited
            await runService.DeleteBackupsAsync(backupIds, CancellationToken.None);
        }

        return documents;
    }

    /// <summary>The backups by page group, and the groups of the store as they are named now.</summary>
    public virtual async Task<IList<PageSettingsMigrationBackedUpPage>> ListBackedUpAsync(string storeId,
        IEnumerable<PageSettingsMigrationBackup> backups, CancellationToken cancellationToken)
    {
        var backupsByGroup = backups
            .Where(x => x.Kind == PageSettingsMigrationKind.DatabasePage)
            .GroupBy(x => x.DocumentId.Split(DocumentIdSeparator)[0], StringComparer.Ordinal)
            .ToDictionary(x => x.Key, IList<PageSettingsMigrationBackup> (x) => x.ToList(), StringComparer.Ordinal);

        var pages = new Dictionary<string, PageSettingsMigrationDocument>(StringComparer.Ordinal);
        using var repository = repositoryFactory();
        foreach (var groupIds in backupsByGroup.Keys.Chunk(GroupBatchSize))
        {
            var groups = await repository.GroupedSiteBuilderPages.AsNoTracking()
                .Where(x => x.StoreId == storeId && groupIds.Contains(x.Id))
                .Select(x => new { x.Id, x.Name, x.Permalink, x.CultureName })
                .ToListAsync(cancellationToken);
            foreach (var group in groups)
            {
                pages[group.Id] = Describe(group.Id, group.Name, group.Permalink, group.CultureName);
            }
        }

        return backupsByGroup
            .Select(x => new PageSettingsMigrationBackedUpPage(
                pages.GetValueOrDefault(x.Key) ?? Describe(x.Key, name: x.Key, permalink: null, cultureName: null), x.Value))
            .ToList();
    }

    public virtual Task<IList<PageSettingsMigrationDocument>> RestoreAsync(PageSettingsMigrationContext context, PageSettingsMigrationDocument page,
        IList<PageSettingsMigrationBackup> backups, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(page);

        return RestoreInternalAsync(context, page, backups, cancellationToken);
    }

    private async Task<IList<PageSettingsMigrationDocument>> RestoreInternalAsync(PageSettingsMigrationContext context, PageSettingsMigrationDocument page,
        IList<PageSettingsMigrationBackup> backups, CancellationToken cancellationToken)
    {
        var originals = await runService.GetOriginalContentsAsync(backups.Select(x => x.Id), cancellationToken);
        var contents = await ReadContentsAsync(context.StoreId, page.Id, cancellationToken);
        var (documents, writes) = FindOriginals(page, backups, originals, contents);

        if (!context.DryRun && writes.Count > 0)
        {
            await TryWriteAsync(context, page.Id, contents, writes, PageSettingsMigrationReasons.EditedSince, cancellationToken);
        }

        return documents;
    }

    /// <summary>What a rollback would do to the page groups, read a batch of groups at a time.</summary>
    public virtual Task<IList<PageSettingsMigrationDocument>> PreviewRestoreAsync(string storeId,
        IList<PageSettingsMigrationBackedUpPage> groups, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(groups);

        return PreviewRestoreInternalAsync(storeId, groups, cancellationToken);
    }

    private async Task<IList<PageSettingsMigrationDocument>> PreviewRestoreInternalAsync(string storeId,
        IList<PageSettingsMigrationBackedUpPage> groups, CancellationToken cancellationToken)
    {
        var documents = new List<PageSettingsMigrationDocument>();
        foreach (var batch in groups.Chunk(ContentBatchSize))
        {
            var originals = await runService.GetOriginalContentsAsync(batch.SelectMany(x => x.Backups).Select(x => x.Id), cancellationToken);
            var contents = await ReadContentsAsync(storeId, batch.Select(x => x.Page.Id).ToArray(), cancellationToken);
            foreach (var (page, backups) in batch)
            {
                documents.AddRange(FindOriginals(page, backups, originals, contents[page.Id].ToList()).Documents);
            }
        }

        return documents;
    }

    private static (List<PageSettingsMigrationDocument> Documents, List<DatabaseWrite> Writes) FindOriginals(PageSettingsMigrationDocument page,
        IList<PageSettingsMigrationBackup> backups, IDictionary<string, string> originals, IList<DatabaseContent> contents)
    {
        var documents = new List<PageSettingsMigrationDocument>();
        var writes = new List<DatabaseWrite>();
        foreach (var pageBackups in backups.GroupBy(x => x.DocumentId, StringComparer.Ordinal))
        {
            var stored = contents.FirstOrDefault(x => $"{page.Id}{DocumentIdSeparator}{x.PageId}" == pageBackups.Key);
            if (stored == null)
            {
                // publishing an edit replaces the published version, while the page itself is still there
                documents.Add(PageSettingsMigrationContent.Report(page, pageBackups.First().Version, PageSettingsMigrationOutcome.Skipped,
                    contents.Count > 0 ? PageSettingsMigrationReasons.EditedSince : PageSettingsMigrationReasons.DocumentGone));
                continue;
            }

            var outcome = PageSettingsMigrationContent.FindOriginal(stored.Content, pageBackups, originals, out var original);
            var document = PageSettingsMigrationContent.Report(page, GetVersion(stored.Status), outcome,
                outcome == PageSettingsMigrationOutcome.Skipped ? PageSettingsMigrationReasons.EditedSince : null);
            documents.Add(document);
            if (outcome == PageSettingsMigrationOutcome.Changed)
            {
                writes.Add(new DatabaseWrite(stored, original, document));
            }
        }

        return (documents, writes);
    }

    /// <returns><c>false</c> when the documents changed since they were read and nothing was written.</returns>
    private async Task<bool> TryWriteAsync(PageSettingsMigrationContext context, string groupId, IList<DatabaseContent> contents, List<DatabaseWrite> writes,
        string conflictReason, CancellationToken cancellationToken)
    {
        try
        {
            await contentReplacementService.ReplaceContentAsync(groupId,
                writes.Select(x => new GroupedPageContentReplacement(x.Stored.PageId, x.Stored.Status, x.Stored.Content, x.Content)).ToList(), cancellationToken);
        }
        catch (SiteBuilderContentConflictException)
        {
            writes.ForEach(x => PageSettingsMigrationContent.Refuse(x.Document, PageSettingsMigrationOutcome.Skipped, conflictReason));
            return false;
        }
        // it may have been written before it failed, for example by an event handler, so the backups stay
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogError(ex, "The page settings of page group {GroupId} of store {StoreId} could not be written.", groupId, context.StoreId);
            writes.ForEach(x => PageSettingsMigrationContent.Refuse(x.Document, PageSettingsMigrationOutcome.Failed, PageSettingsMigrationReasons.WriteFailed));
            return true;
        }

        await context.History.AddAsync(groupId,
            writes.Find(x => x.Stored.Status == Published)?.Content,
            writes.Find(x => x.Stored.Status == Draft)?.Content ?? contents.FirstOrDefault(x => x.Status == Draft)?.Content,
            cancellationToken);

        return true;
    }

    private async Task<IList<DatabaseContent>> ReadContentsAsync(string storeId, string groupId, CancellationToken cancellationToken) =>
        (await ReadContentsAsync(storeId, [groupId], cancellationToken))[groupId].ToList();

    /// <summary>
    /// Past the cache, by page group, the authoritative draft and published page first. A group moved to another store since its backup reads
    /// as gone.
    /// </summary>
    private async Task<ILookup<string, DatabaseContent>> ReadContentsAsync(string storeId, string[] groupIds, CancellationToken cancellationToken)
    {
        using var repository = repositoryFactory();
        var pages = await repository.SiteBuilderPages.AsNoTracking()
            .Where(x => x.StoreId == storeId && groupIds.Contains(x.GroupId) && (x.Status == Draft || x.Status == Published))
            .ToListAsync(cancellationToken);
        var pageIds = pages.Select(x => x.Id).ToArray();
        var contents = await repository.SiteBuilderContents.AsNoTracking()
            .Where(x => pageIds.Contains(x.Id))
            .ToDictionaryAsync(x => x.Id, x => x.PageContent, cancellationToken);

        return SiteBuilderPageSelection.Order(pages.Select(x => x.ToModel(AbstractTypeFactory<SiteBuilderPage>.TryCreateInstance())))
            .ToLookup(x => x.GroupId, x => new DatabaseContent(x.Id, x.Status, contents.GetValueOrDefault(x.Id)), StringComparer.Ordinal);
    }

    private static PageSettingsMigrationVersion GetVersion(string status) =>
        status == Published ? PageSettingsMigrationVersion.Published : PageSettingsMigrationVersion.Draft;

    private static PageSettingsMigrationDocument Describe(string groupId, string name, string permalink, string cultureName)
    {
        var page = AbstractTypeFactory<PageSettingsMigrationDocument>.TryCreateInstance();
        page.Kind = PageSettingsMigrationKind.DatabasePage;
        page.Id = groupId;
        page.Name = name;
        page.Path = permalink;
        page.Language = cultureName;

        return page;
    }

    private sealed record DatabaseContent(string PageId, string Status, string Content);

    private sealed record DatabaseWrite(DatabaseContent Stored, string Content, PageSettingsMigrationDocument Document);
}
