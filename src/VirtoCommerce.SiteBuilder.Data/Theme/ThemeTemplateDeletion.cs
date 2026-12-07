using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using VirtoCommerce.SiteBuilder.Core.Theme;
using VirtoCommerce.Platform.Core.Common;

namespace VirtoCommerce.SiteBuilder.Data.Theme;

/// <summary>
/// A deleted template is a draft that holds a tombstone in place of a page document: the theme's next publication removes the live file, and a
/// Discard of the draft, as of any other, leaves the live file as it is.
/// </summary>
public static class ThemeTemplateDeletion
{
    /// <summary>No page document has the key, so an alternate template's draft that holds it is a deletion and nothing else.</summary>
    public const string TombstoneKey = "$deleted";

    public const string Tombstone = """{"$deleted":true}""";

    /// <summary>A tombstone is written as one short line, so a longer file is not parsed to tell.</summary>
    public const int MaxTombstoneLength = 64;

    /// <summary>The references an error lists; the rest are counted in one more line.</summary>
    public const int ListedReferences = 10;

    /// <summary>The page types, whose own templates, the default of each type, cannot be deleted.</summary>
    public static readonly IReadOnlyList<string> PageTypes = ["product", "category", "page"];

    /// <summary>
    /// The templates the storefront has whatever the theme holds: a rule or a page that names one still gets it when the theme's own is deleted.
    /// </summary>
    public static readonly IReadOnlyList<string> BuiltIn = ["product", "product.b2c", "category", "page"];

    public static bool IsTombstone(string content)
    {
        if (string.IsNullOrEmpty(content) || content.Length > MaxTombstoneLength || !content.Contains(TombstoneKey, StringComparison.Ordinal))
        {
            return false;
        }

        try
        {
            return ThemeJson.Parse(content) is JObject { Count: 1 } token && token[TombstoneKey] is JValue { Type: JTokenType.Boolean } value && (bool)value;
        }
        catch (JsonReaderException)
        {
            return false;
        }
    }

    public static bool IsDeletable(string key) => key != null && ThemeStorage.IsTemplateKey(key) && !PageTypes.Contains(key, StringComparer.Ordinal);

    public static bool IsBuiltIn(string key) => BuiltIn.Contains(key, StringComparer.Ordinal);

    /// <summary>Only an alternate template is deleted: in product, category or page a tombstone is content, a document with no sections.</summary>
    /// <param name="file">The path relative to the theme folder.</param>
    public static bool IsDeletion(string file, string content) =>
        IsDeletable(ThemeTemplateMainSections.GetTemplateKey(file)) && IsTombstone(content);

    /// <summary>
    /// The rules that pick the template, as the storefront reads them: the storefront's default rules for a page type the file has no list for,
    /// with the ids the snapshot gives them.
    /// </summary>
    public static IList<ThemeTemplateReference> FindRules(JToken rules, string key)
    {
        var source = rules as JObject ?? new JObject();
        var defaults = JObject.Parse(ThemeSnapshotBuilder.DefaultTemplateRulesJson);
        var result = new List<ThemeTemplateReference>();

        foreach (var pageType in PageTypes)
        {
            if ((source[pageType] as JArray ?? defaults[pageType] as JArray) is not { } list)
            {
                continue;
            }

            var ids = new HashSet<string>(StringComparer.Ordinal);
            var position = 0;
            foreach (var rule in list.OfType<JObject>().Where(IsRule))
            {
                var id = ThemeSnapshotBuilder.GetTemplateRuleId(pageType, position, ThemeJson.GetString(rule, "id"), ids);
                ids.Add(id);
                position++;

                if (string.Equals(ThemeJson.GetString(rule, "template"), key, StringComparison.Ordinal))
                {
                    var reference = AbstractTypeFactory<ThemeTemplateReference>.TryCreateInstance();
                    reference.Kind = ThemeTemplateReference.RuleKind;
                    reference.Id = id;
                    reference.PageType = pageType;
                    reference.Position = position;
                    result.Add(reference);
                }
            }
        }

        return result;
    }

    public static IReadOnlyList<string> DescribeListed(IList<ThemeTemplateReference> references)
    {
        var lines = references.Take(ListedReferences).Select(Describe).ToList();
        if (references.Count > ListedReferences)
        {
            lines.Add($"and {references.Count - ListedReferences} more");
        }

        return lines;
    }

    public static string Describe(ThemeTemplateReference reference)
    {
        if (reference.Kind == ThemeTemplateReference.RuleKind)
        {
            return $"{reference.PageType} rule '{reference.Id}' (number {reference.Position})";
        }

        var culture = string.IsNullOrEmpty(reference.CultureName) ? string.Empty : $", {reference.CultureName}";
        var state = reference.Published ? "published" : "draft";

        return $"page '{reference.Name}' ({reference.Permalink}{culture}, {state})";
    }

    // as the snapshot reads a rule
    private static bool IsRule(JObject rule) => rule["template"]?.Type == JTokenType.String && rule["when"] is null or JObject;
}
