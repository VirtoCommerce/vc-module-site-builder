namespace VirtoCommerce.SiteBuilder.Core.Theme;

/// <summary>
/// The design the store shows: a built-in one, as "soft", or an own one by its name; null for the storefront's default. A deleted design chosen
/// shows its base.
/// </summary>
public class ThemeDesignListChoice
{
    /// <summary>What the store shows once the theme's drafts are published.</summary>
    public string Draft { get; set; }

    /// <summary>What the store shows now.</summary>
    public string Live { get; set; }
}
