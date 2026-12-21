namespace VirtoCommerce.SiteBuilder.Core.Theme;

/// <summary>The sources of a theme's design as the designer edits them: their drafts, else what is live.</summary>
public class ThemeDesignSources
{
    /// <summary>The design's name; null when the theme has no design.</summary>
    public string Theme { get; set; }

    /// <summary>The sources by their path in the design's folder.</summary>
    public IDictionary<string, string> Files { get; set; } = new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>The hash of <see cref="Files"/>, which a save of the sources names as the version it replaces.</summary>
    public string SourcesHash { get; set; }

    /// <summary>What the saved CSS was built from and with; null before the designer builds it.</summary>
    public ThemeDesignBuild Build { get; set; }

    /// <summary>The theme has a design, and its CSS is missing or was built from other sources: the designer builds it again.</summary>
    public bool Stale { get; set; }
}
