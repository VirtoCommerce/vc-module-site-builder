using System.Diagnostics.CodeAnalysis;
using System.Text;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using VirtoCommerce.ContentModule.Core;
using VirtoCommerce.ContentModule.Core.Events;
using VirtoCommerce.ContentModule.Core.Model;
using VirtoCommerce.ContentModule.Core.Services;
using VirtoCommerce.ContentModule.Data.Extensions;
using VirtoCommerce.SiteBuilder.Core;
using VirtoCommerce.SiteBuilder.Core.Events;
using VirtoCommerce.SiteBuilder.Core.GitContent;
using VirtoCommerce.SiteBuilder.Core.Models;
using VirtoCommerce.SiteBuilder.Data.Extensions;
using VirtoCommerce.Platform.Core.Common;
using VirtoCommerce.Platform.Core.Events;

namespace VirtoCommerce.SiteBuilder.Data.Services;

/// <summary>Where a store keeps its file pages, for one run.</summary>
public sealed class PageSettingsMigrationGit(StoreRepository repository, string baseBranch, string error)
{
    public static PageSettingsMigrationGit None => new(null, null, null);

    /// <summary><c>null</c> for a store without git: everything is in blob storage.</summary>
    public StoreRepository Repository { get; } = repository;

    public string BaseBranch { get; } = baseBranch;

    /// <summary>Why the repository cannot be used now; <c>null</c> when it can, and for a store without git.</summary>
    public string Error { get; private set; } = error;

    /// <summary>
    /// Leaves the rest of the run's file pages as they are once GitHub stops answering, as on a rate limit: every further call would be refused too
    /// and keep the GitHub App, which the designers share, over its limit.
    /// </summary>
    public void Stop(Exception exception)
    {
        if (Repository != null && exception is GitContentException { Kind: GitContentFailureKind.Unreachable })
        {
            Error ??= exception.Message;
        }
    }
}

[SuppressMessage("Major Code Smell", "S107:Methods should not have too many parameters",
    Justification = "The services come from dependency injection; a parameter object would only hide them and change the constructor that subclasses call.")]
public class PageSettingsMigrationFilePages(
    IGitContentPolicy gitContentPolicy,
    IGitContentRepository gitContentRepository,
    IGitContentHistory gitContentHistory,
    IGitLivePageService gitLivePageService,
    IGitHubConnectionService gitHubConnectionService,
    IOptions<GitContentOptions> gitContentOptions,
    IContentPathResolver contentPathResolver,
    IBlobContentStorageProviderFactory blobContentStorageProviderFactory,
    IPublishingService publishingService,
    IEventPublisher eventPublisher,
    PageSettingsMigrationRunService runService,
    ILogger<PageSettingsMigrationFilePages> logger)
{
    private const string PageExtension = ".page";
    private const string FolderEntryType = "folder";
    private const string Pages = ContentConstants.ContentTypes.Pages;
    private const string Blogs = ContentConstants.ContentTypes.Blogs;
    private const string Themes = ContentConstants.ContentTypes.Themes;
    private const string UnexpectedGitError = "an unexpected error, which the platform log has.";

    // a byte order mark is read as a part of the text, and written back with it
    private static readonly Encoding _encoding = PageJson.Encoding;

    /// <summary>Never fails: a store whose repository cannot be used keeps its file pages as they are.</summary>
    public virtual async Task<PageSettingsMigrationGit> GetGitAsync(string storeId, CancellationToken cancellationToken)
    {
        StoreRepository repository = null;
        try
        {
            repository = await gitContentPolicy.GetRepositoryInfoAsync(storeId, cancellationToken);
            if (repository is not { IsPlatformManaged: true })
            {
                return repository == null ? PageSettingsMigrationGit.None : new PageSettingsMigrationGit(repository, baseBranch: null, error: null);
            }

            var baseBranch = (await gitHubConnectionService.GetConnectionAsync(cancellationToken)).BaseBranch;
            // a repository that cannot be read answers as one without the page, whose blob copy would then be taken for the page
            if (await gitContentRepository.GetBranchHeadShaAsync(repository.Name, baseBranch, cancellationToken) == null)
            {
                throw GitContentException.RepositoryUnreachable(repository.Name);
            }

            return new PageSettingsMigrationGit(repository, baseBranch, error: null);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(ex, "The file pages of store {StoreId} are left as they are: its repository cannot be used.", storeId);
            // store users read the run's error, so only git failures the endpoints already show are passed through
            var error = ex is GitContentException or GitRepositoryOwnershipException ? ex.Message : UnexpectedGitError;
            return new PageSettingsMigrationGit(repository, baseBranch: null, error);
        }
    }

    /// <summary>Every page and blog article in blob storage, which holds the live copy of those kept in git too.</summary>
    public virtual async Task<IList<PageSettingsMigrationDocument>> ListAsync(string storeId, CancellationToken cancellationToken)
    {
        var result = new List<PageSettingsMigrationDocument>();
        foreach (var contentType in new[] { Pages, Blogs })
        {
            var paths = new SortedSet<string>(StringComparer.Ordinal);
            await ListFolderAsync(GetStorageProvider(storeId, contentType), folder: null, GetBlogsFolder(storeId, contentType), paths, cancellationToken);
            result.AddRange(paths.Select(x => Describe(contentType, x)));
        }

        return result;
    }

    public virtual Task<IList<PageSettingsMigrationDocument>> MoveAsync(PageSettingsMigrationContext context, PageSettingsMigrationGit git,
        PageSettingsMigrationDocument page, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(git);
        ArgumentNullException.ThrowIfNull(page);

        return MoveInternalAsync(context, git, page, cancellationToken);
    }

    private async Task<IList<PageSettingsMigrationDocument>> MoveInternalAsync(PageSettingsMigrationContext context, PageSettingsMigrationGit git,
        PageSettingsMigrationDocument page, CancellationToken cancellationToken)
    {
        if (git.Error != null)
        {
            return await ReportUntouchedAsync(context, page, PageSettingsMigrationReasons.GitUnavailable);
        }

        if (git.Repository is { IsPlatformManaged: false })
        {
            return await ReportUntouchedAsync(context, page, PageSettingsMigrationReasons.CustomerRepository);
        }

        if (git.Repository == null)
        {
            return await MoveInBlobStorageAsync(context, page, cancellationToken);
        }

        var (location, published) = await ReadPublishedInGitAsync(context, git, page, cancellationToken);
        // a page from before the store opted in reaches git at its first save: until then the blob copy is the page
        IList<PageSettingsMigrationDocument> documents = published == null
            ? await MoveInBlobStorageAsync(context, page, cancellationToken)
            : new List<PageSettingsMigrationDocument> { await MoveInGitAsync(context, git, location, page, published, cancellationToken) };

        if (git.Error != null)
        {
            return documents;
        }

        try
        {
            if (await HasUnpublishedDraftAsync(git, location, cancellationToken))
            {
                documents.Add(PageSettingsMigrationContent.Report(page, PageSettingsMigrationVersion.Draft, PageSettingsMigrationOutcome.Skipped,
                    PageSettingsMigrationReasons.UnpublishedDraft));
            }
        }
        // what was done with the published page stands
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            git.Stop(ex);
            logger.LogWarning(ex, "The unpublished drafts of file page {PageId} of store {StoreId} could not be read.", page.Id, context.StoreId);
            documents.Add(PageSettingsMigrationContent.Report(page, PageSettingsMigrationVersion.Draft, PageSettingsMigrationOutcome.Failed,
                PageSettingsMigrationReasons.GitUnavailable));
        }

        return documents;
    }

    public virtual IList<PageSettingsMigrationBackedUpPage> ListBackedUp(IEnumerable<PageSettingsMigrationBackup> backups)
    {
        return backups
            .Where(x => x.Kind == PageSettingsMigrationKind.FilePage)
            .GroupBy(x => x.DocumentId, StringComparer.Ordinal)
            .Select(x =>
            {
                var (contentType, path) = ParseId(x.Key);
                return new PageSettingsMigrationBackedUpPage(Describe(contentType, path), x.ToList());
            })
            .ToList();
    }

    public virtual Task<IList<PageSettingsMigrationDocument>> RestoreAsync(PageSettingsMigrationContext context, PageSettingsMigrationGit git,
        PageSettingsMigrationDocument page, IList<PageSettingsMigrationBackup> backups, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(git);
        ArgumentNullException.ThrowIfNull(page);

        return RestoreInternalAsync(context, git, page, backups, cancellationToken);
    }

    private async Task<IList<PageSettingsMigrationDocument>> RestoreInternalAsync(PageSettingsMigrationContext context, PageSettingsMigrationGit git,
        PageSettingsMigrationDocument page, IList<PageSettingsMigrationBackup> backups, CancellationToken cancellationToken)
    {
        var originals = await runService.GetOriginalContentsAsync(backups.Select(x => x.Id), cancellationToken);
        var documents = new List<PageSettingsMigrationDocument>();
        foreach (var versionBackups in backups.GroupBy(x => x.Version))
        {
            var version = versionBackups.Key;
            if (git.Error != null)
            {
                // a failure, so that the rollback counts as unfinished and can be run again
                documents.Add(PageSettingsMigrationContent.Report(page, version, PageSettingsMigrationOutcome.Failed, PageSettingsMigrationReasons.GitUnavailable));
            }
            else if (git.Repository is { IsPlatformManaged: false })
            {
                documents.Add(PageSettingsMigrationContent.Report(page, version, PageSettingsMigrationOutcome.Skipped,
                    PageSettingsMigrationReasons.CustomerRepository));
            }
            else
            {
                documents.Add(await RestoreVersionAsync(context, git, page, version, versionBackups.ToList(), originals, cancellationToken));
            }
        }

        return documents;
    }

    private async Task<PageSettingsMigrationDocument> RestoreVersionAsync(PageSettingsMigrationContext context, PageSettingsMigrationGit git,
        PageSettingsMigrationDocument page, PageSettingsMigrationVersion version, List<PageSettingsMigrationBackup> backups,
        IDictionary<string, string> originals, CancellationToken cancellationToken)
    {
        var (location, inGit) = git.Repository != null && version == PageSettingsMigrationVersion.Published
            ? await ReadPublishedInGitAsync(context, git, page, cancellationToken)
            : (null, null);

        var current = inGit ?? await ReadBlobAsync(context.StoreId, page, version);
        if (current == null)
        {
            return PageSettingsMigrationContent.Report(page, version, PageSettingsMigrationOutcome.Skipped, PageSettingsMigrationReasons.DocumentGone);
        }

        var (outcome, original, liveIsBehind) = await FindRestoredAsync(context, page, version, current, inGit, backups, originals, cancellationToken);
        var document = PageSettingsMigrationContent.Report(page, version, outcome,
            outcome == PageSettingsMigrationOutcome.Skipped ? PageSettingsMigrationReasons.EditedSince : null);

        if (context.DryRun || outcome != PageSettingsMigrationOutcome.Changed)
        {
            return document;
        }

        await TryWriteAsync(context, page, document, PageSettingsMigrationReasons.EditedSince,
            () => WriteRestoredAsync(context, git, page, version, new RestoredVersion(location, current, inGit, original, liveIsBehind), cancellationToken),
            cancellationToken);

        return document;
    }

    private async Task<(PageSettingsMigrationOutcome Outcome, string Original, bool LiveIsBehind)> FindRestoredAsync(PageSettingsMigrationContext context,
        PageSettingsMigrationDocument page, PageSettingsMigrationVersion version, string current, string inGit, List<PageSettingsMigrationBackup> backups,
        IDictionary<string, string> originals, CancellationToken cancellationToken)
    {
        var outcome = PageSettingsMigrationContent.FindOriginal(current, backups, originals, out var original);
        if (inGit == null)
        {
            return current.Length == 0 && await IsEmptiedByRunAsync(context, page, version, cancellationToken)
                ? (PageSettingsMigrationOutcome.Changed, PageSettingsMigrationContent.FindEmptiedOriginal(backups, originals), false)
                : (outcome, original, false);
        }

        // a rollback that failed between the repository and the live copy, which has no settings back yet or was emptied
        var liveIsBehind = outcome == PageSettingsMigrationOutcome.Unchanged &&
            await ReadBlobAsync(context.StoreId, page, version) is { } live &&
            PageSettingsMigrationContent.ConvertFile(live).Status != PageSettingsConversionStatus.Converted;

        return (liveIsBehind ? PageSettingsMigrationOutcome.Changed : outcome, original, liveIsBehind);
    }

    private async Task<(GitPageFileLocation Location, string Content)> ReadPublishedInGitAsync(PageSettingsMigrationContext context, PageSettingsMigrationGit git,
        PageSettingsMigrationDocument page, CancellationToken cancellationToken)
    {
        var location = GetLocation(context, git, page);
        if (!context.DryRun)
        {
            gitContentRepository.InvalidateRead(location.Repository, location.RepoPath, git.BaseBranch);
        }

        return (location, await CallGitHubAsync(git, () => gitContentRepository.ReadFileAsync(location.Repository, location.RepoPath, git.BaseBranch,
            cancellationToken)));
    }

    private async Task WriteRestoredAsync(PageSettingsMigrationContext context, PageSettingsMigrationGit git, PageSettingsMigrationDocument page,
        PageSettingsMigrationVersion version, RestoredVersion restored, CancellationToken cancellationToken)
    {
        if (restored.InGit == null)
        {
            await WriteBlobAsync(context.StoreId, page, version, restored.Current, restored.Original, cancellationToken);
            return;
        }

        if (!restored.LiveIsBehind)
        {
            await CommitAsync(context, git, restored.Location, page, restored.InGit, restored.Original, "roll back the move of the page settings of",
                cancellationToken);
        }

        await SyncLivePageAsync(context, git, page, restored.Location, cancellationToken);
    }

    /// <param name="InGit">The published page in the repository; <c>null</c> for a page kept in blob storage only.</param>
    private sealed record RestoredVersion(GitPageFileLocation Location, string Current, string InGit, string Original, bool LiveIsBehind);

    private async Task<IList<PageSettingsMigrationDocument>> MoveInBlobStorageAsync(PageSettingsMigrationContext context, PageSettingsMigrationDocument page,
        CancellationToken cancellationToken)
    {
        var documents = new List<PageSettingsMigrationDocument>();
        foreach (var version in new[] { PageSettingsMigrationVersion.Draft, PageSettingsMigrationVersion.Published })
        {
            if (await ReadBlobAsync(context.StoreId, page, version) is not { } content)
            {
                continue;
            }

            var original = content.Length == 0 ? await FindEmptiedOriginalAsync(context, page, version, cancellationToken) ?? content : content;
            var conversion = PageSettingsMigrationContent.ConvertFile(original);
            var document = PageSettingsMigrationContent.Report(page, version, conversion);
            documents.Add(document);
            if (!context.DryRun && conversion.Status == PageSettingsConversionStatus.Converted)
            {
                await BackUpAndWriteAsync(context, page, document, original, conversion.Content,
                    () => WriteBlobAsync(context.StoreId, page, version, content, conversion.Content, cancellationToken), cancellationToken);
            }
        }

        return documents;
    }

    private async Task<string> FindEmptiedOriginalAsync(PageSettingsMigrationContext context, PageSettingsMigrationDocument page,
        PageSettingsMigrationVersion version, CancellationToken cancellationToken)
    {
        if (!await IsEmptiedByRunAsync(context, page, version, cancellationToken))
        {
            return null;
        }

        var backups = await GetBackupsAsync(context.StoreId, page, version, cancellationToken);
        var originals = await runService.GetOriginalContentsAsync(backups.Select(x => x.Id), cancellationToken);

        return PageSettingsMigrationContent.FindEmptiedOriginal(backups, originals);
    }

    /// <summary>
    /// Whether another move or rollback was running when the file was last written: storage empties a file when it opens it, so a write that failed
    /// after that leaves nothing. The current run reads each file before it writes it.
    /// </summary>
    private async Task<bool> IsEmptiedByRunAsync(PageSettingsMigrationContext context, PageSettingsMigrationDocument page, PageSettingsMigrationVersion version,
        CancellationToken cancellationToken)
    {
        var file = await GetStorageProvider(context.StoreId, ParseId(page.Id).ContentType).GetBlobInfoAsync(GetFile(page, version));

        return file?.ModifiedDate is { } modified && await runService.WasRunningAtAsync(context.StoreId, modified, context.RunId, cancellationToken);
    }

    private async Task<IList<PageSettingsMigrationBackup>> GetBackupsAsync(string storeId, PageSettingsMigrationDocument page,
        PageSettingsMigrationVersion version, CancellationToken cancellationToken)
    {
        return (await runService.GetBackupsAsync(storeId, cancellationToken))
            .Where(x => x.Kind == PageSettingsMigrationKind.FilePage && x.DocumentId == page.Id && x.Version == version)
            .ToList();
    }

    private async Task<PageSettingsMigrationDocument> MoveInGitAsync(PageSettingsMigrationContext context, PageSettingsMigrationGit git,
        GitPageFileLocation location, PageSettingsMigrationDocument page, string published, CancellationToken cancellationToken)
    {
        const PageSettingsMigrationVersion version = PageSettingsMigrationVersion.Published;
        var conversion = PageSettingsMigrationContent.ConvertFile(published);
        // finishes an earlier move that failed between the commit and the live copy, only while the repository holds what that move wrote:
        // a merge waiting for publication is not a move's to publish
        if (conversion.Status == PageSettingsConversionStatus.Unchanged &&
            await ReadBlobAsync(context.StoreId, page, version) is { } live &&
            PageSettingsMigrationContent.ConvertFile(live).Status != PageSettingsConversionStatus.Unchanged &&
            await FindMovedOriginalAsync(context.StoreId, page, published, cancellationToken) is { } original)
        {
            var late = PageSettingsMigrationContent.Report(page, version, PageSettingsMigrationContent.ConvertFile(original));
            if (!context.DryRun)
            {
                await TryWriteAsync(context, page, late, PageSettingsMigrationReasons.ChangedMeanwhile,
                    () => SyncLivePageAsync(context, git, page, location, cancellationToken), cancellationToken);
            }

            return late;
        }

        var document = PageSettingsMigrationContent.Report(page, version, conversion);
        if (conversion.Status != PageSettingsConversionStatus.Converted)
        {
            return document;
        }

        // the move takes the page live, and so would publish a merge that is waiting for it
        if (await gitLivePageService.IsLivePageBehindAsync(context.StoreId, ParseId(page.Id).ContentType, page.Path, location, published, cancellationToken))
        {
            return PageSettingsMigrationContent.Report(page, version, PageSettingsMigrationOutcome.Skipped, PageSettingsMigrationReasons.LiveBehind);
        }

        if (context.DryRun)
        {
            return document;
        }

        // as every save to git writes a page: the publish status compares bytes
        var content = PageJson.Canonicalize(conversion.Content).TrimEnd('\n') + "\n";
        await BackUpAndWriteAsync(context, page, document, published, content, async () =>
        {
            await CommitAsync(context, git, location, page, published, content, "move the page settings to sections of", cancellationToken);
            await SyncLivePageAsync(context, git, page, location, cancellationToken);
        }, cancellationToken);

        return document;
    }

    private async Task<string> FindMovedOriginalAsync(string storeId, PageSettingsMigrationDocument page, string published, CancellationToken cancellationToken)
    {
        var publishedVersion = PageSettingsMigrationContent.GetContentVersion(published);
        var backup = (await GetBackupsAsync(storeId, page, PageSettingsMigrationVersion.Published, cancellationToken))
            .FirstOrDefault(x => x.WrittenContentVersion == publishedVersion);

        return backup == null ? null : (await runService.GetOriginalContentsAsync([backup.Id], cancellationToken))[backup.Id];
    }

    private async Task BackUpAndWriteAsync(PageSettingsMigrationContext context, PageSettingsMigrationDocument page, PageSettingsMigrationDocument document,
        string original, string content, Func<Task> write, CancellationToken cancellationToken)
    {
        var backupIds = await runService.AddBackupsAsync(context.RunId,
            [new PageSettingsMigrationBackupWrite(PageSettingsMigrationKind.FilePage, page.Id, document.Version, original, content)], cancellationToken);
        if (!await TryWriteAsync(context, page, document, PageSettingsMigrationReasons.ChangedMeanwhile, write, cancellationToken))
        {
            // a backup of a document that was not written would make a rollback report it as edited
            await runService.DeleteBackupsAsync(backupIds, CancellationToken.None);
        }
    }

    /// <returns><c>false</c> when the document changed since it was read and nothing was written.</returns>
    private async Task<bool> TryWriteAsync(PageSettingsMigrationContext context, PageSettingsMigrationDocument page, PageSettingsMigrationDocument document,
        string conflictReason, Func<Task> write, CancellationToken cancellationToken)
    {
        try
        {
            await write();
            return true;
        }
        catch (SiteBuilderContentConflictException)
        {
            PageSettingsMigrationContent.Refuse(document, PageSettingsMigrationOutcome.Skipped, conflictReason);
            return false;
        }
        // it may have been written before it failed, for example to the repository only, so the backup stays
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogError(ex, "The settings of file page {PageId} of store {StoreId} could not be written.", page.Id, context.StoreId);
            PageSettingsMigrationContent.Refuse(document, PageSettingsMigrationOutcome.Failed, PageSettingsMigrationReasons.WriteFailed);
            return true;
        }
    }

    /// <summary>Only a page with something to move is listed as skipped. The blob copy stands for the page, whose own repository is not read.</summary>
    private async Task<IList<PageSettingsMigrationDocument>> ReportUntouchedAsync(PageSettingsMigrationContext context, PageSettingsMigrationDocument page,
        string reason)
    {
        var version = PageSettingsMigrationVersion.Published;
        var content = await ReadBlobAsync(context.StoreId, page, version);
        if (content == null)
        {
            version = PageSettingsMigrationVersion.Draft;
            content = await ReadBlobAsync(context.StoreId, page, version);
        }

        if (content == null)
        {
            return [];
        }

        var document = PageSettingsMigrationContent.Report(page, version, PageSettingsMigrationContent.ConvertFile(content));
        if (document.Outcome == PageSettingsMigrationOutcome.Changed)
        {
            PageSettingsMigrationContent.Refuse(document, PageSettingsMigrationOutcome.Skipped, reason);
        }

        return [document];
    }

    private async Task<bool> HasUnpublishedDraftAsync(PageSettingsMigrationGit git, GitPageFileLocation location, CancellationToken cancellationToken)
    {
        var template = gitContentOptions.Value.BranchTemplate;
        var prefix = template[..template.IndexOf('{', StringComparison.Ordinal)];
        var history = await gitContentHistory.GetHistoryAsync(location.Repository, location.RepoPath, new GitHistoryQuery { BaseBranch = git.BaseBranch },
            cancellationToken);
        var branches = history.Versions
            .Where(x => !x.Published)
            .SelectMany(x => x.Branches)
            .Where(x => x.StartsWith(prefix, StringComparison.Ordinal))
            .Distinct(StringComparer.Ordinal);

        foreach (var branch in branches)
        {
            var draft = await gitContentRepository.ReadFileAsync(location.Repository, location.RepoPath, branch, cancellationToken);
            if (draft != null && PageSettingsMigrationContent.ConvertFile(draft).Status == PageSettingsConversionStatus.Converted)
            {
                return true;
            }
        }

        return false;
    }

    private async Task CommitAsync(PageSettingsMigrationContext context, PageSettingsMigrationGit git, GitPageFileLocation location,
        PageSettingsMigrationDocument page, string expected, string content, string action, CancellationToken cancellationToken)
    {
        var author = gitContentOptions.Value.GetCommitAuthor(context.User);
        var message = GitCommitMessage.WithVcUser($"designer: {action} {page.Path} (store: {context.StoreId}, by: {author.Name})", context.User?.Identity?.Name);

        await CallGitHubAsync(git, () => gitContentRepository.CommitFileIfUnchangedAsync(location.Repository, location.RepoPath, content, git.BaseBranch,
            message, author, current => Task.FromResult(string.Equals(current, expected, StringComparison.Ordinal)), cancellationToken));
        gitContentHistory.Invalidate(location.Repository, location.RepoPath);
    }

    private Task SyncLivePageAsync(PageSettingsMigrationContext context, PageSettingsMigrationGit git, PageSettingsMigrationDocument page,
        GitPageFileLocation location, CancellationToken cancellationToken)
    {
        return CallGitHubAsync(git, () => gitLivePageService.SyncLivePageAsync(context.StoreId, ParseId(page.Id).ContentType, page.Path, location,
            removeWhenGone: false, cancellationToken));
    }

    private static async Task CallGitHubAsync(PageSettingsMigrationGit git, Func<Task> call)
    {
        try
        {
            await call();
        }
        catch (Exception ex)
        {
            git.Stop(ex);
            throw;
        }
    }

    private static async Task<T> CallGitHubAsync<T>(PageSettingsMigrationGit git, Func<Task<T>> call)
    {
        try
        {
            return await call();
        }
        catch (Exception ex)
        {
            git.Stop(ex);
            throw;
        }
    }

    private GitPageFileLocation GetLocation(PageSettingsMigrationContext context, PageSettingsMigrationGit git, PageSettingsMigrationDocument page) =>
        gitContentOptions.Value.GetPageLocation(git.Repository.Name, ParseId(page.Id).ContentType, page.Path, context.User?.Identity?.Name);

    /// <returns><c>null</c> when the page has no such version.</returns>
    private async Task<string> ReadBlobAsync(string storeId, PageSettingsMigrationDocument page, PageSettingsMigrationVersion version)
    {
        var storageProvider = GetStorageProvider(storeId, ParseId(page.Id).ContentType);
        var file = GetFile(page, version);
        if (await storageProvider.GetBlobInfoAsync(file) == null)
        {
            return null;
        }

        await using var stream = await storageProvider.OpenReadAsync(file);
        using var reader = new StreamReader(stream, _encoding, detectEncodingFromByteOrderMarks: false);

        return await reader.ReadToEndAsync();
    }

    /// <exception cref="SiteBuilderContentConflictException">
    /// The file is not the one expected. Blob storage holds no lock over a file: it is read right before the write, as close to it as the storage allows.
    /// </exception>
    private async Task WriteBlobAsync(string storeId, PageSettingsMigrationDocument page, PageSettingsMigrationVersion version, string expected, string content,
        CancellationToken cancellationToken)
    {
        if (!string.Equals(await ReadBlobAsync(storeId, page, version), expected, StringComparison.Ordinal))
        {
            throw new SiteBuilderContentConflictException(SiteBuilderContentConflictException.PageChangedMessage);
        }

        var contentType = ParseId(page.Id).ContentType;
        var file = GetFile(page, version);
        await using (var stream = await GetStorageProvider(storeId, contentType).OpenWriteAsync(file))
        await using (var writer = new StreamWriter(stream, _encoding))
        {
            await writer.WriteAsync(content);
        }

        var changed = AbstractTypeFactory<FileEntity>.TryCreateInstance();
        changed.Path = page.Path;
        changed.Type = contentType;
        await eventPublisher.Publish(new SiteBuilderContentChangedEvent(contentType, [new GenericChangedEntry<FileEntity>(changed, EntryState.Modified)]),
            cancellationToken);

        if (version == PageSettingsMigrationVersion.Published)
        {
            // the live file was written past the Content module, whose full-text index follows this event
            var liveFile = AbstractTypeFactory<ContentFile>.TryCreateInstance();
            liveFile.RelativeUrl = file;
            await eventPublisher.Publish(
                new ContentFileChangedEvent(contentType, storeId, [new GenericChangedEntry<ContentFile>(liveFile, null, EntryState.Modified)]), cancellationToken);
        }
    }

    private async Task ListFolderAsync(IBlobContentStorageProvider storageProvider, string folder, string excludedFolder, SortedSet<string> paths,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var entries = await storageProvider.SearchAsync(folder, keyword: null);
        foreach (var entry in entries.Results)
        {
            var path = folder == null ? entry.Name : $"{folder}/{entry.Name}";
            if (entry.Type == FolderEntryType)
            {
                if (!path.EqualsIgnoreCase(excludedFolder))
                {
                    await ListFolderAsync(storageProvider, path, excludedFolder, paths, cancellationToken);
                }

                continue;
            }

            var livePath = publishingService.GetRelativeDraftUrl(path, false);
            if (livePath.EndsWith(PageExtension, StringComparison.OrdinalIgnoreCase))
            {
                paths.Add(livePath);
            }
        }
    }

    /// <summary>Whether the theme folder holds a file of the package or of Page Builder, live or as a draft.</summary>
    public virtual async Task<bool> HasThemeFileAsync(string storeId, string themeName, string path)
    {
        var storageProvider = blobContentStorageProviderFactory.CreateProvider(contentPathResolver.GetContentBasePath(Themes, storeId, themeName));
        var file = $"{themeName}/{path}";

        return await storageProvider.GetBlobInfoAsync(file) != null ||
            await storageProvider.GetBlobInfoAsync(publishingService.GetRelativeDraftUrl(file, true)) != null;
    }

    /// <summary>The folder of the blogs inside the pages, which are listed as blogs; <c>null</c> for none.</summary>
    private string GetBlogsFolder(string storeId, string contentType)
    {
        if (contentType != Pages)
        {
            return null;
        }

        var pagesPath = contentPathResolver.GetContentBasePath(Pages, storeId).TrimEnd('/') + "/";
        var blogsPath = contentPathResolver.GetContentBasePath(Blogs, storeId).TrimEnd('/');

        return blogsPath.StartsWith(pagesPath, StringComparison.OrdinalIgnoreCase) ? blogsPath[pagesPath.Length..] : null;
    }

    private IBlobContentStorageProvider GetStorageProvider(string storeId, string contentType) =>
        blobContentStorageProviderFactory.CreateProvider(contentPathResolver.GetContentBasePath(contentType, storeId));

    private string GetFile(PageSettingsMigrationDocument page, PageSettingsMigrationVersion version) =>
        publishingService.GetRelativeDraftUrl(page.Path, version == PageSettingsMigrationVersion.Draft);

    private static PageSettingsMigrationDocument Describe(string contentType, string path)
    {
        var page = AbstractTypeFactory<PageSettingsMigrationDocument>.TryCreateInstance();
        page.Kind = PageSettingsMigrationKind.FilePage;
        page.Id = $"{contentType}/{path}";
        page.Name = path.GetFileNameWithoutLanguage();
        page.Path = path;
        page.Language = path.GetLanguage();

        return page;
    }

    private static (string ContentType, string Path) ParseId(string id)
    {
        var separator = id.IndexOf('/', StringComparison.Ordinal);

        return (id[..separator], id[(separator + 1)..]);
    }
}
