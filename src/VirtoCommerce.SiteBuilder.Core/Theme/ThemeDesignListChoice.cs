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

    /// <summary>The own design chosen and deleted since, in whose place <see cref="Draft"/> is its base; null when the one chosen stands.</summary>
    public string Deleted { get; set; }
}
