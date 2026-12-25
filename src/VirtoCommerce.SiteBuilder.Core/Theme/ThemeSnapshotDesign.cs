using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using VirtoCommerce.Platform.Core.Common;

namespace VirtoCommerce.SiteBuilder.Core.Theme;

/// <summary>
/// The published design of a theme, which a storefront that knows it applies in place of the snapshot's palette and styles. A built-in design of
/// the storefront, as "soft", has its name and no fonts only: no CSS, which the storefront has bundled.
/// </summary>
public class ThemeSnapshotDesign : ICloneable
{
    /// <summary>The value the storefront sets html[data-design] and html[data-preset] to.</summary>
    public string Name { get; set; }

    /// <summary>The published CSS, named by its content's hash: a path, which the storefront resolves against its own origin.</summary>
    [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
    public string CssUrl { get; set; }

    [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
    public string SourcesHash { get; set; }

    [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
    public string BuiltWith { get; set; }

    /// <summary>The style sheets of the design's fonts, from its design.json.</summary>
    public IList<string> Fonts { get; set; } = [];

    /// <summary>The colors of the design's light and dark presets.</summary>
    [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
    public ThemePalette Preset { get; set; }

    /// <summary>
    /// The fonts, style tokens and text shadow of the design's styles.json, in the format of the snapshot's styles, which they stand for while
    /// the design is shown; left out when it sets none.
    /// </summary>
    [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
    public JObject Styles { get; set; }

    public virtual object Clone()
    {
        var result = (ThemeSnapshotDesign)MemberwiseClone();

        result.Fonts = Fonts?.ToList();
        result.Preset = Preset?.CloneTyped();
        result.Styles = (JObject)Styles?.DeepClone();

        return result;
    }
}
