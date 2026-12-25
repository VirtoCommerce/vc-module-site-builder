namespace VirtoCommerce.SiteBuilder.Core.Theme;

/// <summary>The CSS the storefront's preview built from the design's sources.</summary>
public class ThemeDesignCssSaveRequest
{
    /// <summary>The design built, as "sb-acme"; null for the one the store shows, or the only one.</summary>
    public string Theme { get; set; }

    public string Css { get; set; }

    /// <summary>The hash of the sources it was built from, which must be those stored.</summary>
    public string SourcesHash { get; set; }

    /// <summary>The version of the storefront that built it.</summary>
    public string BuiltWith { get; set; }
}
