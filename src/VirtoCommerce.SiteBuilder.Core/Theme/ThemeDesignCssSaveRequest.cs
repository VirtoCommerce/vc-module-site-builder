namespace VirtoCommerce.SiteBuilder.Core.Theme;

/// <summary>The CSS the storefront's preview built from the design's sources.</summary>
public class ThemeDesignCssSaveRequest
{
    public string Css { get; set; }

    /// <summary>The hash of the sources it was built from, which must be those stored.</summary>
    public string SourcesHash { get; set; }

    /// <summary>The version of the storefront that built it.</summary>
    public string BuiltWith { get; set; }
}
