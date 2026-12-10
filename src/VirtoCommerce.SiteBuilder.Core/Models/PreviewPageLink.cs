namespace VirtoCommerce.SiteBuilder.Core.Models;

/// <summary>The page id the storefront's preview page takes in place of the page's own, to show its draft until it expires.</summary>
public class PreviewPageLink
{
    public string PageId { get; set; }

    public int ExpiresInSeconds { get; set; }
}
