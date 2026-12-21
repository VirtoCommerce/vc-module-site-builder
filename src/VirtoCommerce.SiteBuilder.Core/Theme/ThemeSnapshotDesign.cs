using VirtoCommerce.Platform.Core.Common;

namespace VirtoCommerce.SiteBuilder.Core.Theme;

/// <summary>The published design of a theme, which a storefront that knows it applies in place of the snapshot's palette and styles.</summary>
public class ThemeSnapshotDesign : ICloneable
{
    /// <summary>The value the storefront sets html[data-design] and html[data-preset] to.</summary>
    public string Name { get; set; }

    /// <summary>The published CSS, named by its content's hash: a path, which the storefront resolves against its own origin.</summary>
    public string CssUrl { get; set; }

    public string SourcesHash { get; set; }

    public string BuiltWith { get; set; }

    /// <summary>The style sheets of the design's fonts, from its design.json.</summary>
    public IList<string> Fonts { get; set; } = [];

    /// <summary>The colors of the design's light and dark presets.</summary>
    public ThemePalette Preset { get; set; }

    public virtual object Clone()
    {
        var result = (ThemeSnapshotDesign)MemberwiseClone();

        result.Fonts = Fonts?.ToList();
        result.Preset = Preset?.CloneTyped();

        return result;
    }
}
