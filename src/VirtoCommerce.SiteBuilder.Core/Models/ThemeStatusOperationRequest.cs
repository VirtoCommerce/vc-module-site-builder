namespace VirtoCommerce.SiteBuilder.Core.Models;

public class ThemeStatusOperationRequest : SiteBuilderOperationRequest
{
    /// <summary>False leaves the versions of the drafts out of the answer, for a caller that does not publish: they take a read of the whole theme.</summary>
    public bool IncludeDraftVersions { get; set; } = true;
}
