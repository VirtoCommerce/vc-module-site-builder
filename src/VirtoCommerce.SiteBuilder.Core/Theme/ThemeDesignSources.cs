namespace VirtoCommerce.SiteBuilder.Core.Theme;

/// <summary>The sources of one of a theme's own designs as the designer edits them: their drafts, else what is live.</summary>
public class ThemeDesignSources
{
    /// <summary>The design's name; null when the theme has no such design.</summary>
    public string Theme { get; set; }

    /// <summary>The name the owner gave the design, as "Acme spring"; null when it has none.</summary>
    public string Title { get; set; }

    /// <summary>The built-in design the design was made from, as "soft"; null when it is not known.</summary>
    public string Base { get; set; }

    /// <summary>
    /// The design the store shows, its draft over what is live: a built-in design of the storefront, as "soft", or the name of one of the
    /// theme's own designs; null for the storefront's default. A deleted design chosen shows its base.
    /// </summary>
    public string Choice { get; set; }

    /// <summary>
    /// An own design deleted since the last publication, which <see cref="IThemeDesignService.RestoreAsync"/> brings back: this one, else the one
    /// chosen, else the newest of them by when it was made. A read that names a design looks at no other, so null does not say that the theme has none deleted:
    /// <see cref="IThemeDesignService.ListAsync"/> lists them all.
    /// </summary>
    public ThemeDesignDeleted Deleted { get; set; }

    /// <summary>The sources by their path in the design's folder.</summary>
    public IDictionary<string, string> Files { get; set; } = new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>The hash of <see cref="Files"/>, which a save of the sources names as the version it replaces.</summary>
    public string SourcesHash { get; set; }

    /// <summary>What the saved CSS was built from and with; null before the designer builds it.</summary>
    public ThemeDesignBuild Build { get; set; }

    /// <summary>The theme has a design, and its CSS is missing or was built from other sources: the designer builds it again.</summary>
    public bool Stale { get; set; }

    /// <summary>A publication put the design live, so its look can go back to the published one.</summary>
    public bool IsLive { get; set; }
}
