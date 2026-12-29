using VirtoCommerce.ContentModule.Core;
using VirtoCommerce.ContentModule.Core.Services;
using VirtoCommerce.SiteBuilder.Core;
using VirtoCommerce.SiteBuilder.Core.Theme;
using VirtoCommerce.SiteBuilder.Data.Validation;
using VirtoCommerce.Platform.Core.Common;
using VirtoCommerce.StoreModule.Core.Model;
using VirtoCommerce.StoreModule.Core.Services;

namespace VirtoCommerce.SiteBuilder.Data.Theme;

public class ThemeStorageFactory(
    IStoreService storeService,
    IContentPathResolver contentPathResolver,
    IBlobContentStorageProviderFactory blobContentStorageProviderFactory,
    IPublishingService publishingService,
    ThemeStorageMigration themeStorageMigration) : IThemeStorageFactory
{
    public virtual async Task<IThemeStorage> OpenAsync(string storeId, CancellationToken cancellationToken = default)
    {
        return await OpenAsync(storeId, await GetThemeNameAsync(storeId), cancellationToken);
    }

    public virtual async Task<IThemeStorage> OpenAsync(string storeId, string themeName, CancellationToken cancellationToken = default)
    {
        storeId = await GetStoredIdAsync(storeId);
        await MigrateAsync(storeId, themeName, cancellationToken);

        return CreateStorage(CreateBuilderProvider(storeId, themeName), themeName);
    }

    public virtual async Task<IThemeStorage> OpenForReadingAsync(string storeId, CancellationToken cancellationToken = default)
    {
        storeId = await GetStoredIdAsync(storeId);
        var themeName = await GetThemeNameAsync(storeId);
        var themeFolder = CreateThemeFolderProvider(storeId, themeName);
        var builderRootReadable = IsBuilderRootTheThemeFolder(storeId, themeName) ||
            await themeStorageMigration.IsBuilderRootReadableAsync(storeId, themeName, () => themeFolder, () => CreateBuilderProvider(storeId, themeName),
                cancellationToken);

        return new ReadOnlyThemeStorage(CreateStorage(builderRootReadable ? CreateBuilderProvider(storeId, themeName) : themeFolder, themeName));
    }

    public virtual async Task<string> GetContentBasePathAsync(string contentType, string storeId, string themeName, string path,
        CancellationToken cancellationToken = default)
    {
        if (!ThemeStorage.IsBuilderContent(contentType, path))
        {
            return contentPathResolver.GetContentBasePath(contentType, storeId, themeName);
        }

        storeId = await GetStoredIdAsync(storeId);
        var fileTheme = SiteBuilderContentPaths.GetThemeName(path);
        await MigrateAsync(storeId, fileTheme, cancellationToken);

        return GetBuilderBasePath(storeId, fileTheme);
    }

    public virtual async Task<string> GetThemeNameAsync(string storeId)
    {
        var store = await GetStoreAsync(storeId);
        var themeName = store?.DynamicProperties?
            .FirstOrDefault(x => x.Name == ModuleConstants.Theme.ThemeNamePropertyName)?
            .Values?.FirstOrDefault()?.Value?.ToString();

        return string.IsNullOrEmpty(themeName) ? ModuleConstants.Theme.DefaultThemeName : themeName;
    }

    /// <summary>The id as the store has it: a store is found whatever the case of the id asked for, while a folder may not be.</summary>
    protected virtual async Task<string> GetStoredIdAsync(string storeId) => (await GetStoreAsync(storeId))?.Id ?? storeId;

    private Task<Store> GetStoreAsync(string storeId) => storeService.GetNoCloneAsync(storeId, StoreResponseGroup.DynamicProperties.ToString());

    protected virtual IThemeStorage CreateStorage(IBlobContentStorageProvider provider, string themeName)
    {
        return new ThemeStorage(provider, publishingService, themeName);
    }

    protected virtual async Task MigrateAsync(string storeId, string themeName, CancellationToken cancellationToken)
    {
        if (IsBuilderRootTheThemeFolder(storeId, themeName))
        {
            return;
        }

        var isStoresTheme = string.Equals(themeName, await GetThemeNameAsync(storeId), StringComparison.Ordinal);
        await themeStorageMigration.MigrateAsync(storeId, themeName, isStoresTheme, () => CreateThemeFolderProvider(storeId, themeName),
            () => CreateBuilderProvider(storeId, themeName), cancellationToken);
    }

    /// <summary>A builder's root mapped onto the theme folder holds its files already: a copy of a file onto itself would empty it.</summary>
    protected virtual bool IsBuilderRootTheThemeFolder(string storeId, string themeName) =>
        string.Equals(GetBuilderBasePath(storeId, themeName), GetThemeFolderBasePath(storeId, themeName), StringComparison.Ordinal);

    protected virtual string GetBuilderBasePath(string storeId, string themeName) =>
        contentPathResolver.GetContentBasePath(ModuleConstants.Theme.ContentType, storeId, themeName);

    protected virtual IBlobContentStorageProvider CreateBuilderProvider(string storeId, string themeName) =>
        blobContentStorageProviderFactory.CreateProvider(GetBuilderBasePath(storeId, themeName));

    protected virtual string GetThemeFolderBasePath(string storeId, string themeName) =>
        contentPathResolver.GetContentBasePath(ContentConstants.ContentTypes.Themes, storeId, themeName);

    protected virtual IBlobContentStorageProvider CreateThemeFolderProvider(string storeId, string themeName) =>
        blobContentStorageProviderFactory.CreateProvider(GetThemeFolderBasePath(storeId, themeName));
}
