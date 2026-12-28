using System.Diagnostics.CodeAnalysis;
using Newtonsoft.Json.Linq;

namespace VirtoCommerce.SiteBuilder.Data.Theme;

/// <summary>
/// What the storefront's catalog says of its designs in its "theme", which is optional, as each part of it: the version that builds a design's
/// CSS, the built-in designs a store may show, and the folder an own design made from each starts from.
/// </summary>
public static class ThemeDesignCatalog
{
    /// <summary>The catalog's part this class reads.</summary>
    public const string ThemeKey = "theme";
    private const string FrontendVersionKey = "frontendVersion";
    private const string ExampleKey = "example";

    // the built-in designs a store may pick, in their order, and the folder an own design based on each starts from
    private const string DesignsKey = "designs";
    private const string ExamplesKey = "examples";

    // a catalog of before "examples" has one example: the copy of this built-in design
    private const string LegacyExampleBase = "soft";

    // each part of the catalog's "theme" is optional: what one that is there must be
    private static readonly (string Key, Func<JToken, bool> IsValid, string Expected)[] Rules =
    [
        (FrontendVersionKey, x => IsNull(x) || IsVersion(x), $"a version of at most {ThemeDesignFiles.MaxBuiltWithLength} characters"),
        (ExampleKey, x => IsNull(x) || IsFolder(x), "the content of each file by its path"),
        (DesignsKey, x => IsNull(x) || IsListOfDesigns(x), "a list of the names of the storefront's designs, as \"classic\""),
        (ExamplesKey, x => IsNull(x) || IsFolderOfEachDesign(x), "a folder, the content of each file by its path, by the name of each design"),
    ];

    /// <summary>The version of the storefront the catalog is of, which builds a design's CSS; <c>null</c> when the catalog does not say it.</summary>
    public static string GetFrontendVersion(JObject catalog) =>
        catalog?[ThemeKey] is JObject theme ? ThemeJson.GetString(theme, FrontendVersionKey) : null;

    /// <summary>The built-in designs the catalog's storefront offers, in their order; empty when it names none.</summary>
    public static IList<string> GetDesigns(JObject catalog)
    {
        if (catalog?[ThemeKey] is not JObject theme || theme[DesignsKey] is not JArray designs)
        {
            return [];
        }

        return designs
            .OfType<JValue>()
            .Where(x => x.Type == JTokenType.String)
            .Select(x => (string)x)
            .Where(ThemeDesignFiles.IsBuiltInName)
            .Distinct(StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>
    /// The folder an own design based on the built-in one starts from, named <see cref="ThemeDesignFiles.ExampleName"/>; the catalog's "example", of before
    /// "examples", is the copy of "soft". <c>null</c> when the catalog has none.
    /// </summary>
    [SuppressMessage("Major Code Smell", "S1168:Empty arrays and collections should be returned instead of null",
        Justification = "null means the catalog has no example; an empty one is there and fails the checks of a design.")]
    public static Dictionary<string, string> GetExample(JObject catalog, string builtInName)
    {
        if (catalog?[ThemeKey] is not JObject theme)
        {
            return null;
        }

        var example = (theme[ExamplesKey] as JObject)?[builtInName]
            ?? (string.Equals(builtInName, LegacyExampleBase, StringComparison.Ordinal) ? theme[ExampleKey] : null);

        return example is JObject files && IsFolder(files)
            ? files.Properties().ToDictionary(x => x.Name, x => (string)x.Value, StringComparer.Ordinal)
            : null;
    }

    /// <summary>What is wrong with the catalog's "theme", which is optional; <c>null</c> when nothing is.</summary>
    public static string GetError(JToken theme)
    {
        if (theme is null || theme.Type == JTokenType.Null)
        {
            return null;
        }

        if (theme is not JObject value)
        {
            return "is not an object";
        }

        return Rules
            .Where(x => value[x.Key] is { } part && !x.IsValid(part))
            .Select(x => $"\"{x.Key}\" is not {x.Expected}")
            .FirstOrDefault();
    }

    private static bool IsVersion(JToken version) =>
        version.Type == JTokenType.String && !string.IsNullOrWhiteSpace((string)version) && ((string)version).Length <= ThemeDesignFiles.MaxBuiltWithLength &&
        !((string)version).Any(char.IsControl);

    private static bool IsNull(JToken value) => value.Type == JTokenType.Null;

    private static bool IsFolder(JToken value) =>
        value is JObject files && files.Properties().All(x => x.Value.Type == JTokenType.String);

    private static bool IsListOfDesigns(JToken value) =>
        value is JArray names && names.All(x => x.Type == JTokenType.String && ThemeDesignFiles.IsBuiltInName((string)x));

    private static bool IsFolderOfEachDesign(JToken value) =>
        value is JObject folders && folders.Properties().All(x => IsFolder(x.Value));
}
