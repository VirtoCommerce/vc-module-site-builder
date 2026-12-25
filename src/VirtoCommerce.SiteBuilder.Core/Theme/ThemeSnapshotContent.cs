using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using VirtoCommerce.Platform.Core.Common;

namespace VirtoCommerce.SiteBuilder.Core.Theme;

public class ThemeSnapshotContent : ICloneable
{
    public int Format { get; set; }

    public int Publication { get; set; }

    public DateTime PublishedDate { get; set; }

    public string Theme { get; set; }

    public string CultureName { get; set; }

    public string CatalogHash { get; set; }

    public ThemeTemplateRules Rules { get; set; }

    public IDictionary<string, JObject> Templates { get; set; }

    [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
    public JObject Header { get; set; }

    [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
    public JObject Footer { get; set; }

    public ThemeBrand Brand { get; set; }

    [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
    public ThemePalette Palette { get; set; }

    /// <summary>The fonts, the style tokens of a text value and a text shadow of the theme's file; left out when it sets none.</summary>
    [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
    public JObject Styles { get; set; }

    [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
    public IDictionary<string, JObject> CustomSections { get; set; }

    /// <summary>The public address of the store's asset library, which an image of a custom section starts with; left out when it gives none.</summary>
    [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
    public string AssetsBaseUrl { get; set; }

    public IList<string> Menus { get; set; }

    /// <summary>
    /// The theme's published design, which outranks <see cref="Palette"/> and <see cref="Styles"/> for a storefront that knows it; left out when the
    /// theme has none. A storefront that does not know it reads the rest of the snapshot as before.
    /// </summary>
    [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
    public ThemeSnapshotDesign Design { get; set; }

    public virtual object Clone()
    {
        var result = (ThemeSnapshotContent)MemberwiseClone();

        result.Rules = Rules?.CloneTyped();
        result.Templates = CloneObjects(Templates);
        result.Header = (JObject)Header?.DeepClone();
        result.Footer = (JObject)Footer?.DeepClone();
        result.Brand = Brand?.CloneTyped();
        result.Palette = Palette?.CloneTyped();
        result.Styles = (JObject)Styles?.DeepClone();
        result.CustomSections = CloneObjects(CustomSections);
        result.Menus = Menus?.ToList();
        result.Design = Design?.CloneTyped();

        return result;
    }

    private static Dictionary<string, JObject> CloneObjects(IDictionary<string, JObject> objects) =>
        objects?.ToDictionary(x => x.Key, x => (JObject)x.Value?.DeepClone());
}
