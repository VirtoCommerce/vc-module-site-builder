using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace VirtoCommerce.SiteBuilder.Data.Theme;

/// <summary>What the sources of an own design must be: its files, their sizes and what each JSON one holds. Its CSS is <see cref="ThemeCssValidator"/>'s.</summary>
internal static class ThemeDesignValidator
{
    private const string GoogleFontsHost = "fonts.googleapis.com";

    /// <summary>The checks the sources of a design pass before they are saved, and again before they are published.</summary>
    /// <param name="isAssetUrl">Whether a font file of the styles is in the asset library; without it, no font file is taken.</param>
    public static IList<string> Validate(string name, IDictionary<string, string> files, Func<string, bool> isAssetUrl = null)
    {
        var errors = new List<string>();
        if (!ThemeDesignFiles.IsName(name))
        {
            errors.Add($"\"{name}\" is not a theme name: it is \"sb-\" and lowercase letters, digits and single hyphens, " +
                       $"at most {ThemeDesignFiles.NameMaxLength} characters, without \"{ThemeDesignFiles.DraftMarker}\".");
            return errors;
        }

        if (files == null || files.Count == 0)
        {
            errors.Add("The theme has no files.");
            return errors;
        }

        var total = 0L;
        foreach (var (path, content) in files.OrderBy(x => x.Key, StringComparer.Ordinal))
        {
            total += ValidateFile(name, path, content, errors);
        }

        if (total > ThemeDesignFiles.MaxFolderSize)
        {
            errors.Add($"The theme's files are {total} bytes, more than {ThemeDesignFiles.MaxFolderSize}.");
        }

        string[] required = [ThemeDesignFiles.GetLightPresetPath(name), ThemeDesignFiles.GetDarkPresetPath(name), ThemeDesignFiles.GetIndexPath(name)];
        foreach (var path in required.Where(x => !files.ContainsKey(x)))
        {
            errors.Add($"{path}: missing.");
        }

        ValidatePreset(files, ThemeDesignFiles.GetLightPresetPath(name), errors);
        ValidatePreset(files, ThemeDesignFiles.GetDarkPresetPath(name), errors);
        ValidateDesignFile(files, ThemeDesignFiles.GetDesignFilePath(name), errors);
        errors.AddRange(ValidateStyles(name, files, null, null, isAssetUrl));

        return errors;
    }

    /// <summary>
    /// The checks of the design's <see cref="ThemeDesignFiles.StylesFile"/>, as the theme's styles pass them: its shape only without the storefront's catalog, and
    /// the tokens it announces and their values with it.
    /// </summary>
    public static IList<string> ValidateStyles(string name, IDictionary<string, string> files, JObject catalog, ISet<string> paletteTokens,
        Func<string, bool> isAssetUrl)
    {
        var path = ThemeDesignFiles.GetStylesPath(name);
        if (files == null || !files.TryGetValue(path, out var content) || content == null)
        {
            return [];
        }

        if (GetJsonError(content) is { } jsonError)
        {
            return [$"{path}: {jsonError}"];
        }

        return ThemeJson.TryParse(content) is JObject styles
            ? ThemeStyles.Validate(styles, path, catalog, paletteTokens, isAssetUrl ?? (_ => false))
            : [$"{path}: not a JSON object: {{ \"fonts\": [...], \"tokens\": {{...}}, \"shadow\": ... }}, as the theme's styles."];
    }

    /// <returns>The size of the file; 0 for one whose content is not checked.</returns>
    private static long ValidateFile(string name, string path, string content, List<string> errors)
    {
        if (!ThemeDesignFiles.IsSourcePath(name, path))
        {
            errors.Add($"{path}: not a file of theme {name}. A theme holds " +
                       $"{ThemeDesignFiles.PresetsFolder}/{name}.json, .dark.json and .scss, and {ThemeDesignFiles.DesignsFolder}/{name}/ " +
                       $"{ThemeDesignFiles.IndexFile}, {ThemeDesignFiles.DesignFile}, {ThemeDesignFiles.TokensFile}, {ThemeDesignFiles.StylesFile}, " +
                       $"{ThemeDesignFiles.BlocksFolder}/*.scss and {ThemeDesignFiles.DarkFolder}/*.scss.");
            return 0;
        }

        if (content == null)
        {
            errors.Add($"{path}: no content.");
            return 0;
        }

        var size = ThemeDesignFiles.GetSize(content);
        if (size < 0)
        {
            errors.Add($"{path}: not UTF-8 text.");
            return 0;
        }

        if (content.StartsWith(ThemeDesignFiles.ByteOrderMark, StringComparison.Ordinal) || content.Contains('\0'))
        {
            errors.Add($"{path}: a file must not start with a byte order mark or hold a NUL character.");
        }

        if (ThemeTemplateDeletion.IsTombstone(content))
        {
            errors.Add($"{path}: not a file's content.");
        }

        if (size > ThemeDesignFiles.MaxFileSize)
        {
            errors.Add($"{path}: {size} bytes, more than {ThemeDesignFiles.MaxFileSize}.");
        }

        return size;
    }

    private static void ValidatePreset(IDictionary<string, string> files, string path, List<string> errors)
    {
        if (!files.TryGetValue(path, out var content) || content == null)
        {
            return;
        }

        if (GetJsonError(content) is { } jsonError)
        {
            errors.Add($"{path}: {jsonError}");
            return;
        }

        if (ThemeJson.TryParse(content) is not JObject preset)
        {
            errors.Add($"{path}: not a JSON object.");
            return;
        }

        foreach (var property in preset.Properties())
        {
            if (!ThemePaletteValues.IsTokenName(property.Name) || property.Value is not JValue { Type: JTokenType.String } value ||
                !ThemePaletteValues.IsColor((string)value))
            {
                errors.Add($"{path}: \"{property.Name}\" is not a color token: a name of lowercase letters, digits and '_' with a CSS color.");
            }
        }
    }

    private static void ValidateDesignFile(IDictionary<string, string> files, string path, List<string> errors)
    {
        if (!files.TryGetValue(path, out var content) || content == null)
        {
            return;
        }

        if (GetJsonError(content) is { } jsonError)
        {
            errors.Add($"{path}: {jsonError}");
            return;
        }

        if (ThemeJson.TryParse(content) is not JObject design)
        {
            errors.Add($"{path}: not a JSON object.");
            return;
        }

        ValidateFonts(design[ThemeDesignFiles.FontsKey], path, errors);
    }

    private static void ValidateFonts(JToken fonts, string path, List<string> errors)
    {
        if (fonts == null || fonts.Type == JTokenType.Null)
        {
            return;
        }

        if (fonts is not JArray list)
        {
            errors.Add($"{path}: \"{ThemeDesignFiles.FontsKey}\" is not a list of URLs.");
            return;
        }

        foreach (var font in list)
        {
            if (font is not JValue { Type: JTokenType.String } value || !IsFontUrl((string)value))
            {
                errors.Add($"{path}: the font {font.ToString(Formatting.None)} is not a https://{GoogleFontsHost}/ URL; " +
                           "a font of the asset library goes in an @font-face of the design.");
            }
        }
    }

    /// <summary>
    /// A Google Fonts style sheet. The storefront loads it as a style sheet, which no check of the design's CSS sees, so no other host is taken:
    /// a font of the asset library is a file the design's CSS names in its @font-face, as the theme's styles name one.
    /// </summary>
    private static bool IsFontUrl(string url)
    {
        if (string.IsNullOrEmpty(url) || url.Any(char.IsControl) || url.Contains('\\'))
        {
            return false;
        }

        return Uri.TryCreate(url, UriKind.Absolute, out var uri) && IsGoogleFontsUri(uri) &&
               url.StartsWith($"https://{GoogleFontsHost}/", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsGoogleFontsUri(Uri uri) =>
        uri.Scheme == Uri.UriSchemeHttps && string.Equals(uri.Host, GoogleFontsHost, StringComparison.OrdinalIgnoreCase) && uri.IsDefaultPort &&
        string.IsNullOrEmpty(uri.UserInfo);

    // the storefront reads these files with JSON.parse, which takes less than the parser of the theme's other files
    private static string GetJsonError(string content)
    {
        try
        {
            System.Text.Json.JsonDocument.Parse(content).Dispose();
            return null;
        }
        catch (System.Text.Json.JsonException ex)
        {
            return $"not standard JSON at line {(ex.LineNumber ?? 0) + 1}: write it without comments and trailing commas, with names and texts in double quotes.";
        }
        catch (ArgumentException)
        {
            return "not UTF-8 text.";
        }
    }
}
