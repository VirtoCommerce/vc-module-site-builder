using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using VirtoCommerce.AssetsModule.Core.Assets;
using VirtoCommerce.ContentModule.Core.Services;
using VirtoCommerce.Platform.Core.DistributedLock;

namespace VirtoCommerce.SiteBuilder.Data.Theme;

/// <summary>
/// Copies the builder's files out of a store's theme folder into the builder's own root, once per store and theme. The copy is done when
/// its marker, written after the last file, is there: until then every run copies every file again, as a stopped run may have cut one short.
/// </summary>
public class ThemeStorageMigration(IDistributedLock distributedLock, ILogger<ThemeStorageMigration> logger)
{
    internal const string MarkerFile = "theme-folder-copied.json";

    private const string FolderType = "folder";

    private readonly ConcurrentDictionary<string, Lazy<Task<bool>>> _migrations = new(StringComparer.Ordinal);

    public static string GetLockResource(string storeId) => $"SiteBuilder:ThemeMigration:{storeId}";

    /// <summary>
    /// Waits for the copy before the builder's root is opened. The store's own theme with no folder has nothing to copy, so it is marked as copied:
    /// what the builder writes is its own from then on, and a folder deployed later is not copied over it.
    /// </summary>
    /// <param name="isStoresTheme">Whether the theme is the store's own, the only one the builder writes to; another theme with no folder is not marked.</param>
    public virtual async Task MigrateAsync(string storeId, string themeName, bool isStoresTheme, Func<IBlobContentStorageProvider> themeFolder,
        Func<IBlobContentStorageProvider> builderRoot, CancellationToken cancellationToken = default)
    {
        // one request's cancellation must not fail the copy the store's other requests wait for
        if (!await StartAsync(storeId, themeName, themeFolder, builderRoot).WaitAsync(cancellationToken) && isStoresTheme)
        {
            await CopyUnderLockAsync(storeId, themeName, themeFolder(), builderRoot(), cancellationToken);
        }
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

        // nobody waits for it, so its failure is logged here; the next request tries again
        _ = migration.ContinueWith(x => logger.LogError(x.Exception, "Could not copy the Site Builder files of store {StoreId} from theme folder {ThemeName}.",
            storeId, themeName), CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);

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

    /// <returns>Whether the copy is done; a theme with no folder is not, as a reader leaves it to be copied once it is deployed.</returns>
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

        return await CopyUnderLockAsync(storeId, themeName, themeFolder, builderRoot, CancellationToken.None);
    }

    protected virtual Task<bool> CopyUnderLockAsync(string storeId, string themeName, IBlobContentStorageProvider themeFolder,
        IBlobContentStorageProvider builderRoot, CancellationToken cancellationToken)
    {
        // a node waits for another node's copy however long it takes; a request waits only as long as its own token lets it
        return distributedLock.ExecuteAsync(GetLockResource(storeId), lockToken => CopyAsync(storeId, themeName, themeFolder, builderRoot, lockToken),
            Timeout.InfiniteTimeSpan, cancellationToken);
    }

    protected virtual async Task<bool> CopyAsync(string storeId, string themeName, IBlobContentStorageProvider themeFolder, IBlobContentStorageProvider builderRoot,
        CancellationToken cancellationToken)
    {
        if (await IsMarkedAsync(builderRoot, themeName))
        {
            return true;
        }

        var files = await ListBuilderFilesAsync(themeFolder, themeName);
        foreach (var path in files.Select(x => x.RelativeUrl))
        {
            using var content = new MemoryStream();
            await using (var source = await themeFolder.OpenReadAsync(path))
            {
                await source.CopyToAsync(content, cancellationToken);
            }

            // a file cut short would be committed over the whole copy a node holding the lock since then may have written
            cancellationToken.ThrowIfCancellationRequested();
            content.Position = 0;
            await using var target = await builderRoot.OpenWriteAsync(path);
            await content.CopyToAsync(target, CancellationToken.None);
        }

        // written last, and only under the lock: a copy that stopped or lost its lock before it is run again
        cancellationToken.ThrowIfCancellationRequested();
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
                else if (entry.Type != FolderType && ThemeStorage.IsBuilderPath(pathInTheme))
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
