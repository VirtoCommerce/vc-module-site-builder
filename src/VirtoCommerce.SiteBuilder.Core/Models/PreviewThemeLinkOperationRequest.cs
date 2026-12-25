namespace VirtoCommerce.SiteBuilder.Core.Models;

public class PreviewThemeLinkOperationRequest : SiteBuilderOperationRequest
{
    /// <inheritdoc cref="PreviewThemeLinkRequest.Theme"/>
    public string Theme { get; set; }
}
