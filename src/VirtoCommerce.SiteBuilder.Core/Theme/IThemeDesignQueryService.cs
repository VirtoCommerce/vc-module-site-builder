namespace VirtoCommerce.SiteBuilder.Core.Theme;

/// <summary>What the storefront reads of the designs of a store's theme: the CSS a publication put live, and the preview of the drafts.</summary>
public interface IThemeDesignQueryService
{
    /// <summary>A CSS file a publication of the store put live, by the hash of its content; null when there is none.</summary>
    Task<string> GetPublishedCssAsync(string storeId, string cssHash, CancellationToken cancellationToken = default);

    /// <summary>
    /// How the theme looks by its drafts, with their live files where there is none. The caller checks who asks: it is not public.
    /// </summary>
    /// <param name="theme">The design to show, a built-in one or an own one; null for the one the store shows by its drafts.</param>
    /// <returns>Null for no such store or design, a deleted one, and an own one whose CSS was not built from its sources.</returns>
    Task<ThemePreview> GetPreviewAsync(string storeId, string theme, CancellationToken cancellationToken = default);
}
