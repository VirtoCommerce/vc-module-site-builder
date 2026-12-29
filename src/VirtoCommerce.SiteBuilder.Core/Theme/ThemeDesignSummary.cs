namespace VirtoCommerce.SiteBuilder.Core.Theme;

/// <summary>An own design of a store's theme, as a list of the designs shows it, without its files.</summary>
public class ThemeDesignSummary
{
    /// <summary>The design's technical name, as "sb-acme": the value of html[data-design], which never changes.</summary>
    public string Name { get; set; }

    /// <summary>The name the owner gave it, as "Acme"; null when it has none, as a design an agent made.</summary>
    public string Title { get; set; }

    /// <summary>The built-in design it was made from, as "soft"; null when it is not known.</summary>
    public string Base { get; set; }

    /// <summary>When it was made, in ISO 8601 UTC; null when it is not known.</summary>
    public string Created { get; set; }

    /// <summary>Deleted since the last publication, which removes it; until then it can be brought back.</summary>
    public bool Deleted { get; set; }

    /// <summary>
    /// A deletion made now can be undone until the next publication: false for a design whose sources do not read, which a deletion loses for
    /// good. For one deleted already, it can be brought back now.
    /// </summary>
    public bool CanUndoDelete { get; set; }

    /// <summary>It has changes the next publication puts live.</summary>
    public bool HasDraft { get; set; }

    /// <summary>A publication put it live.</summary>
    public bool IsLive { get; set; }

    /// <summary>Its CSS is missing or was built from other sources: the designer builds it again.</summary>
    public bool Stale { get; set; }

    /// <summary>The hash of its sources, which a write of the design names as the version it replaces; null for a broken one.</summary>
    public string SourcesHash { get; set; }

    /// <summary>One of <see cref="ThemeDesignStatus"/>.</summary>
    public string Status { get; set; }
}
