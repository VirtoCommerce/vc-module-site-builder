using System.Collections.Generic;

namespace VirtoCommerce.SiteBuilder.Web.Models;

public class ThemePublishRequest
{
    /// <summary>The <c>draftVersions</c> of the theme status reviewed. Required in a body; without a body the drafts go live whatever they hold.</summary>
    public IDictionary<string, string> ExpectedVersions { get; set; }
}
