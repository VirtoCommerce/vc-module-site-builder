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

        return CreateStorage(CreateBuilderProvider(storeId, themeName), CreatePackageProvider(storeId, themeName), themeName);
    }

    public virtual async Task<IThemeStorage> OpenForReadingAsync(string storeId, CancellationToken cancellationToken = default)
    {
        var themeName = await GetThemeNameAsync(storeId);
        var package = CreatePackageProvider(storeId, themeName);

        return await themeStorageMigration.IsMigratedAsync(storeId, themeName, () => package, () => CreateBuilderProvider(storeId, themeName))
            ? CreateStorage(CreateBuilderProvider(storeId, themeName), package, themeName)
            // the theme folder holds what the copy is taking from it
            : CreateStorage(package, package, themeName);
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

    protected virtual IThemeStorage CreateStorage(IBlobContentStorageProvider provider, IBlobContentStorageProvider packageProvider, string themeName)
    {
        return new ThemeStorage(provider, publishingService, themeName, packageProvider);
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
