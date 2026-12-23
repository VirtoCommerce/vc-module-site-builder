namespace VirtoCommerce.SiteBuilder.Core.Theme;

/// <summary>The sources of a theme's design as the designer edits them: their drafts, else what is live.</summary>
public class ThemeDesignSources
{
    /// <summary>The design's name; null when the theme has no design.</summary>
    public string Theme { get; set; }

    /// <summary>The name the owner gave the design, as "Acme spring"; null when it has none.</summary>
    public string Title { get; set; }

    /// <summary>The built-in design the design was made from, as "soft"; null when it is not known.</summary>
    public string Base { get; set; }

    /// <summary>
    /// The design the store shows, its draft over what is live: a built-in design of the storefront, as "soft", or the name of the theme's own
    /// design. Null shows the own design when there is one, else the storefront's default.
    /// </summary>
    public string Choice { get; set; }

    /// <summary>The own design deleted since the last publication, which <see cref="IThemeDesignService.RestoreAsync"/> brings back; null for none.</summary>
    public ThemeDesignDeleted Deleted { get; set; }

    /// <summary>The sources by their path in the design's folder.</summary>
    public IDictionary<string, string> Files { get; set; } = new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>The hash of <see cref="Files"/>, which a save of the sources names as the version it replaces.</summary>
    public string SourcesHash { get; set; }

    /// <summary>What the saved CSS was built from and with; null before the designer builds it.</summary>
    public ThemeDesignBuild Build { get; set; }

    /// <summary>The theme has a design, and its CSS is missing or was built from other sources: the designer builds it again.</summary>
    public bool Stale { get; set; }
}
