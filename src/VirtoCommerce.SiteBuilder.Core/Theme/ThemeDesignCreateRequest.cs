namespace VirtoCommerce.SiteBuilder.Core.Theme;

/// <summary>
/// A new own design, made from the example folder the storefront's catalog has for a built-in design, or a copy of one of the theme's own
/// designs.
/// </summary>
public class ThemeDesignCreateRequest
{
    /// <summary>The built-in design it starts from, as "soft"; not taken with <see cref="CopyOf"/>.</summary>
    public string Base { get; set; }

    /// <summary>The own design it copies, as "sb-acme"; null makes it from <see cref="Base"/>.</summary>
    public string CopyOf { get; set; }

    /// <summary>
    /// The name the owner gives it, as "Acme spring"; its technical name, "sb-acme-spring", is made from it. A copy without one is called after
    /// the design it copies, with " (copy)".
    /// </summary>
    public string Title { get; set; }

    /// <summary>The catalog of the storefront previewed, which holds the example folders; null for the store's current one.</summary>
    public string CatalogHash { get; set; }

    /// <summary>
    /// True leaves the store showing the design it shows, as the designer opens a new design without choosing it; false, the default, has the
    /// store show a design made from <see cref="Base"/>. A copy never changes the design the store shows.
    /// </summary>
    public bool KeepChoice { get; set; }

    /// <summary>True checks the request and answers the design it would make, without saving it.</summary>
    public bool DryRun { get; set; }
}
