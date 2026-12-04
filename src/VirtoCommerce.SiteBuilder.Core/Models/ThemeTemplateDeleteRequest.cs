namespace VirtoCommerce.SiteBuilder.Core.Models;

public class ThemeTemplateDeleteRequest : SiteBuilderOperationRequest
{
    /// <summary>The key of an alternate template, e.g. "product.with-video".</summary>
    public string Key { get; set; }

    /// <summary>The version of the template the caller read; without one the template is deleted whatever it holds.</summary>
    public string ETag { get; set; }
}
