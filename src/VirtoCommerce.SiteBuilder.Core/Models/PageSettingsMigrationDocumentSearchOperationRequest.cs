namespace VirtoCommerce.SiteBuilder.Core.Models;

public class PageSettingsMigrationDocumentSearchOperationRequest : SiteBuilderOperationRequest
{
    public string RunId { get; set; }

    /// <summary><c>null</c> returns every outcome except <see cref="PageSettingsMigrationOutcome.Unchanged"/>.</summary>
    public PageSettingsMigrationOutcome? Outcome { get; set; }

    public int Skip { get; set; }

    public int Take { get; set; } = ModuleConstants.PageSettingsMigration.DefaultPageSize;
}
