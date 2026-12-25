namespace VirtoCommerce.SiteBuilder.Core.Models;

public class PreviewThemeLinkRequest
{
    public string StoreId { get; set; }

    /// <summary>The design to show, a built-in one or an own one; null for the one chosen in the store's draft.</summary>
    public string Theme { get; set; }
}
