using VirtoCommerce.AssetsModule.Core.Services;
using VirtoCommerce.SiteBuilder.Core.Theme;

namespace VirtoCommerce.SiteBuilder.Data.Theme;

/// <summary>
/// The one design a theme of before its several designs kept in <see cref="ThemeDesignFiles.LegacySourcesFile"/>,
/// <see cref="ThemeDesignFiles.LegacyBuildFile"/>, their drafts and <see cref="ThemeDesignFiles.LegacyDeletedFile"/>, as the files of the design's
/// own folder: what <see cref="ThemeDesigns"/> reads until a write under the theme lock moves them there. A file the folder holds whole wins; one
/// missing there, or cut short, as a move that was interrupted leaves it, is the legacy one.
/// </summary>
public sealed class ThemeDesignLegacy
{
    // the designs the legacy files hold as deleted since the last publication
    private readonly HashSet<string> _deleted = new(StringComparer.Ordinal);

    private ThemeDesignLegacy()
    {
    }

    /// <summary>The live files of the design's folder, by their path in the theme folder.</summary>
    public IDictionary<string, string> Live { get; } = new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>The drafts of the design's folder, by the path in the theme folder of the live file each replaces.</summary>
    public IDictionary<string, string> Drafts { get; } = new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>The legacy files there are, drafts by their own path, as a move removes them.</summary>
    public IList<string> Files { get; } = new List<string>();

    public bool IsEmpty => Files.Count == 0;

    /// <summary>The designs the legacy files hold.</summary>
    public IEnumerable<string> Names => Live.Keys.Union(Drafts.Keys, StringComparer.Ordinal)
        .Select(ThemeDesignFiles.GetNameOfFile)
        .Where(x => x != null)
        .Distinct(StringComparer.Ordinal);

    /// <summary>A file of a design's folder as the legacy files hold it, as <see cref="ThemeDesignState.ReadAsync(string, bool, Func{string, bool, Task{string}})"/> reads it.</summary>
    public Task<string> ReadAsync(string file, bool draft)
    {
        var files = draft ? Drafts : Live;

        return Task.FromResult(files.TryGetValue(file, out var content) ? content : null);
    }

    /// <param name="folders">The designs that have a folder: the files it holds whole are left out.</param>
    /// <param name="includeDrafts">False reads the live files only.</param>
    public static Task<ThemeDesignLegacy> ReadAsync(IThemeStorage storage, ICollection<string> folders, bool includeDrafts)
    {
        ArgumentNullException.ThrowIfNull(storage);
        ArgumentNullException.ThrowIfNull(folders);

        return ReadCoreAsync(storage, folders, includeDrafts);
    }

    private static async Task<ThemeDesignLegacy> ReadCoreAsync(IThemeStorage storage, ICollection<string> folders, bool includeDrafts)
    {
        var result = new ThemeDesignLegacy();

        // one listing tells a theme of today, which has none of the files, without reading them
        var present = (await storage.ListFilesAsync(ThemeStorage.DesignFolder)).ToHashSet(StringComparer.Ordinal);
        async Task<string> ReadLegacyAsync(string file)
        {
            if (!present.Contains(file[(file.LastIndexOf('/') + 1)..]))
            {
                return null;
            }

            var content = await storage.ReadAsync(file);
            if (content != null)
            {
                result.Files.Add(file);
            }

            return content;
        }

        var sources = await ReadLegacyAsync(ThemeDesignFiles.LegacySourcesFile);
        var build = await ReadLegacyAsync(ThemeDesignFiles.LegacyBuildFile);
        var sourcesDraft = await ReadLegacyAsync(storage.GetDraftPath(ThemeDesignFiles.LegacySourcesFile));
        var buildDraft = await ReadLegacyAsync(storage.GetDraftPath(ThemeDesignFiles.LegacyBuildFile));
        var deleted = await ReadLegacyAsync(ThemeDesignFiles.LegacyDeletedFile);
        if (result.IsEmpty)
        {
            return result;
        }

        var live = ThemeDesignState.ReadLegacySources(sources);
        var name = live?.Name;
        if (live is { } liveSources)
        {
            result.Live[ThemeDesignFiles.GetMetaFile(name)] = ThemeDesignState.SerializeMeta(liveSources.Title, liveSources.Base, created: null);
            result.Live[ThemeDesignFiles.GetSourcesFile(name)] = ThemeDesignState.SerializeSources(liveSources.Files);
            if (build != null)
            {
                result.Live[ThemeDesignFiles.GetBuildFile(name)] = build;
            }
        }

        if (includeDrafts)
        {
            result.ReadDrafts(live, sourcesDraft, buildDraft);
            result.ReadDeleted(deleted);
        }

        result.RemoveDraftsAsLive();
        await result.RemoveMovedAsync(storage, folders);

        return result;
    }

    /// <summary>
    /// Writes the files each design's folder lacks, its drafts included, and removes the legacy files then; a failure removes what was written, so
    /// the legacy files hold the design still. With the lock lost nothing is removed: the folder may be another server's by now, and the next write
    /// finishes the move.
    /// </summary>
    /// <param name="cancellationToken">The theme lock's token.</param>
    /// <param name="requestToken">The token of the request the lock was taken for.</param>
    /// <returns>Whether there was anything to move.</returns>
    /// <exception cref="ThemeValidationException">The platform refuses a file.</exception>
    public static Task<bool> MoveAsync(IThemeStorage storage, IFileExtensionService fileExtensionService, CancellationToken cancellationToken,
        CancellationToken requestToken)
    {
        ArgumentNullException.ThrowIfNull(storage);

        return MoveCoreAsync(storage, fileExtensionService, cancellationToken, requestToken);
    }

    private static async Task<bool> MoveCoreAsync(IThemeStorage storage, IFileExtensionService fileExtensionService, CancellationToken cancellationToken,
        CancellationToken requestToken)
    {
        var folders = (await storage.ListFoldersAsync(ThemeStorage.DesignFolder)).Where(ThemeDesignFiles.IsName).ToHashSet(StringComparer.Ordinal);
        var legacy = await ReadAsync(storage, folders, includeDrafts: true);
        if (legacy.IsEmpty)
        {
            return false;
        }

        var files = legacy.Live.Select(x => (File: x.Key, Content: x.Value))
            .Concat(legacy.Drafts.Select(x => (File: storage.GetDraftPath(x.Key), Content: x.Value)))
            .ToList();
        await ThemeFileExtensions.CheckAsync(fileExtensionService, files.Select(x => x.File));

        var written = new List<string>();
        try
        {
            foreach (var (file, content) in files)
            {
                cancellationToken.ThrowIfCancellationRequested();
                written.Add(file);
                await ThemeFileExtensions.WriteAsync(storage, file, content);
            }

            cancellationToken.ThrowIfCancellationRequested();
        }
        catch
        {
            if (!ThemeStorage.IsLockLost(cancellationToken, requestToken))
            {
                await storage.RemoveAsync(written);
            }

            throw;
        }

        // the last read goes first: what an interrupted removal leaves never tells of a deletion the folder does not have
        await storage.RemoveAsync(legacy.Files.Reverse().ToList());

        return true;
    }

    // a draft of the legacy sources is the design as the designer left it: another name is another design, the one of the live sources deleted
    private void ReadDrafts((string Name, string Title, string Base, IDictionary<string, string> Files)? live, string sourcesDraft, string buildDraft)
    {
        var name = live?.Name;
        if (sourcesDraft == null)
        {
            if (name != null && buildDraft != null)
            {
                Drafts[ThemeDesignFiles.GetBuildFile(name)] = buildDraft;
            }

            return;
        }

        if (ThemeTemplateDeletion.IsTombstone(sourcesDraft))
        {
            if (live is { } deletedSources)
            {
                MarkDeleted(deletedSources.Name, deletedSources.Title, deletedSources.Base);
            }

            return;
        }

        if (ThemeDesignState.ReadLegacySources(sourcesDraft) is not { } draft)
        {
            // kept as it is, the publication refuses it as it did: the designer saves the sources again
            if (name != null)
            {
                Drafts[ThemeDesignFiles.GetSourcesFile(name)] = sourcesDraft;
            }

            return;
        }

        ReadDraft(live, draft, buildDraft);
    }

    private void ReadDraft((string Name, string Title, string Base, IDictionary<string, string> Files)? live,
        (string Name, string Title, string Base, IDictionary<string, string> Files) draft, string buildDraft)
    {
        if (live is { } replaced && replaced.Name != draft.Name)
        {
            MarkDeleted(replaced.Name, replaced.Title, replaced.Base);
        }

        Drafts[ThemeDesignFiles.GetMetaFile(draft.Name)] = ThemeDesignState.SerializeMeta(draft.Title, draft.Base, created: null);
        Drafts[ThemeDesignFiles.GetSourcesFile(draft.Name)] = ThemeDesignState.SerializeSources(draft.Files);

        // the deletion of a build is of the live one, which is another design's under another name
        if (buildDraft != null && (!ThemeTemplateDeletion.IsTombstone(buildDraft) || draft.Name == live?.Name))
        {
            Drafts[ThemeDesignFiles.GetBuildFile(draft.Name)] = buildDraft;
        }
    }

    private void MarkDeleted(string name, string title, string baseDesign)
    {
        Drafts[ThemeDesignFiles.GetMetaFile(name)] = ThemeDesignState.SerializeMeta(title, baseDesign, created: null, deleted: true);
        _deleted.Add(name);
    }

    // the design deleted since the last publication: deleted still, with its files as they were, so it can be brought back
    private void ReadDeleted(string deleted)
    {
        var (sources, build) = ThemeDesignState.ReadLegacyDeleted(deleted);
        if (ThemeDesignState.ReadLegacySources(sources) is not { } design)
        {
            return;
        }

        // a design there and not deleted was brought back since
        var meta = ThemeDesignFiles.GetMetaFile(design.Name);
        if ((Live.ContainsKey(meta) || Drafts.ContainsKey(meta)) && !_deleted.Contains(design.Name))
        {
            return;
        }

        if (!_deleted.Contains(design.Name))
        {
            MarkDeleted(design.Name, design.Title, design.Base);
        }

        Drafts[ThemeDesignFiles.GetSourcesFile(design.Name)] = ThemeDesignState.SerializeSources(design.Files);
        if (build != null)
        {
            Drafts[ThemeDesignFiles.GetBuildFile(design.Name)] = build;
        }
    }

    // a draft as live is none
    private void RemoveDraftsAsLive()
    {
        foreach (var (file, content) in Drafts.ToList())
        {
            var live = Live.TryGetValue(file, out var liveContent) ? liveContent : null;
            if (ThemeDesignState.GetDraft(live, ThemeTemplateDeletion.IsTombstone(content) ? null : content) == null)
            {
                Drafts.Remove(file);
            }
        }
    }

    private async Task RemoveMovedAsync(IThemeStorage storage, ICollection<string> folders)
    {
        foreach (var file in Live.Keys.Where(x => folders.Contains(ThemeDesignFiles.GetNameOfFile(x))).ToList())
        {
            if (ThemeDesignState.IsWhole(await storage.ReadAsync(file)))
            {
                Live.Remove(file);
            }
        }

        foreach (var file in Drafts.Keys.Where(x => folders.Contains(ThemeDesignFiles.GetNameOfFile(x))).ToList())
        {
            if (ThemeDesignState.IsWhole(await storage.ReadAsync(storage.GetDraftPath(file))))
            {
                Drafts.Remove(file);
            }
        }
    }
}
