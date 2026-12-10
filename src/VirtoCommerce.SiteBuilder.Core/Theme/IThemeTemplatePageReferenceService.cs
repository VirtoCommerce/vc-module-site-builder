namespace VirtoCommerce.SiteBuilder.Core.Theme;

/// <summary>The pages of a store whose settings name a template. Checks no permission.</summary>
public interface IThemeTemplatePageReferenceService
{
    /// <summary>Each page whose draft or published version names the template, once, archived pages left out.</summary>
    Task<IList<ThemeTemplateReference>> FindAsync(string storeId, string key, CancellationToken cancellationToken = default);
}
