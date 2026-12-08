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
        await MigrateAsync(storeId, themeName, cancellationToken);

        return CreateStorage(CreateBuilderProvider(storeId, themeName), themeName);
    }

    public virtual async Task<IThemeStorage> OpenForReadingAsync(string storeId, CancellationToken cancellationToken = default)
    {
        var themeName = await GetThemeNameAsync(storeId);
        var package = CreatePackageProvider(storeId, themeName);
        var builderRootReadable = await themeStorageMigration.IsBuilderRootReadableAsync(storeId, themeName, () => package,
            () => CreateBuilderProvider(storeId, themeName), cancellationToken);

        // until the copy is done, the theme folder holds what it is taking from it
        return CreateReadOnlyStorage(builderRootReadable ? CreateBuilderProvider(storeId, themeName) : package, themeName);
    }

    public virtual async Task<string> GetContentBasePathAsync(string contentType, string storeId, string themeName, string path,
        CancellationToken cancellationToken = default)
    {
        if (!ThemeStorage.IsBuilderContent(contentType, path))
        {
            return contentPathResolver.GetContentBasePath(contentType, storeId, themeName);
        }

        // the theme the file is in, which a request may name apart from it
        var fileTheme = SiteBuilderContentPaths.GetThemeName(path);
        await MigrateAsync(storeId, fileTheme, cancellationToken);

        return GetBuilderBasePath(storeId, fileTheme);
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

    protected virtual IThemeStorage CreateReadOnlyStorage(IBlobContentStorageProvider provider, string themeName)
    {
        return new ReadOnlyThemeStorage(provider, publishingService, themeName);
    }

    /// <summary>The builder's root is read only once the files it wrote to the theme folder before are copied there.</summary>
    protected virtual Task MigrateAsync(string storeId, string themeName, CancellationToken cancellationToken) =>
        themeStorageMigration.MigrateAsync(storeId, themeName, () => CreatePackageProvider(storeId, themeName), () => CreateBuilderProvider(storeId, themeName),
            cancellationToken);

    protected virtual string GetBuilderBasePath(string storeId, string themeName) =>
        contentPathResolver.GetContentBasePath(ModuleConstants.Theme.ContentType, storeId, themeName);

    protected virtual IBlobContentStorageProvider CreateBuilderProvider(string storeId, string themeName) =>
        blobContentStorageProviderFactory.CreateProvider(GetBuilderBasePath(storeId, themeName));

    protected virtual IBlobContentStorageProvider CreatePackageProvider(string storeId, string themeName) =>
        blobContentStorageProviderFactory.CreateProvider(contentPathResolver.GetContentBasePath(ContentConstants.ContentTypes.Themes, storeId, themeName));
}
