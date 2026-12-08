using VirtoCommerce.ContentModule.Core.Services;

namespace VirtoCommerce.SiteBuilder.Data.Theme;

/// <summary>A theme's files to read only: the theme folder a copy is still taking them from must not be written to.</summary>
public class ReadOnlyThemeStorage(IBlobContentStorageProvider provider, IPublishingService publishingService, string themeName)
    : ThemeStorage(provider, publishingService, themeName)
{
    public override Task WriteAsync(string file, string content) => Task.FromException(ReadOnly());

    public override Task RemoveAsync(IEnumerable<string> files) => Task.FromException(ReadOnly());

    protected virtual InvalidOperationException ReadOnly() =>
        new($"The files of theme '{ThemeName}' are open for reading only: open them with IThemeStorageFactory.OpenAsync to write.");
}
