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

    public JToken Styles { get; set; }

    public IDictionary<string, JToken> CustomSections { get; set; } = new Dictionary<string, JToken>();

    public IDictionary<string, string> Drafts { get; set; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    public IList<string> InvalidFiles { get; set; } = new List<string>();

    /// <summary>
    /// The live templates, header and footer of the files read, which the validator compares as the content guard leaves them: only those and
    /// their <see cref="InvalidFiles"/> are set. Null keeps no item of a type the catalog lacks.
    /// </summary>
    public ThemeSource Live { get; set; }

    /// <summary>The templates whose draft deletes them, by key: they are in <see cref="Drafts"/>, and not in <see cref="Templates"/>.</summary>
    public ISet<string> DeletedTemplates { get; set; } = new HashSet<string>(StringComparer.Ordinal);

    /// <summary>The theme's design with its drafts, when the theme has one and drafts are read; its drafts are in <see cref="Drafts"/>.</summary>
    public ThemeDesignSource Design { get; set; }

    /// <summary>
    /// The storefront's built-in design the store is to show, as "soft", when drafts are read and one is chosen: then <see cref="Design"/> is
    /// null, as the own design is not shown, though its drafts go live with the rest.
    /// </summary>
    public string BuiltInDesign { get; set; }

    /// <summary>
    /// The publication changes which own design is shown, or that one's sources, and with them the preset that stands for the theme's palette.
    /// </summary>
    public bool ShownPresetChanged { get; set; }

    /// <summary>The designs whose drafts stay drafts as they do not read, by their title: the store shows another design, so the rest goes live.</summary>
    public IList<string> DesignsLeftOut { get; set; } = new List<string>();
}
