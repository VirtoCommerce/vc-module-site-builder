using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using VirtoCommerce.AssetsModule.Core.Assets;
using VirtoCommerce.ContentModule.Core.Services;
using VirtoCommerce.Platform.Core.DistributedLock;

namespace VirtoCommerce.SiteBuilder.Data.Theme;

/// <summary>
/// Copies the files the builder wrote into a theme folder, before it kept them under its own root, to that root: once per store and theme.
/// The copy is done only when its marker, written after the last file, is in the root; until then each run copies every file again, as one
/// a stopped run was writing may be cut short. Nothing else writes to the root before the marker: every writer waits for the copy.
/// The theme folder keeps its copies.
/// </summary>
public class ThemeStorageMigration(IDistributedLock distributedLock, ILogger<ThemeStorageMigration> logger)
{
    /// <summary>The marker of a finished copy, by its path inside the theme's folder of the builder's root.</summary>
    internal const string MarkerFile = "theme-folder-copied.json";

    private const string FolderType = "folder";

    private readonly ConcurrentDictionary<string, Lazy<Task<bool>>> _migrations = new(StringComparer.Ordinal);

    public static string GetLockResource(string storeId) => $"SiteBuilder:ThemeMigration:{storeId}";

    /// <summary>
    /// A file the copy takes: every file the builder keeps under its root, the live settings included, as the theme folder's copy of them may be
    /// the builder's last publication of them.
    /// </summary>
    internal static bool IsCopiedFile(string pathInTheme) => ThemeStorage.IsBuilderPath(pathInTheme);

    /// <summary>Waits for the copy. A theme with no folder has nothing to copy, and is looked at again on the next call.</summary>
    public virtual Task MigrateAsync(string storeId, string themeName, Func<IBlobContentStorageProvider> themeFolder,
        Func<IBlobContentStorageProvider> builderRoot, CancellationToken cancellationToken = default)
    {
        // one request's cancellation must not fail the copy the store's other requests wait for
        return StartAsync(storeId, themeName, themeFolder, builderRoot).WaitAsync(cancellationToken);
    }

    /// <summary>
    /// Whether the builder's root is the one to read, without waiting for the copy: one not done yet goes on without the caller, which reads
    /// the theme folder meanwhile. A theme with no folder has nothing to copy, so its root is the one.
    /// </summary>
    public virtual async Task<bool> IsBuilderRootReadableAsync(string storeId, string themeName, Func<IBlobContentStorageProvider> themeFolder,
        Func<IBlobContentStorageProvider> builderRoot, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var migration = StartAsync(storeId, themeName, themeFolder, builderRoot);
        if (migration.IsCompletedSuccessfully)
        {
            return true;
        }

        // nobody may wait for it: its failure is logged and the next request tries again
        _ = migration.ContinueWith(x => x.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);

        // another node may have finished it
        return await IsMarkedAsync(builderRoot(), themeName) || !await HasFolderAsync(themeFolder(), themeName);
    }

    protected virtual Task<bool> StartAsync(string storeId, string themeName, Func<IBlobContentStorageProvider> themeFolder,
        Func<IBlobContentStorageProvider> builderRoot)
    {
        var key = $"{storeId}/{themeName}";
        Lazy<Task<bool>> created = null;
        created = new Lazy<Task<bool>>(() => RunAsync(key, created, storeId, themeName, themeFolder, builderRoot));

        return _migrations.GetOrAdd(key, created).Value;
    }

    /// <returns>Whether the copy is done; a theme with no folder has nothing to copy, and is not kept as done.</returns>
    protected virtual async Task<bool> MigrateUnderLockAsync(string storeId, string themeName, IBlobContentStorageProvider themeFolder,
        IBlobContentStorageProvider builderRoot)
    {
        if (await IsMarkedAsync(builderRoot, themeName))
        {
            return true;
        }

        // a name no theme has costs no lock
        if (!await HasFolderAsync(themeFolder, themeName))
        {
            return false;
        }

        // a node waits for another node's copy however long it takes; a request waits only as long as its own token lets it
        return await distributedLock.ExecuteAsync(GetLockResource(storeId), lockToken => CopyAsync(storeId, themeName, themeFolder, builderRoot, lockToken),
            Timeout.InfiniteTimeSpan);
    }

    protected virtual async Task<bool> CopyAsync(string storeId, string themeName, IBlobContentStorageProvider themeFolder, IBlobContentStorageProvider builderRoot,
        CancellationToken cancellationToken)
    {
        if (await IsMarkedAsync(builderRoot, themeName))
        {
            return true;
        }

        var files = await ListBuilderFilesAsync(themeFolder, themeName);
        foreach (var file in files)
        {
            cancellationToken.ThrowIfCancellationRequested();

            // a copy an earlier run left may be cut short: a blob is written as soon as it is opened, and kept with what it got
            await using var source = await themeFolder.OpenReadAsync(file.RelativeUrl);
            await using var target = await builderRoot.OpenWriteAsync(file.RelativeUrl);
            await source.CopyToAsync(target, cancellationToken);
        }

        // written last: a copy that stopped before it is run again
        await using (var marker = await builderRoot.OpenWriteAsync(GetMarkerPath(themeName)))
        await using (var writer = new StreamWriter(marker))
        {
            await writer.WriteAsync($$"""{"copiedAt":"{{DateTime.UtcNow:O}}","files":{{files.Count}}}""");
        }

        if (logger.IsEnabled(LogLevel.Information))
        {
            logger.LogInformation("Copied {Count} Site Builder files of store {StoreId} from theme folder {ThemeName} to the builder's own root.",
                files.Count, storeId, themeName);
        }

        return true;
    }

    protected virtual async Task<IList<BlobEntry>> ListBuilderFilesAsync(IBlobContentStorageProvider themeFolder, string themeName)
    {
        var files = new List<BlobEntry>();
        var folders = new Queue<string>([themeName]);

        while (folders.TryDequeue(out var folder))
        {
            foreach (var entry in (await themeFolder.SearchAsync(folder, null)).Results)
            {
                var path = $"{folder}/{entry.Name}";
                var pathInTheme = path[(themeName.Length + 1)..];
                if (entry.Type == FolderType && HoldsBuilderFiles(pathInTheme))
                {
                    folders.Enqueue(path);
                }
                else if (entry.Type != FolderType && IsCopiedFile(pathInTheme))
                {
                    entry.RelativeUrl = path;
                    files.Add(entry);
                }
            }
        }

        return files;
    }

    protected virtual async Task<bool> IsMarkedAsync(IBlobContentStorageProvider builderRoot, string themeName) =>
        await builderRoot.GetBlobInfoAsync(GetMarkerPath(themeName)) != null;

    protected virtual async Task<bool> HasFolderAsync(IBlobContentStorageProvider themeFolder, string themeName) =>
        (await themeFolder.SearchAsync(themeName, null)).Results.Count > 0;

    protected virtual string GetMarkerPath(string themeName) => $"{themeName}/{MarkerFile}";

    private async Task<bool> RunAsync(string key, Lazy<Task<bool>> self, string storeId, string themeName, Func<IBlobContentStorageProvider> themeFolder,
        Func<IBlobContentStorageProvider> builderRoot)
    {
        // the copy goes on off the caller's stack, so the first caller gets a task still running rather than wait in it
        await Task.Yield();

        var done = false;
        try
        {
            done = await MigrateUnderLockAsync(storeId, themeName, themeFolder(), builderRoot());
            return done;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Could not copy the Site Builder files of store {StoreId} from theme folder {ThemeName}; the next request tries again.",
                storeId, themeName);
            throw;
        }
        finally
        {
            // a failed copy, or a theme with no folder yet, is looked at again
            if (!done)
            {
                _migrations.TryRemove(new KeyValuePair<string, Lazy<Task<bool>>>(key, self));
            }
        }
    }

    private static bool HoldsBuilderFiles(string folder) =>
        ThemeStorage.IsBuilderPath(folder) || ThemeStorage.PartFiles.Any(x => x.StartsWith(folder + "/", StringComparison.Ordinal));
}
