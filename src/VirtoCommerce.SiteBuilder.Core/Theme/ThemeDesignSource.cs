namespace VirtoCommerce.SiteBuilder.Core.Theme;

/// <summary>The design of a theme as a publication reads it: its sources and the CSS built from them.</summary>
public class ThemeDesignSource
{
    /// <summary>The design's name, as "sb-acme": the value of html[data-design] and html[data-preset].</summary>
    public string Name { get; set; }

    /// <summary>The name people see, as "Acme spring"; null when the design has none.</summary>
    public string Title { get; set; }

    /// <summary>The sources by their path in the design's folder, as "designs/sb-acme/index.scss".</summary>
    public IDictionary<string, string> Files { get; set; } = new Dictionary<string, string>(StringComparer.Ordinal);

    public string SourcesHash { get; set; }

    /// <summary>The CSS built from the sources; null before the designer builds it.</summary>
    public string Css { get; set; }

    public ThemeDesignBuild Build { get; set; }

    /// <summary>Where the storefront loads the CSS from once it is published; null for a design not built, or a store id that cannot be in an address.</summary>
    public string CssUrl { get; set; }
}
