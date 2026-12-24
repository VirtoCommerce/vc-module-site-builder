namespace VirtoCommerce.SiteBuilder.Core.Models;

/// <summary>What the storefront reads the unpublished look of the store's theme with, until it expires.</summary>
public class PreviewThemeLink
{
    public string Link { get; set; }

    public int ExpiresInSeconds { get; set; }
}
