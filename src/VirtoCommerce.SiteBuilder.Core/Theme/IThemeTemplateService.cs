namespace VirtoCommerce.SiteBuilder.Core.Theme;

/// <summary>Deletes alternate templates of a store's theme. Checks no permission: the caller checks the user.</summary>
public interface IThemeTemplateService
{
    /// <summary>
    /// Deletes the template in the theme's draft, unless a template rule or a page names it and the storefront has no such template built in, when <see cref="ThemeTemplateDeleteResult.References"/>
    /// lists them and nothing is deleted. A published template gets a draft that deletes it, which a theme publication puts live and a Discard
    /// takes back; a template never published loses its draft, its only copy.
    /// </summary>
    /// <param name="eTag">Required: the version of the template the caller read, as the designer reads it.</param>
    /// <exception cref="ArgumentException">The key is not that of an alternate template, as product, category and page cannot be deleted, or no eTag is given.</exception>
    /// <exception cref="KeyNotFoundException">The theme has no such template, or its draft deletes it already.</exception>
    /// <exception cref="Models.SiteBuilderContentConflictException">The template is not at <paramref name="eTag"/>.</exception>
    Task<ThemeTemplateDeleteResult> DeleteAsync(string storeId, string key, string eTag, CancellationToken cancellationToken = default);

    /// <summary>
    /// The template rules of the theme, with its drafts, and the pages of the store that name the template; none for a template the storefront
    /// has built in, such as product.b2c, as they still get the storefront's own when the theme's is deleted.
    /// </summary>
    Task<IList<ThemeTemplateReference>> FindReferencesAsync(string storeId, string key, CancellationToken cancellationToken = default);
}
