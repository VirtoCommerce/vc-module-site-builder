using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace VirtoCommerce.SiteBuilder.Core.Theme;

/// <summary>How the store's theme looks by its drafts, in the format of the snapshot's parts of the same names.</summary>
public class ThemePreview
{
    /// <summary>Null for the storefront's default design.</summary>
    public ThemePreviewDesign Design { get; set; }

    public ThemePalette Palette { get; set; }

    public JObject Styles { get; set; }

    /// <summary>
    /// The public address of the store's asset library, which a font file of the styles starts with; left out when it gives none. It is
    /// for a storefront that got no snapshot to read it from.
    /// </summary>
    [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
    public string AssetsBaseUrl { get; set; }
}
