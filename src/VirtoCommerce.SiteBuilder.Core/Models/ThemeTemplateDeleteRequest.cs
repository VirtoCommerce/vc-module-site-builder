namespace VirtoCommerce.SiteBuilder.Core.Models;

public class ThemeTemplateDeleteRequest : SiteBuilderOperationRequest
{
    public string Key { get; set; }

    /// <summary>The version of the template the caller read: only that version is deleted.</summary>
    public string ETag { get; set; }
}
