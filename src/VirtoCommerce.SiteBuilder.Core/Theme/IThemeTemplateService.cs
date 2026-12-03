namespace VirtoCommerce.SiteBuilder.Core.Theme;

/// <summary>Deletes alternate templates of a store's theme. Checks no permission: the caller checks the user.</summary>
public interface IThemeTemplateService
{
    /// <summary>
    /// Deletes the template in the theme's draft, unless a template rule or a page names it, when <see cref="ThemeTemplateDeleteResult.References"/>
    /// lists them and nothing is deleted. A published template gets a draft that deletes it, which a theme publication puts live and a Discard
    /// takes back; a template never published loses its draft, its only copy.
    /// </summary>
    /// <param name="eTag">The version of the template the caller read, as the designer reads it; <c>null</c> deletes it whatever it holds.</param>
    /// <exception cref="ArgumentException">The key is not that of an alternate template: product, category and page cannot be deleted.</exception>
    /// <exception cref="KeyNotFoundException">The theme has no such template, or its draft deletes it already.</exception>
    /// <exception cref="Models.SiteBuilderContentConflictException">The template is not at <paramref name="eTag"/>.</exception>
    Task<ThemeTemplateDeleteResult> DeleteAsync(string storeId, string key, string eTag, CancellationToken cancellationToken = default);

    /// <summary>The template rules of the theme, with its drafts, and the pages of the store that name the template.</summary>
    Task<IList<ThemeTemplateReference>> FindReferencesAsync(string storeId, string key, CancellationToken cancellationToken = default);
}
