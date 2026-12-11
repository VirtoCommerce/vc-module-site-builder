namespace VirtoCommerce.SiteBuilder.Core.Theme;

public interface IThemeStorageFactory
{
    /// <summary>
    /// Waits for the one-time copy of the builder's files out of the theme folder. A writer opens it before it takes the theme lock, so that a
    /// server still copying holds up no other theme write.
    /// </summary>
    Task<IThemeStorage> OpenAsync(string storeId, CancellationToken cancellationToken = default);

    /// <inheritdoc cref="OpenAsync(string, CancellationToken)"/>
    Task<IThemeStorage> OpenAsync(string storeId, string themeName, CancellationToken cancellationToken = default);

    /// <summary>
    /// The store's theme for a read that must not wait for the one-time copy of the builder's files out of the theme folder: until the copy is
    /// done, it reads them in the theme folder. Its writes fail with <see cref="InvalidOperationException"/>.
    /// </summary>
    Task<IThemeStorage> OpenForReadingAsync(string storeId, CancellationToken cancellationToken = default);

    Task<string> GetThemeNameAsync(string storeId);

    /// <summary>
    /// The content base path of a store's file: the builder's own root for a theme file the builder writes, so that a deploy of the theme
    /// package does not take it; the content module's path for any other file.
    /// </summary>
    /// <param name="themeName">The theme a file of another content type is resolved for; a builder file is in the theme its path names.</param>
    /// <param name="path">The file or folder, relative to the content type's base path, as "default/templates/product.json".</param>
    Task<string> GetContentBasePathAsync(string contentType, string storeId, string themeName, string path, CancellationToken cancellationToken = default);
}
