namespace VirtoCommerce.SiteBuilder.Core.Theme;

/// <summary>The designs a store's theme can show: the storefront's built-in ones and the theme's own, as the designer's gallery lists them.</summary>
public class ThemeDesignList
{
    public ThemeDesignListChoice Choice { get; set; }

    /// <summary>How many own designs the theme keeps at most, deleted ones counted until the next publication removes them.</summary>
    public int Limit { get; set; }

    /// <summary>The storefront's built-in designs in its order; empty when its catalog names none.</summary>
    public IList<ThemeDesignBuiltIn> BuiltIns { get; set; } = new List<ThemeDesignBuiltIn>();

    /// <summary>The theme's own designs, deleted ones too, the oldest first.</summary>
    public IList<ThemeDesignSummary> Designs { get; set; } = new List<ThemeDesignSummary>();
}
