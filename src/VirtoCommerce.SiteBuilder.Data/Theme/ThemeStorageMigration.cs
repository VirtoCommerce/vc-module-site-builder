using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using VirtoCommerce.ContentModule.Core.Services;
using VirtoCommerce.Platform.Core.DistributedLock;

namespace VirtoCommerce.SiteBuilder.Data.Theme;

/// <summary>
/// Copies the files the builder wrote into a theme folder, before it kept them under its own root, to that root: once per store and theme,
/// into a root that holds none of the theme's files yet. The theme folder keeps its copies.
/// </summary>
public class ThemeStorageMigration(IDistributedLock distributedLock, ILogger<ThemeStorageMigration> logger)
{
    private const string FolderType = "folder";

    private readonly ConcurrentDictionary<string, Lazy<Task>> _migrations = new(StringComparer.Ordinal);

    public static string GetLockResource(string storeId) => $"SiteBuilder:ThemeMigration:{storeId}";

    public virtual async Task MigrateAsync(string storeId, string themeName, IBlobContentStorageProvider themeFolder, IBlobContentStorageProvider builderRoot,
        CancellationToken cancellationToken = default)
    {
        var key = $"{storeId}/{themeName}";
        // one request's cancellation must not fail the migration the store's other requests wait for
        var migration = _migrations.GetOrAdd(key, _ => new Lazy<Task>(() => MigrateUnderLockAsync(storeId, themeName, themeFolder, builderRoot)));

        try
        {
            await migration.Value.WaitAsync(cancellationToken);
        }
        catch when (migration.Value.IsFaulted)
        {
            _migrations.TryRemove(new KeyValuePair<string, Lazy<Task>>(key, migration));
            throw;
        }
    }

    protected virtual Task MigrateUnderLockAsync(string storeId, string themeName, IBlobContentStorageProvider themeFolder, IBlobContentStorageProvider builderRoot) =>
        distributedLock.ExecuteAsync(GetLockResource(storeId), lockToken => CopyAsync(storeId, themeName, themeFolder, builderRoot, lockToken));

    protected virtual async Task CopyAsync(string storeId, string themeName, IBlobContentStorageProvider themeFolder, IBlobContentStorageProvider builderRoot,
        CancellationToken cancellationToken)
    {
        if ((await builderRoot.SearchAsync(themeName, null)).Results.Count > 0)
        {
            return;
        }

        var files = await ListBuilderFilesAsync(themeFolder, themeName);
        foreach (var file in files)
        {
            await using var source = await themeFolder.OpenReadAsync(file);
            await using var target = await builderRoot.OpenWriteAsync(file);
            await source.CopyToAsync(target, cancellationToken);
        }

        if (files.Count > 0 && logger.IsEnabled(LogLevel.Information))
        {
            logger.LogInformation("Copied {Count} Site Builder files of store {StoreId} from theme folder {ThemeName} to the builder's own root.",
                files.Count, storeId, themeName);
        }
    }

    protected virtual async Task<IList<string>> ListBuilderFilesAsync(IBlobContentStorageProvider themeFolder, string themeName)
    {
        var files = new List<string>();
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
                    files.Add(path);
                }
            }
        }

        return files;
    }

    private static bool HoldsBuilderFiles(string folder) =>
        ThemeStorage.IsBuilderPath(folder) || ThemeStorage.PartFiles.Any(x => x.StartsWith(folder + "/", StringComparison.Ordinal));
}
