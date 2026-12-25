using Newtonsoft.Json.Linq;

namespace VirtoCommerce.SiteBuilder.Core.Theme;

/// <summary>How the store's theme looks by its drafts, in the format of the snapshot's parts of the same names.</summary>
public class ThemePreview
{
    /// <summary>Null for the storefront's default design.</summary>
    public ThemePreviewDesign Design { get; set; }

    public ThemePalette Palette { get; set; }

    public JObject Styles { get; set; }
}
