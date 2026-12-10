namespace VirtoCommerce.SiteBuilder.Core.Models;

public class PreviewPageLinkRequest
{
    public string StoreId { get; set; }

    /// <summary>The id the storefront's preview page reads: a page group's, a page's, or a content file's document id.</summary>
    public string PageId { get; set; }
}
