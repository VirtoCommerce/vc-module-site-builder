namespace VirtoCommerce.SiteBuilder.Core.Models;

public class PageSettingsMigrationDocumentSearchRequest : SiteBuilderStoreRequest
{
    public string RunId { get; set; }

    public int Skip { get; set; }

    public int Take { get; set; }
}
