using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace VirtoCommerce.SiteBuilder.Data.Theme;

/// <summary>
/// The theme's designs, each kept as the storefront keeps its own designs: a folder of sources the storefront's preview compiles into one CSS
/// file; a source's path is its path in the folder, as "designs/sb-acme/index.scss". The builder keeps each design under
/// <see cref="ThemeStorage.DesignFolder"/> in a folder of its name, in JSON files only, the one type a platform's file extension whitelist is set
/// up for: what the owner calls it in <see cref="MetaFileName"/>, the whole folder in <see cref="SourcesFileName"/> and the CSS built from it in
/// <see cref="BuildFileName"/>. Each CSS a publication put live is in <see cref="PublishedFolder"/>, and the design the store shows in
/// <see cref="ChoiceFile"/>.
/// </summary>
public static class ThemeDesignFiles
{
    /// <summary>
    /// A design's own file: <c>{ "title", "base", "created", "deleted" }</c>, each only when the design has it; "deleted" marks a design deleted
    /// since the last publication, which removes its folder.
    /// </summary>
    public const string MetaFileName = "meta.json";

    /// <summary>A design's sources: <c>{ "files": { "&lt;path&gt;": "&lt;content&gt;" } }</c>.</summary>
    public const string SourcesFileName = "sources.json";

    /// <summary>The CSS built from a design's sources: <c>{ "css", "sourcesHash", "cssHash", "builtWith" }</c>.</summary>
    public const string BuildFileName = "build.json";

    /// <summary>Each CSS a publication put live, as <c>{ "css" }</c>, in a file named by its hash.</summary>
    public const string PublishedFolder = ThemeStorage.DesignFolder + "/published";

    /// <summary>
    /// The design the store shows: <c>{ "name": "soft" }</c>, a built-in design of the storefront's catalog, or the name of an own design. None
    /// shows the own design when the theme has exactly one, else the storefront's default.
    /// </summary>
    public const string ChoiceFile = ThemeStorage.DesignFolder + "/choice.json";

    // a theme of before its several designs kept its one design in these: the first write moves them to the design's folder
    public const string LegacySourcesFile = ThemeStorage.DesignFolder + "/sources.json";
    public const string LegacyBuildFile = ThemeStorage.DesignFolder + "/build.json";
    public const string LegacyDeletedFile = ThemeStorage.DesignFolder + "/deleted.json";

    public const string PresetsFolder = "assets/presets";
    public const string DesignsFolder = "designs";
    public const string BlocksFolder = "blocks";
    public const string DarkFolder = "dark";
    public const string IndexFile = "index.scss";
    public const string DesignFile = "design.json";
    public const string TokensFile = "_tokens.scss";

    /// <summary>The design's fonts and basic styles, in the format of the theme's config/styles.json, which the designer's Theme tab edits.</summary>
    public const string StylesFile = "styles.json";
    public const string FontsKey = "fonts";

    // the storefront's catalog: "theme" tells what its designs are built with, and holds the design a theme starts from
    public const string CatalogThemeKey = "theme";
    public const string CatalogFrontendVersionKey = "frontendVersion";
    public const string CatalogExampleKey = "example";

    // the built-in designs a store may pick, in their order, and the folder an own design based on each starts from
    public const string CatalogDesignsKey = "designs";
    public const string CatalogExamplesKey = "examples";

    private const string NamePrefix = "sb-";

    // each part of the catalog's "theme" is optional: what one that is there must be
    private static readonly (string Key, Func<JToken, bool> IsValid, string Expected)[] _catalogThemeRules =
    [
        (CatalogFrontendVersionKey, IsCatalogVersion, $"a version of at most {MaxBuiltWithLength} characters"),
        (CatalogExampleKey, x => IsNull(x) || IsFolder(x), "the content of each file by its path"),
        (CatalogDesignsKey, x => IsNull(x) || IsListOfDesigns(x), "a list of the names of the storefront's designs, as \"classic\""),
        (CatalogExamplesKey, x => IsNull(x) || IsFolderOfEachDesign(x), "a folder, the content of each file by its path, by the name of each design"),
    ];

    /// <summary>The name of the example folder, which a new design renames to its own.</summary>
    public const string ExampleName = "sb-example";

    // a catalog of before "examples" has one example: the copy of this built-in design
    public const string LegacyExampleBase = "soft";

    public const int TitleMaxLength = 60;

    /// <summary>What a refusal of a design that needs building says to do: only the designer's preview builds the CSS.</summary>
    public const string OpenDesignerHint = "open the theme in the designer";

    public const int NameMaxLength = 40;
    public const int MaxFileSize = 256 * 1024;
    public const int MaxFolderSize = 2 * 1024 * 1024;
    public const int MaxCssSize = 1024 * 1024;
    public const int MaxBuiltWithLength = 100;

    private const string GoogleFontsHost = "fonts.googleapis.com";
    private const string ByteOrderMark = "\uFEFF";

    // the module's endpoint that serves the published CSS, as a path: the storefront resolves it against its own origin
    private const string PublishedCssPath = "/api/site-builder/theme/css";

    // the content module marks a draft by this in its file name, so a name holding it would be read as the draft of another
    private const string DraftMarker = "-draft";

    private static readonly TimeSpan RegexTimeout = TimeSpan.FromSeconds(1);

    // .NET's $ also matches before a final line feed
    private static readonly Regex NamePattern = new("\\Asb-[a-z0-9]+(?:-[a-z0-9]+)*\\z", RegexOptions.None, RegexTimeout);
    private static readonly Regex PartialPattern = new("\\A_?[a-z0-9]+(?:[-_][a-z0-9]+)*\\.scss\\z", RegexOptions.None, RegexTimeout);
    private static readonly Regex HashPattern = new("\\A[0-9a-f]{64}\\z", RegexOptions.None, RegexTimeout);
    private static readonly Regex BuiltInNamePattern = new("\\A[a-z0-9]+(?:-[a-z0-9]+)*\\z", RegexOptions.None, RegexTimeout);
    private static readonly Regex NotSlugPattern = new("[^a-z0-9]+", RegexOptions.None, RegexTimeout);

    // a store id in a public address: what the platform's store ids are made of, and never a path; none of its characters needs escaping
    private static readonly Regex StoreIdPattern = new("\\A[A-Za-z0-9][A-Za-z0-9_.-]{0,127}\\z", RegexOptions.None, RegexTimeout);

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>The name of a theme's design: "sb-" keeps it apart from the designs the storefront ships.</summary>
    public static bool IsName(string name) =>
        name != null && name.Length <= NameMaxLength && NamePattern.IsMatch(name) && !name.Contains(DraftMarker, StringComparison.Ordinal);

    /// <summary>The name of a design the storefront ships, as "classic": what an own design's name is not.</summary>
    public static bool IsBuiltInName(string name) =>
        name != null && name.Length <= NameMaxLength && BuiltInNamePattern.IsMatch(name) && !name.StartsWith(NamePrefix, StringComparison.Ordinal);

    /// <summary>
    /// The name of a new own design from its title: "sb-" and the title's letters and digits; a title of none of them, as one in another script,
    /// gives "sb-design".
    /// </summary>
    public static string GetNameFromTitle(string title)
    {
        var slug = NotSlugPattern.Replace((title ?? string.Empty).ToLowerInvariant(), "-").Trim('-');
        var maxLength = NameMaxLength - NamePrefix.Length;
        slug = slug.Length > maxLength ? slug[..maxLength].TrimEnd('-') : slug;

        // a name holding the draft marker would be read as a draft: the marker loses a letter
        return slug.Length == 0 ? "sb-design" : $"{NamePrefix}{slug}".Replace(DraftMarker, "-drft", StringComparison.Ordinal);
    }

    /// <summary>What is wrong with a design's title; <c>null</c> when nothing is.</summary>
    public static string GetTitleError(string title) =>
        string.IsNullOrWhiteSpace(title) || title.Trim().Length > TitleMaxLength || title.Any(char.IsControl)
            ? $"title: the design's name, at most {TitleMaxLength} characters"
            : null;

    /// <summary>The example folder renamed: <see cref="ExampleName"/> becomes the design's name in each path and file.</summary>
    public static Dictionary<string, string> RenameExample(IDictionary<string, string> example, string name) => RenameDesign(example, ExampleName, name);

    /// <summary>
    /// A design's folder under another name: <paramref name="from"/> becomes <paramref name="to"/> in each path and file where it is the whole
    /// name, so "sb-a" leaves "sb-ab" and "sb-a-dark" as they are.
    /// </summary>
    public static Dictionary<string, string> RenameDesign(IDictionary<string, string> files, string from, string to)
    {
        ArgumentNullException.ThrowIfNull(files);

        var pattern = new Regex($"(?<![A-Za-z0-9_-]){Regex.Escape(from)}(?![A-Za-z0-9_-])", RegexOptions.None, RegexTimeout);

        return files.ToDictionary(x => pattern.Replace(x.Key, to), x => pattern.Replace(x.Value, to), StringComparer.Ordinal);
    }

    /// <summary>A name for a new design from its title that none of <paramref name="taken"/> is: "-2", "-3" and on after a name in use.</summary>
    public static string GetFreeName(string title, ICollection<string> taken)
    {
        ArgumentNullException.ThrowIfNull(taken);

        var stem = GetNameFromTitle(title);
        var name = stem;
        for (var number = 2; taken.Contains(name); number++)
        {
            var suffix = $"-{number}";
            name = (stem.Length + suffix.Length > NameMaxLength ? stem[..(NameMaxLength - suffix.Length)].TrimEnd('-') : stem) + suffix;
        }

        return name;
    }

    /// <summary>A SHA-256 in lowercase hex, as a sources hash and the name of a published CSS file are.</summary>
    public static bool IsHash(string hash) => hash != null && HashPattern.IsMatch(hash);

    /// <summary>A file the design of <paramref name="name"/> may hold, by its path in the folder.</summary>
    public static bool IsSourcePath(string name, string path)
    {
        if (!IsName(name) || string.IsNullOrEmpty(path))
        {
            return false;
        }

        if (IsPresetPath(name, path))
        {
            return true;
        }

        var design = $"{DesignsFolder}/{name}/";
        if (!path.StartsWith(design, StringComparison.Ordinal))
        {
            return false;
        }

        var file = path[design.Length..];
        return file is IndexFile or DesignFile or TokensFile or StylesFile || IsPartialPath(file);
    }

    private static bool IsPresetPath(string name, string path)
    {
        var presets = $"{PresetsFolder}/{name}";
        return path == $"{presets}.json" || path == $"{presets}.dark.json" || path == $"{presets}.scss";
    }

    // a partial of the design's folder: blocks/*.scss or dark/*.scss
    private static bool IsPartialPath(string file)
    {
        var slash = file.IndexOf('/');
        return slash > 0 && file[..slash] is BlocksFolder or DarkFolder && PartialPattern.IsMatch(file[(slash + 1)..]) &&
               !file.Contains(DraftMarker, StringComparison.Ordinal);
    }

    public static string GetLightPresetPath(string name) => $"{PresetsFolder}/{name}.json";

    public static string GetDarkPresetPath(string name) => $"{PresetsFolder}/{name}.dark.json";

    public static string GetIndexPath(string name) => $"{DesignsFolder}/{name}/{IndexFile}";

    public static string GetDesignFilePath(string name) => $"{DesignsFolder}/{name}/{DesignFile}";

    public static string GetStylesPath(string name) => $"{DesignsFolder}/{name}/{StylesFile}";

    public static string GetPublishedCssFile(string cssHash) => $"{PublishedFolder}/{cssHash}.json";

    /// <summary>The folder a design is kept in, by its path in the theme folder.</summary>
    public static string GetFolder(string name) => $"{ThemeStorage.DesignFolder}/{name}";

    public static string GetMetaFile(string name) => $"{GetFolder(name)}/{MetaFileName}";

    public static string GetSourcesFile(string name) => $"{GetFolder(name)}/{SourcesFileName}";

    public static string GetBuildFile(string name) => $"{GetFolder(name)}/{BuildFileName}";

    /// <summary>The files a design is kept in, by their path in the theme folder.</summary>
    public static IList<string> GetFolderFiles(string name) => [GetMetaFile(name), GetSourcesFile(name), GetBuildFile(name)];

    /// <summary>The design whose folder holds <paramref name="file"/>, by its path in the theme folder; null for any other file.</summary>
    public static string GetNameOfFile(string file)
    {
        return file?.Split('/') is [ThemeStorage.DesignFolder, var name, _] && IsName(name) ? name : null;
    }

    /// <summary>A file of <see cref="ThemeStorage.DesignFolder"/>, by its path in the theme folder: the publication puts its draft live.</summary>
    public static bool IsDesignFile(string file) =>
        file != null && file.StartsWith(ThemeStorage.DesignFolder + "/", StringComparison.Ordinal);

    /// <summary>
    /// The sources hash the storefront's preview sends with the CSS it built: SHA-256, in lowercase hex, of the UTF-8 bytes of each file's
    /// path, a NUL, its content and a NUL, over the files in the ordinal order of their paths.
    /// </summary>
    public static string ComputeSourcesHash(IDictionary<string, string> files)
    {
        var text = new StringBuilder();
        foreach (var (path, content) in files.OrderBy(x => x.Key, StringComparer.Ordinal))
        {
            text.Append(path).Append('\0').Append(content).Append('\0');
        }

        return ComputeHash(text.ToString());
    }

    /// <summary>
    /// Whether a save of the folder may replace the sources held: they are those it was made from, or the folder already, as when an answer was
    /// lost and the save is sent again.
    /// </summary>
    /// <param name="baseHash">The hash of the sources the folder was made from; empty for none.</param>
    /// <param name="currentHash">The hash of the sources held; <c>null</c> for none.</param>
    public static bool CanReplaceSources(string baseHash, string currentHash, IDictionary<string, string> files)
    {
        var current = currentHash ?? string.Empty;

        return string.Equals(baseHash, current, StringComparison.Ordinal) ||
               string.Equals(files.Count > 0 ? ComputeSourcesHash(files) : string.Empty, current, StringComparison.Ordinal);
    }

    /// <summary>The text without a leading byte order mark, which Sass may write and the storage reads back as the file's encoding, not as text.</summary>
    public static string WithoutByteOrderMark(string content) =>
        content != null && content.StartsWith(ByteOrderMark, StringComparison.Ordinal) ? content[1..] : content;

    public static string ComputeHash(string content) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(content ?? string.Empty)));

    /// <summary>
    /// The address the storefront loads the published CSS from: the module's own endpoint, as a path the storefront resolves against its own
    /// origin, as it reaches the platform's other endpoints. Never on the asset library's host, which may be a CDN's or a blob store's.
    /// </summary>
    /// <returns><c>null</c> for a store id the endpoint does not serve.</returns>
    public static string GetCssUrl(string storeId, string cssHash) => IsCssStoreId(storeId) ? $"{PublishedCssPath}/{storeId}/{cssHash}.css" : null;

    /// <summary>A store id the address of the published CSS holds as it is, and the endpoint serves.</summary>
    public static bool IsCssStoreId(string storeId) =>
        storeId != null && StoreIdPattern.IsMatch(storeId) && !storeId.Contains("..", StringComparison.Ordinal);

    /// <summary>The name of the design the files are, taken from its entry, "designs/&lt;name&gt;/index.scss"; <c>null</c> when there is not exactly one.</summary>
    public static string GetName(IEnumerable<string> paths)
    {
        var names = paths
            .Select(x => x.Split('/'))
            .Where(x => x.Length == 3 && x[0] == DesignsFolder && x[2] == IndexFile)
            .Select(x => x[1])
            .Distinct(StringComparer.Ordinal)
            .ToList();

        return names.Count == 1 ? names[0] : null;
    }

    /// <summary>The checks the sources of a design pass before they are saved, and again before they are published.</summary>
    /// <param name="isAssetUrl">Whether a font file of the styles is in the asset library; without it, no font file is taken.</param>
    public static IList<string> Validate(string name, IDictionary<string, string> files, Func<string, bool> isAssetUrl = null)
    {
        var errors = new List<string>();
        if (!IsName(name))
        {
            errors.Add($"\"{name}\" is not a theme name: it is \"sb-\" and lowercase letters, digits and single hyphens, at most {NameMaxLength} characters, without \"{DraftMarker}\".");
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

        if (total > MaxFolderSize)
        {
            errors.Add($"The theme's files are {total} bytes, more than {MaxFolderSize}.");
        }

        string[] required = [GetLightPresetPath(name), GetDarkPresetPath(name), GetIndexPath(name)];
        foreach (var path in required.Where(x => !files.ContainsKey(x)))
        {
            errors.Add($"{path}: missing.");
        }

        ValidatePreset(files, GetLightPresetPath(name), errors);
        ValidatePreset(files, GetDarkPresetPath(name), errors);
        ValidateDesignFile(files, GetDesignFilePath(name), errors);
        errors.AddRange(ValidateStyles(name, files, null, null, isAssetUrl));

        return errors;
    }

    /// <summary>
    /// The checks of the design's <see cref="StylesFile"/>, as the theme's styles pass them: its shape only without the storefront's catalog, and
    /// the tokens it announces and their values with it.
    /// </summary>
    public static IList<string> ValidateStyles(string name, IDictionary<string, string> files, JObject catalog, ISet<string> paletteTokens,
        Func<string, bool> isAssetUrl)
    {
        var path = GetStylesPath(name);
        if (files == null || !files.TryGetValue(path, out var content) || content == null)
        {
            return [];
        }

        if (GetJsonError(content) is { } jsonError)
        {
            return [$"{path}: {jsonError}"];
        }

        return TryParse(content) is JObject styles
            ? ThemeStyles.Validate(styles, path, catalog, paletteTokens, isAssetUrl ?? (_ => false))
            : [$"{path}: not a JSON object: {{ \"fonts\": [...], \"tokens\": {{...}}, \"shadow\": ... }}, as the theme's styles."];
    }

    /// <summary>
    /// A new design's folder that looks as the store does: the theme's colors, the content of its palette files, over the design's presets, and
    /// the theme's styles as the design's own. A file without a value leaves the folder as it is.
    /// </summary>
    public static Dictionary<string, string> WithLook(IDictionary<string, string> files, string name, string palette, string darkPalette, string styles)
    {
        ArgumentNullException.ThrowIfNull(files);

        var result = new Dictionary<string, string>(files, StringComparer.Ordinal);
        SetColors(result, GetLightPresetPath(name), palette);
        SetColors(result, GetDarkPresetPath(name), darkPalette);
        if (ThemeStyles.Read(TryParse(styles)) is { } look)
        {
            result[GetStylesPath(name)] = look.ToString(Formatting.Indented);
        }

        return result;
    }

    /// <summary>The design's styles as the snapshot carries them, as the theme's are; <c>null</c> without the file or a value in it.</summary>
    [SuppressMessage("Major Code Smell", "S1168:Empty arrays and collections should be returned instead of null",
        Justification = "null means the design sets no styles, so the snapshot leaves the field out.")]
    public static JObject ReadStyles(IDictionary<string, string> files, string name) =>
        files != null && files.TryGetValue(GetStylesPath(name), out var content) ? ThemeStyles.Read(TryParse(content)) : null;

    /// <summary>The fonts of design.json, which the storefront loads as style sheets; none without the file.</summary>
    public static IList<string> ReadFonts(IDictionary<string, string> files, string name) =>
        files.TryGetValue(GetDesignFilePath(name), out var content) && TryParse(content) is JObject { } design && design[FontsKey] is JArray fonts
            ? fonts.OfType<JValue>().Where(x => x.Type == JTokenType.String).Select(x => (string)x).ToList()
            : [];

    /// <summary>A preset of the folder as the snapshot gives it: its colors.</summary>
    [SuppressMessage("Major Code Smell", "S1168:Empty arrays and collections should be returned instead of null",
        Justification = "null means the design has no such preset file, so the snapshot leaves the preset out.")]
    public static Dictionary<string, string> ReadPreset(IDictionary<string, string> files, string path) =>
        files.TryGetValue(path, out var content) ? ThemePaletteValues.ReadColors(TryParse(content)) : null;

    /// <summary>The version of the storefront the catalog is of, which builds a design's CSS; <c>null</c> when the catalog does not say it.</summary>
    public static string GetFrontendVersion(JObject catalog) =>
        catalog?[CatalogThemeKey] is JObject theme && theme[CatalogFrontendVersionKey] is JValue { Type: JTokenType.String } version ? (string)version : null;

    /// <summary>The built-in designs the catalog's storefront offers, in their order; empty when it names none.</summary>
    public static IList<string> GetDesigns(JObject catalog)
    {
        if (catalog?[CatalogThemeKey] is not JObject theme || theme[CatalogDesignsKey] is not JArray designs)
        {
            return [];
        }

        return designs.OfType<JValue>().Where(x => x.Type == JTokenType.String).Select(x => (string)x).Where(IsBuiltInName).Distinct(StringComparer.Ordinal).ToList();
    }

    /// <summary>
    /// The folder an own design based on the built-in one starts from, named <see cref="ExampleName"/>; the catalog's "example", of before
    /// "examples", is the copy of <see cref="LegacyExampleBase"/>. <c>null</c> when the catalog has none.
    /// </summary>
    [SuppressMessage("Major Code Smell", "S1168:Empty arrays and collections should be returned instead of null",
        Justification = "null means the catalog has no example; an empty one is there and fails the checks of a design.")]
    public static Dictionary<string, string> GetExample(JObject catalog, string builtInName)
    {
        if (catalog?[CatalogThemeKey] is not JObject theme)
        {
            return null;
        }

        var example = (theme[CatalogExamplesKey] as JObject)?[builtInName]
            ?? (string.Equals(builtInName, LegacyExampleBase, StringComparison.Ordinal) ? theme[CatalogExampleKey] : null);

        return example is JObject files && files.Properties().All(x => x.Value.Type == JTokenType.String)
            ? files.Properties().ToDictionary(x => x.Name, x => (string)x.Value, StringComparer.Ordinal)
            : null;
    }

    /// <summary>What is wrong with the catalog's "theme", which is optional; <c>null</c> when nothing is.</summary>
    public static string GetCatalogThemeError(JToken theme)
    {
        if (theme is null || theme.Type == JTokenType.Null)
        {
            return null;
        }

        if (theme is not JObject value)
        {
            return "is not an object";
        }

        return _catalogThemeRules
            .Where(x => value[x.Key] is { } part && !x.IsValid(part))
            .Select(x => $"\"{x.Key}\" is not {x.Expected}")
            .FirstOrDefault();
    }

    private static bool IsCatalogVersion(JToken version) =>
        version.Type == JTokenType.String && !string.IsNullOrWhiteSpace((string)version) && ((string)version).Length <= MaxBuiltWithLength &&
        !((string)version).Any(char.IsControl);

    private static bool IsNull(JToken value) => value.Type == JTokenType.Null;

    private static bool IsFolder(JToken value) =>
        value is JObject files && files.Properties().All(x => x.Value.Type == JTokenType.String);

    private static bool IsListOfDesigns(JToken value) =>
        value is JArray names && names.All(x => x.Type == JTokenType.String && IsBuiltInName((string)x));

    private static bool IsFolderOfEachDesign(JToken value) =>
        value is JObject folders && folders.Properties().All(x => IsFolder(x.Value));

    /// <summary>
    /// A Google Fonts style sheet. The storefront loads it as a style sheet, which no check of the design's CSS sees, so no other host is taken:
    /// a font of the asset library is a file the design's CSS names in its @font-face, as the theme's styles name one.
    /// </summary>
    public static bool IsFontUrl(string url)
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

    /// <returns>The UTF-8 size; -1 when the text cannot be written as UTF-8 (a lone surrogate).</returns>
    public static long GetSize(string content)
    {
        try
        {
            return StrictUtf8.GetByteCount(content ?? string.Empty);
        }
        catch (EncoderFallbackException)
        {
            return -1;
        }
    }

    /// <returns>The size of the file; 0 for one whose content is not checked.</returns>
    private static long ValidateFile(string name, string path, string content, List<string> errors)
    {
        if (!IsSourcePath(name, path))
        {
            errors.Add($"{path}: not a file of theme {name}. A theme holds {PresetsFolder}/{name}.json, .dark.json and .scss, and {DesignsFolder}/{name}/ " +
                $"{IndexFile}, {DesignFile}, {TokensFile}, {StylesFile}, {BlocksFolder}/*.scss and {DarkFolder}/*.scss.");
            return 0;
        }

        if (content == null)
        {
            errors.Add($"{path}: no content.");
            return 0;
        }

        var size = GetSize(content);
        if (size < 0)
        {
            errors.Add($"{path}: not UTF-8 text.");
            return 0;
        }

        if (content.StartsWith(ByteOrderMark, StringComparison.Ordinal) || content.Contains('\0'))
        {
            errors.Add($"{path}: a file must not start with a byte order mark or hold a NUL character.");
        }

        if (ThemeTemplateDeletion.IsTombstone(content))
        {
            errors.Add($"{path}: not a file's content.");
        }

        if (size > MaxFileSize)
        {
            errors.Add($"{path}: {size} bytes, more than {MaxFileSize}.");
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

        if (TryParse(content) is not JObject preset)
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

        if (TryParse(content) is not JObject design)
        {
            errors.Add($"{path}: not a JSON object.");
            return;
        }

        ValidateFonts(design[FontsKey], path, errors);
    }

    private static void ValidateFonts(JToken fonts, string path, List<string> errors)
    {
        if (fonts == null || fonts.Type == JTokenType.Null)
        {
            return;
        }

        if (fonts is not JArray list)
        {
            errors.Add($"{path}: \"{FontsKey}\" is not a list of URLs.");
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

    private static void SetColors(Dictionary<string, string> files, string path, string palette)
    {
        if (ThemePaletteValues.ReadColors(TryParse(palette)) is not { } colors)
        {
            return;
        }

        var preset = files.TryGetValue(path, out var content) && TryParse(content) is JObject value ? value : new JObject();
        foreach (var (token, color) in colors)
        {
            preset[token] = color;
        }

        files[path] = preset.ToString(Formatting.Indented);
    }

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

    [SuppressMessage("Major Code Smell", "S1168:Empty arrays and collections should be returned instead of null",
        Justification = "null means there is no content or it is not JSON; an empty object is a valid, empty file.")]
    private static JToken TryParse(string content)
    {
        try
        {
            return content == null ? null : ThemeJson.Parse(content);
        }
        catch (JsonReaderException)
        {
            return null;
        }
    }
}
