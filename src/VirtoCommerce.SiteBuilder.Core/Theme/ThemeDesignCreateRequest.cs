namespace VirtoCommerce.SiteBuilder.Core.Theme;

/// <summary>A new own design, made from the example folder the storefront's catalog has for a built-in design.</summary>
public class ThemeDesignCreateRequest
{
    /// <summary>The built-in design it starts from, as "soft".</summary>
    public string Base { get; set; }

    /// <summary>The name the owner gives it, as "Acme spring"; its technical name, "sb-acme-spring", is made from it.</summary>
    public string Title { get; set; }

    /// <summary>The catalog of the storefront previewed, which holds the example folders; null for the store's current one.</summary>
    public string CatalogHash { get; set; }
}
