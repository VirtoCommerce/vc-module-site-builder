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
    public virtual async Task<IThemeStorage> OpenAsync(string storeId)
    {
        return await OpenAsync(storeId, await GetThemeNameAsync(storeId));
    }

    public virtual async Task<IThemeStorage> OpenAsync(string storeId, string themeName, CancellationToken cancellationToken = default)
    {
        return CreateStorage(blobContentStorageProviderFactory.CreateProvider(await GetBuilderBasePathAsync(storeId, themeName, cancellationToken)), themeName);
    }

    public virtual async Task<string> GetContentBasePathAsync(string contentType, string storeId, string themeName, string path,
        CancellationToken cancellationToken = default)
    {
        return IsBuilderPath(contentType, path)
            ? await GetBuilderBasePathAsync(storeId, themeName, cancellationToken)
            : contentPathResolver.GetContentBasePath(contentType, storeId, themeName);
    }

    public virtual async Task<string> GetThemeNameAsync(string storeId)
    {
        var store = await storeService.GetNoCloneAsync(storeId, StoreResponseGroup.DynamicProperties.ToString());
        var themeName = store?.DynamicProperties?
            .FirstOrDefault(x => x.Name == ModuleConstants.Theme.ThemeNamePropertyName)?
            .Values?.FirstOrDefault()?.Value?.ToString();

        return string.IsNullOrEmpty(themeName) ? ModuleConstants.Theme.DefaultThemeName : themeName;
    }

    protected virtual IThemeStorage CreateStorage(IBlobContentStorageProvider provider, string themeName)
    {
        return new ThemeStorage(provider, publishingService, themeName);
    }

    /// <summary>The builder's root is read only once the files it wrote to the theme folder before are copied there.</summary>
    protected virtual async Task<string> GetBuilderBasePathAsync(string storeId, string themeName, CancellationToken cancellationToken)
    {
        var basePath = contentPathResolver.GetContentBasePath(ModuleConstants.Theme.ContentType, storeId, themeName);
        var themeFolder = contentPathResolver.GetContentBasePath(ContentConstants.ContentTypes.Themes, storeId, themeName);
        await themeStorageMigration.MigrateAsync(storeId, themeName, blobContentStorageProviderFactory.CreateProvider(themeFolder),
            blobContentStorageProviderFactory.CreateProvider(basePath), cancellationToken);

        return basePath;
    }

    protected virtual bool IsBuilderPath(string contentType, string path) =>
        string.Equals(contentType, ContentConstants.ContentTypes.Themes, StringComparison.OrdinalIgnoreCase) &&
        SiteBuilderContentPaths.IsInsideAThemeFolder(path ?? string.Empty) &&
        ThemeStorage.IsBuilderPath(SiteBuilderContentPaths.GetPathInTheme(path));
}
