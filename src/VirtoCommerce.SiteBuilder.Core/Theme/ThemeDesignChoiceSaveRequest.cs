namespace VirtoCommerce.SiteBuilder.Core.Theme;

/// <summary>
/// The design the store is to show, saved as a draft that a publication puts live. It names no version it replaces: the last choice saved wins.
/// </summary>
public class ThemeDesignChoiceSaveRequest
{
    /// <summary>
    /// A built-in design of the storefront's catalog, as "classic", or the name of the theme's own design. Empty or null for the storefront's
    /// default, which needs no catalog.
    /// </summary>
    public string Name { get; set; }

    /// <summary>The catalog of the storefront previewed, which names its built-in designs; null for the store's current one.</summary>
    public string CatalogHash { get; set; }

    /// <summary>True checks the choice and answers the design the store would show, without saving it.</summary>
    public bool DryRun { get; set; }
}
