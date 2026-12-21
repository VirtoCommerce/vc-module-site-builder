namespace VirtoCommerce.SiteBuilder.Core.Theme;

/// <summary>What the CSS of a theme's design was built from and with, kept beside the CSS.</summary>
public class ThemeDesignBuild
{
    /// <summary>The hash of the sources the storefront's preview built the CSS from.</summary>
    public string SourcesHash { get; set; }

    /// <summary>The version of the storefront that built it, whose breakpoints and utilities the CSS holds.</summary>
    public string BuiltWith { get; set; }

    /// <summary>The SHA-256 of the CSS, which names the file a publication puts it in.</summary>
    public string CssHash { get; set; }
}
