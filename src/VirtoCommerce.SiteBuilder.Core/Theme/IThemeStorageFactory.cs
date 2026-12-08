namespace VirtoCommerce.SiteBuilder.Core.Theme;

public interface IThemeStorageFactory
{
    Task<IThemeStorage> OpenAsync(string storeId);

    Task<IThemeStorage> OpenAsync(string storeId, string themeName, CancellationToken cancellationToken = default);

    Task<string> GetThemeNameAsync(string storeId);

    /// <summary>
    /// The content base path of a store's file: the builder's own root for a theme file the builder writes, so that a deploy of the theme
    /// package does not take it; the content module's path for any other file.
    /// </summary>
    /// <param name="path">The file or folder, relative to the content type's base path, as "default/templates/product.json".</param>
    Task<string> GetContentBasePathAsync(string contentType, string storeId, string themeName, string path, CancellationToken cancellationToken = default);
}
