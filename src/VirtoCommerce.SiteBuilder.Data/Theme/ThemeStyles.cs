using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;

namespace VirtoCommerce.SiteBuilder.Data.Theme;

/// <summary>
/// The theme's fonts, style tokens and shadow. The storefront announces the tokens it takes with their types, sets each as a CSS custom
/// property, and builds the address of a Google font itself, so a theme names no stylesheet.
/// </summary>
public static class ThemeStyles
{
    public const string CatalogTokensKey = "styleTokens";
    public const string Fonts = "fonts";
    public const string Tokens = "tokens";
    public const string Shadow = "shadow";

    private const string TokenType = "type";
    private const string GoogleSource = "google";
    private const string FileSource = "file";
    private const int MaxFonts = 4;
    private const int MaxFontFiles = 8;
    private const string FontType = "font";
    private const string ColorType = "color";
    private const string Family = "family";
    private const string Source = "source";
    private const string Weights = "weights";
    private const string Files = "files";
    private const string Url = "url";
    private const string Weight = "weight";
    private const string Style = "style";
    private const string Italic = "italic";
    private const int MaxWeight = 900;
    private const int WeightStep = 100;
    private const double MaxLengthPx = 64;
    private const double MaxLengthRem = 4;
    private const double MaxLetterSpacingEm = 0.2;
    private const double MinWidthPx = 640;
    private const double MaxWidthPx = 2560;
    private const double MinSizePx = 8;
    private const double MaxSizePx = 160;
    private const double PxInRem = 16;

    private static readonly string[] Shadows = ["none", "strong"];
    private static readonly string[] TextTransforms = ["none", "uppercase", "lowercase", "capitalize"];
    private static readonly string[] FontStyles = ["normal", "italic"];
    private static readonly string[] FontExtensions = [".woff2", ".woff", ".ttf", ".otf"];

    // ASCII only: \d and \s would take other digits and spaces, which CSS does not
    private static readonly Regex FamilyPattern = new("\\A[A-Za-z0-9](?:[A-Za-z0-9 ]{0,62}[A-Za-z0-9])?\\z", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
    private static readonly Regex NumberPattern = new("\\A(-?[0-9]{1,4}(?:\\.[0-9]{1,4})?)(px|rem|em)?\\z", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
    private static readonly Regex ValuePattern = new("\\A[A-Za-z0-9.%-][A-Za-z0-9 _.%-]{0,63}\\z", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    private static readonly Dictionary<string, (Func<string, bool> Takes, string Expected)> TypeRules = new(StringComparer.Ordinal)
    {
        ["weight"] = (x => int.TryParse(x, NumberStyles.None, CultureInfo.InvariantCulture, out var weight) && IsWeight(weight), "100 to 900, by 100"),
        ["text-transform"] = (x => TextTransforms.Contains(x), string.Join(", ", TextTransforms)),
        ["letter-spacing"] = (x => IsNumber(x, -MaxLetterSpacingEm, ("em", MaxLetterSpacingEm)), "0 or -0.2em to 0.2em"),
        ["length"] = (x => IsNumber(x, 0, ("px", MaxLengthPx), ("rem", MaxLengthRem)), "0, or up to 64px or 4rem"),
        ["font-style"] = (x => FontStyles.Contains(x), string.Join(" or ", FontStyles)),
        ["size"] = (x => IsBetween(x, MinSizePx, MaxSizePx), "8px to 160px, or 0.5rem to 10rem"),
        ["width"] = (x => IsBetween(x, MinWidthPx, MaxWidthPx), "640px to 2560px, or 40rem to 160rem"),
    };

    /// <param name="file">The name the errors start with.</param>
    /// <param name="catalog">Without the storefront's tokens in it, only the shape of a token and its value is checked.</param>
    /// <param name="paletteTokens">The tokens a palette may hold; without them, only the shape of a token's name is checked.</param>
    public static IList<string> Validate(JToken styles, string file, JObject catalog, ISet<string> paletteTokens, Func<string, bool> isAssetUrl)
    {
        if (styles is null or { Type: JTokenType.Null })
        {
            return [];
        }

        if (styles is not JObject root)
        {
            return [$"{file}: not an object"];
        }

        var errors = root.Properties().Where(x => x.Name is not (Fonts or Tokens or Shadow)).Select(x => $"'{x.Name}' is not a part of the styles").ToList();
        if (root[Shadow] is { } shadow && !Shadows.Contains(GetText(shadow)))
        {
            errors.Add($"'{Shadow}' must be {string.Join(" or ", Shadows)}");
        }

        var families = ValidateFonts(root[Fonts], isAssetUrl, errors);
        ValidateTokens(root[Tokens], catalog?[CatalogTokensKey] as JObject, families, paletteTokens, errors);

        return errors.Select(x => $"{file}: {x}").ToList();
    }

    /// <summary>
    /// The styles as the snapshot carries them, of the right shape as the palette's colors are: the fonts of a valid family and source, with
    /// their weights and files as they are, the tokens of a valid name and value, and a known shadow; anything else is left out. The type and
    /// range of a value are checked when the styles are published.
    /// </summary>
    [SuppressMessage("Major Code Smell", "S1168:Empty arrays and collections should be returned instead of null",
        Justification = "null means the theme sets no styles, so the snapshot has none and the storefront keeps its design.")]
    public static JObject Read(JToken styles)
    {
        if (styles is not JObject root)
        {
            return null;
        }

        var result = new JObject();
        var fonts = (root[Fonts] as JArray)?.OfType<JObject>().Where(IsFontShape).ToList();
        if (fonts?.Count > 0)
        {
            result[Fonts] = new JArray(fonts.Select(x => x.DeepClone()));
        }

        var tokens = (root[Tokens] as JObject)?.Properties().Where(x => GetShapeError(x.Name, x.Value) == null).ToList();
        if (tokens?.Count > 0)
        {
            result[Tokens] = new JObject(tokens.Select(x => x.DeepClone()));
        }

        if (GetText(root[Shadow]) is { } shadow && Shadows.Contains(shadow))
        {
            result[Shadow] = shadow;
        }

        return result.Count > 0 ? result : null;
    }

    private static bool IsFontShape(JObject font) =>
        GetText(font[Family]) is { } family && FamilyPattern.IsMatch(family) && GetText(font[Source]) is GoogleSource or FileSource;

    private static HashSet<string> ValidateFonts(JToken fonts, Func<string, bool> isAssetUrl, List<string> errors)
    {
        var families = new HashSet<string>(StringComparer.Ordinal);
        if (fonts == null)
        {
            return families;
        }

        if (fonts is not JArray list)
        {
            errors.Add($"'{Fonts}' is not a list");
            return families;
        }

        if (list.Count > MaxFonts)
        {
            errors.Add($"at most {MaxFonts} fonts");
        }

        foreach (var font in list)
        {
            var family = font is JObject ? GetText(font[Family]) : null;
            if (family == null || !FamilyPattern.IsMatch(family))
            {
                errors.Add("a font's family must be up to 64 letters, digits and spaces, starting and ending with a letter or digit");
                continue;
            }

            if (!families.Add(family))
            {
                errors.Add($"the font '{family}' is listed twice");
            }

            ValidateFont((JObject)font, family, isAssetUrl, errors);
        }

        return families;
    }

    private static void ValidateFont(JObject font, string family, Func<string, bool> isAssetUrl, List<string> errors)
    {
        switch (GetText(font[Source]))
        {
            case GoogleSource:
                CheckKeys(font, family, [Source, Family, Weights, Italic], errors);
                if (font[Weights] != null && !(font[Weights] is JArray { Count: > 0 } weights && weights.All(IsWeight) &&
                    weights.Distinct(JToken.EqualityComparer).Count() == weights.Count))
                {
                    errors.Add($"the weights of '{family}' must be a list of 100 to 900, by 100, each once");
                }

                if (font[Italic] is { Type: not JTokenType.Boolean })
                {
                    errors.Add($"'{Italic}' of '{family}' must be true or false");
                }

                break;
            case FileSource:
                CheckKeys(font, family, [Source, Family, Files], errors);
                ValidateFiles(font[Files], family, isAssetUrl, errors);
                break;
            default:
                errors.Add($"'{Source}' of '{family}' must be {GoogleSource} or {FileSource}");
                break;
        }
    }

    private static void ValidateFiles(JToken files, string family, Func<string, bool> isAssetUrl, List<string> errors)
    {
        if (files is not JArray { Count: > 0 and <= MaxFontFiles } list)
        {
            errors.Add($"'{family}' needs 1 to {MaxFontFiles} files");
            return;
        }

        foreach (var item in list)
        {
            if (item is JObject file)
            {
                ValidateFile(file, family, isAssetUrl, errors);
            }
            else
            {
                errors.Add($"a file of '{family}' is not an object");
            }
        }
    }

    private static void ValidateFile(JObject file, string family, Func<string, bool> isAssetUrl, List<string> errors)
    {
        CheckKeys(file, family, [Url, Weight, Style], errors);
        var url = GetText(file[Url]);
        if (url == null || !IsFontFile(url) || !isAssetUrl(url))
        {
            errors.Add($"'{url}' is not a font file of the asset library ({string.Join(", ", FontExtensions)})");
        }

        if (file[Weight] is { } weight && !IsWeight(weight))
        {
            errors.Add($"the weight of a file of '{family}' must be 100 to 900, by 100");
        }

        if (file[Style] is { } style && !FontStyles.Contains(GetText(style)))
        {
            errors.Add($"the style of a file of '{family}' must be {string.Join(" or ", FontStyles)}");
        }
    }

    private static void CheckKeys(JObject item, string family, string[] known, List<string> errors) =>
        errors.AddRange(item.Properties().Where(x => !known.Contains(x.Name)).Select(x => $"'{x.Name}' does not apply to the font '{family}'"));

    private static void ValidateTokens(JToken tokens, JObject announced, HashSet<string> families, ISet<string> paletteTokens, List<string> errors)
    {
        if (tokens == null)
        {
            return;
        }

        if (tokens is not JObject values)
        {
            errors.Add($"'{Tokens}' is not an object");
            return;
        }

        foreach (var (token, content) in values)
        {
            if (GetTokenError(announced, token, content, families, paletteTokens) is { } error)
            {
                errors.Add(error);
            }
        }
    }

    private static string GetTokenError(JObject announced, string token, JToken content, HashSet<string> families, ISet<string> paletteTokens)
    {
        if (announced == null)
        {
            return GetShapeError(token, content);
        }

        return announced[token] == null
            ? GetUnknownTokenError(token)
            : GetValueError(token, GetTokenType(announced, token), content, families, paletteTokens);
    }

    private static string GetValueError(string token, string type, JToken content, HashSet<string> families, ISet<string> paletteTokens)
    {
        var value = GetText(content);
        return type switch
        {
            FontType => value != null && families.Contains(value) ? null : $"'{token}' names the font '{content}', which '{Fonts}' does not have",
            ColorType => paletteTokens?.Contains(value) != false && ThemePaletteValues.IsTokenName(value)
                ? null
                : $"'{token}' must be a palette token such as color_body_bg, not '{content}'",
            _ => GetExpected(type, value) is { } expected ? $"'{token}' must be {expected}, not '{content}'" : null,
        };
    }

    private static string GetShapeError(string token, JToken content)
    {
        if (!ThemePaletteValues.IsTokenName(token))
        {
            return GetUnknownTokenError(token);
        }

        return GetText(content) is { } value && ValuePattern.IsMatch(value)
            ? null
            : $"'{token}' has a value that is not letters, digits, spaces, dots, percents, hyphens and underscores: '{content}'";
    }

    private static string GetUnknownTokenError(string token) => $"'{token}' is not a style token the storefront has";

    // What the type takes when the value is not one, else null.
    private static string GetExpected(string type, string value)
    {
        if (type == null || !TypeRules.TryGetValue(type, out var rule))
        {
            return $"of a type this server knows, and '{type}' is not one";
        }

        return rule.Takes(value) ? null : rule.Expected;
    }

    private static string GetTokenType(JObject announced, string token) => GetText((announced[token] as JObject)?[TokenType]);

    private static bool IsBetween(string value, double minimumPx, double maximumPx) =>
        IsNumber(value, minimumPx, ("px", maximumPx)) || IsNumber(value, minimumPx / PxInRem, ("rem", maximumPx / PxInRem));

    private static bool IsNumber(string value, double minimum, params (string Unit, double Maximum)[] units)
    {
        if (value == null || NumberPattern.Match(value) is not { Success: true } match)
        {
            return false;
        }

        var number = double.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
        var unit = match.Groups[2].Value;

        return unit.Length == 0 ? match.Groups[1].Value == "0" && minimum <= 0 : units.Any(x => x.Unit == unit && number >= minimum && number <= x.Maximum);
    }

    private static bool IsWeight(JToken token) => token is JValue { Value: long weight } && IsWeight(weight);

    private static bool IsWeight(long weight) => weight is >= WeightStep and <= MaxWeight && weight % WeightStep == 0;

    private static bool IsFontFile(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && FontExtensions.Any(x => uri.AbsolutePath.EndsWith(x, StringComparison.OrdinalIgnoreCase));

    private static string GetText(JToken token) => token is JValue { Type: JTokenType.String } value ? (string)value : null;
}
