using System.Globalization;
using Newtonsoft.Json.Linq;
using VirtoCommerce.Platform.Core.Common;
using VirtoCommerce.SiteBuilder.Core;
using VirtoCommerce.SiteBuilder.Core.Theme;

namespace VirtoCommerce.SiteBuilder.Data.Theme;

/// <summary>
/// The colors the storefront shows a theme in: the preset of the own design shown, which takes the place of the theme's palette, else the
/// palette; and how they do against the contrast the palette check asks for.
/// </summary>
internal static class ThemeShownColors
{
    private const string PaletteTokensKey = "paletteTokens";

    /// <summary>The colors shown by the palette they are of, as "light" or "design's light"; empty when the storefront keeps its own preset.</summary>
    public static List<(string Scheme, IDictionary<string, string> Colors)> GetPalettes(ThemeSource source)
    {
        var (light, dark) = (ThemePaletteValues.ReadColors(source.Palette), ThemePaletteValues.ReadColors(source.PaletteDark));
        var owner = string.Empty;
        if (source.Design is { } design)
        {
            (light, dark) = ThemeDesignFiles.ReadPresets(design.Files, design.Name);
            owner = "design's ";
        }

        // without light colors the storefront keeps its preset, whose colors are not known here
        if (light == null)
        {
            return [];
        }

        var palettes = new List<(string Scheme, IDictionary<string, string> Colors)> { (owner + ModuleConstants.Palette.Light, light) };
        if (dark != null)
        {
            palettes.Add((owner + ModuleConstants.Palette.Dark, dark));
        }

        return palettes;
    }

    /// <summary>The tokens the storefront announced; none for a catalog without them.</summary>
    public static ThemePaletteTokens GetTokens(JObject catalog)
    {
        var tokens = AbstractTypeFactory<ThemePaletteTokens>.TryCreateInstance();
        if (catalog?[PaletteTokensKey] is JObject announced)
        {
            tokens.Light = GetStrings(announced[ModuleConstants.Palette.Light]);
            tokens.Dark = GetStrings(announced[ModuleConstants.Palette.Dark]);
        }

        return tokens;
    }

    /// <summary>The pairs of an own design's presets below WCAG 2.2 AA, each named by its preset file.</summary>
    public static IList<string> CheckDesign(IThemePaletteService paletteService, string name, IDictionary<string, string> files, ThemePaletteTokens tokens)
    {
        var (light, dark) = ThemeDesignFiles.ReadPresets(files, name);

        return Check(paletteService, light, dark, tokens)
            .Select(x => GetError(x, x.Scheme == ModuleConstants.Palette.Dark ? ThemeDesignFiles.GetDarkPresetPath(name) : ThemeDesignFiles.GetLightPresetPath(name)))
            .ToList();
    }

    /// <returns>Empty without light colors: the storefront then keeps its preset.</returns>
    public static IList<PaletteContrastFailure> Check(IThemePaletteService paletteService, IDictionary<string, string> light, IDictionary<string, string> dark,
        ThemePaletteTokens tokens)
    {
        if (light == null)
        {
            return [];
        }

        var palette = AbstractTypeFactory<ThemePalette>.TryCreateInstance();
        palette.Light = light;
        palette.Dark = dark;

        var request = AbstractTypeFactory<ThemePaletteCheckRequest>.TryCreateInstance();
        request.Palette = palette;
        request.Tokens = tokens;

        return paletteService.CheckPalette(request).Failures;
    }

    public static string GetError(PaletteContrastFailure failure, string file) =>
        string.Create(CultureInfo.InvariantCulture,
            $"{file}: '{failure.Pair}' has a contrast of {failure.Ratio:0.##}:1 ({failure.Text} {failure.TextColor} on {failure.Background} {failure.BackgroundColor}), less than the {failure.MinimumRatio:0.##}:1 WCAG 2.2 AA asks for");

    private static List<string> GetStrings(JToken token) =>
        (token as JArray)?.OfType<JValue>().Where(x => x.Type == JTokenType.String).Select(x => (string)x).ToList() ?? [];
}
