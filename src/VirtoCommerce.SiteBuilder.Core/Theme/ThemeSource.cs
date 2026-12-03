using Newtonsoft.Json.Linq;

namespace VirtoCommerce.SiteBuilder.Core.Theme;

public class ThemeSource
{
    public string ThemeName { get; set; }

    public IDictionary<string, JToken> Templates { get; set; } = new Dictionary<string, JToken>();

    public JToken Rules { get; set; }

    public JToken Header { get; set; }

    public JToken Footer { get; set; }

    public JToken Brand { get; set; }

    public JToken SettingsData { get; set; }

    public JToken Palette { get; set; }

    public JToken PaletteDark { get; set; }

    public IDictionary<string, JToken> CustomSections { get; set; } = new Dictionary<string, JToken>();

    public IDictionary<string, string> Drafts { get; set; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    public IList<string> InvalidFiles { get; set; } = new List<string>();

    /// <summary>
    /// The templates, the header and the footer as they are live, where they were read. A type they place is one the theme already holds, so a
    /// section of a type the storefront has dropped, as when its plugin is off, does not keep the theme from being saved or published.
    /// </summary>
    public ThemeSource Published { get; set; }
}
