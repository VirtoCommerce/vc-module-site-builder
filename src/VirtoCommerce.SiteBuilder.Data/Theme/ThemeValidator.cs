using System.Diagnostics.CodeAnalysis;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using VirtoCommerce.SiteBuilder.Core;
using VirtoCommerce.SiteBuilder.Core.Theme;

namespace VirtoCommerce.SiteBuilder.Data.Theme;

public class ThemeValidator : ThemeContentReader, IThemeValidator
{
    private const string ColorTokenFieldType = "color-token";
    private const string SelectFieldType = "select";
    private const string PaletteTokensKey = "paletteTokens";

    // The designer adds this section to every page template.
    private const string PageContentSection = "page-content";

    public virtual IList<string> Validate(ThemeSource source, JObject catalog)
    {
        var errors = source.InvalidFiles.Select(x => $"{x}: not valid JSON").ToList();
        // a type the theme holds is one the storefront renders, whether or not its preview has seen it
        var themeCatalog = catalog == null ? null : ThemeCustomSections.AddToCatalog(catalog, source.CustomSections);

        ValidateTemplates(source, themeCatalog, errors);

        foreach (var (file, sectionGroup, live) in new[]
        {
            (ThemeStorage.HeaderGroupFile, source.Header, source.Published?.Header),
            (ThemeStorage.FooterGroupFile, source.Footer, source.Published?.Footer),
        })
        {
            // A first publication checks the shape only and leaves custom sections out, as it does shared components.
            if (catalog != null)
            {
                errors.AddRange(ThemeCustomSections.GetSectionGroupErrors(file, sectionGroup, themeCatalog, source.CustomSections.Keys));
            }

            ValidateSectionGroup(ThemeCustomSections.WithoutPlacements(sectionGroup, themeCatalog, source.CustomSections.Keys), file, themeCatalog, errors,
                GetLiveItems(live));
        }

        if (source.Rules != null && source.Rules is not JObject)
        {
            errors.Add($"{ThemeStorage.TemplateRulesFile}: not an object");
        }

        return errors;
    }

    private void ValidateTemplates(ThemeSource source, JObject themeCatalog, List<string> errors)
    {
        foreach (var (key, document) in source.Templates)
        {
            var file = ThemeStorage.GetTemplateFile(key);
            if (!ThemeStorage.IsTemplateKey(key))
            {
                errors.Add($"{file}: not a template key");
                continue;
            }

            if (GetPageDocument(document) is not { } pageDocument)
            {
                errors.Add($"{file}: not a page document");
                continue;
            }

            var allowPageContent = key.StartsWith(ContentPageType, StringComparison.Ordinal);
            var liveItems = GetLiveItems(source.Published?.Templates.TryGetValue(key, out var live) == true ? live : null);
            ValidateItems((JArray)pageDocument["content"], ModuleConstants.SchemaKinds.Sections, file, themeCatalog, errors, allowPageContent, liveItems);
        }
    }

    /// <param name="liveItems">
    /// The items of the file as it is live, see <see cref="GetLiveItems"/>: never null, and empty when the file is not live. An item kept as it is
    /// live takes its live item out, so that a live item keeps one item at most.
    /// </param>
    protected virtual void ValidateSectionGroup(JToken token, string file, JObject catalog, IList<string> errors,
        IDictionary<(string Kind, string Id), IList<JObject>> liveItems)
    {
        if (token == null)
        {
            return;
        }

        if (token is not JObject sectionGroup || sectionGroup["content"] is not JArray content)
        {
            errors.Add($"{file}: not a section group");
            return;
        }

        ValidateItems(content, ModuleConstants.SchemaKinds.Sections, file, catalog, errors, allowPageContent: false, liveItems);
    }

    /// <param name="liveItems">
    /// The items of the file as it is live, see <see cref="GetLiveItems"/>: never null, and empty when the file is not live. An item kept as it is
    /// live takes its live item out, so that a live item keeps one item at most.
    /// </param>
    protected virtual void ValidateItems(JArray items, string kind, string file, JObject catalog, IList<string> errors, bool allowPageContent,
        IDictionary<(string Kind, string Id), IList<JObject>> liveItems)
    {
        foreach (var token in items)
        {
            if (!TryReadItem(token, out var item, out var id, out var type))
            {
                errors.Add($"{file}: an item without an id or a type");
                continue;
            }

            if (type == ModuleConstants.SharedComponents.ReferenceType)
            {
                // A first publication checks the shape only and removes shared components without failing.
                if (catalog != null)
                {
                    errors.Add($"{file}: '{id}' places a shared component, which only a page can hold");
                }
                continue;
            }

            if (!IsKnownType(catalog, kind, type, allowPageContent) && !TakeLiveItem(item, kind, id, liveItems))
            {
                errors.Add($"{file}: '{id}' has a type the storefront does not have, '{type}'");
            }

            if (catalog != null)
            {
                ValidateValues(item, GetFields(GetItemSchema(catalog, kind, type), kind, catalog), $"{file}: '{id}'", catalog, errors);
            }

            ValidateBlocks(item, id, file, catalog, errors, liveItems);
        }
    }

    /// <summary>
    /// The items of the live file by kind and id, the sections and the blocks at any depth, that are not of a custom type: an item of a type the
    /// storefront drops, as when its plugin is off, stays in the theme as it is live until the storefront has the type again. A type with the custom
    /// prefix is the theme's own and is checked as the theme holds it. A new one for each file, as an item kept takes its live item out of it.
    /// </summary>
    protected virtual IDictionary<(string Kind, string Id), IList<JObject>> GetLiveItems(JToken live) =>
        GetItems(GetPageDocument(live)?["content"] as JArray ?? [], ModuleConstants.SchemaKinds.Sections)
            .Where(x => GetString(x.Item, "type") is { } type && !type.StartsWith(ThemeStorage.CustomSectionTypePrefix, StringComparison.Ordinal))
            .GroupBy(x => (x.Kind, Id: GetString(x.Item, "id")))
            .ToDictionary(x => x.Key, x => (IList<JObject>)x.Select(item => item.Item).ToList());

    /// <summary>Whether the item is the live one, its blocks aside: each block is checked on its own, so an item is kept whatever its blocks hold.</summary>
    protected virtual bool IsLiveItem(JObject item, JObject live) => IsSameValue(WithoutBlocks(item), WithoutBlocks(live));

    private static IEnumerable<(string Kind, JObject Item)> GetItems(JArray items, string kind) =>
        items.OfType<JObject>().SelectMany(x => GetItems(x["blocks"] as JArray ?? [], ModuleConstants.SchemaKinds.Blocks).Prepend((kind, x)));

    // the match is taken, so a live item placed twice admits only its first placement
    private bool TakeLiveItem(JObject item, string kind, string id, IDictionary<(string Kind, string Id), IList<JObject>> liveItems) =>
        liveItems.TryGetValue((kind, id), out var items) && items.FirstOrDefault(x => IsLiveItem(item, x)) is { } match && items.Remove(match);

    private static JObject WithoutBlocks(JObject item) => new(item.Properties().Where(x => x.Name != "blocks"));

    // as JToken.DeepEquals, but 3 and 3.0 are one number: a live 3.0 comes back from the designer as 3
    private static bool IsSameValue(JToken a, JToken b) => (a, b) switch
    {
        (JObject x, JObject y) => x.Count == y.Count && x.Properties().All(p => y.TryGetValue(p.Name, out var value) && IsSameValue(p.Value, value)),
        (JArray x, JArray y) => x.Count == y.Count && x.Zip(y).All(p => IsSameValue(p.First, p.Second)),
        (JValue { Type: JTokenType.Integer or JTokenType.Float } x, JValue { Type: JTokenType.Integer or JTokenType.Float } y) when x.Type != y.Type =>
            x.CompareTo(y) == 0,
        _ => JToken.DeepEquals(a, b),
    };

    protected virtual void ValidateValues(JObject item, IList<JObject> fields, string itemName, JObject catalog, IList<string> errors)
    {
        VisitValues(item, fields, path: null, (field, value, path) =>
        {
            if (GetValueError(field, value, path, catalog) is { } error)
            {
                errors.Add($"{itemName} {error}");
            }
        });
    }

    protected virtual string GetValueError(JObject field, JToken value, string path, JObject catalog)
    {
        var type = GetString(field, "type");
        if (type is not (ColorTokenFieldType or SelectFieldType))
        {
            return null;
        }

        var chosen = value is JArray list && IsSet(field, "multiple") ? list.ToList() : [value];
        if (chosen.TrueForAll(IsEmptyValue))
        {
            return IsMissingRequiredValue(field, value) ? $"has no value in '{path}', which the storefront requires" : null;
        }

        var allowed = type == ColorTokenFieldType ? GetPaletteTokens(catalog) : GetOptions(field);
        var bad = allowed == null ? null : FindValueNotAllowed(chosen, allowed);

        return bad == null ? null : $"has a value in '{path}' the storefront does not have, {DescribeValue(bad)}";
    }

    [SuppressMessage("Major Code Smell", "S1168:Empty arrays and collections should be returned instead of null",
        Justification = "null means the catalog lists no palette tokens and the value is not checked; an empty list would reject every value.")]
    protected virtual IList<JToken> GetPaletteTokens(JObject catalog)
    {
        if (catalog?[PaletteTokensKey] is not JObject tokens)
        {
            return null;
        }

        return GetStrings(tokens["light"]).Concat(GetStrings(tokens["dark"])).Distinct(StringComparer.Ordinal).Select(x => (JToken)x).ToList();
    }

    private static bool TryReadItem(JToken token, out JObject item, out string id, out string type)
    {
        item = token as JObject;
        id = item == null ? null : GetString(item, "id");
        type = item == null ? null : GetString(item, "type");

        return !string.IsNullOrWhiteSpace(id) && !string.IsNullOrWhiteSpace(type);
    }

    private static bool IsKnownType(JObject catalog, string kind, string type, bool allowPageContent) =>
        catalog == null || GetItemSchema(catalog, kind, type) != null || IsPageContent(kind, type, allowPageContent);

    private static bool IsPageContent(string kind, string type, bool allowPageContent) =>
        allowPageContent && kind == ModuleConstants.SchemaKinds.Sections && type == PageContentSection;

    private void ValidateBlocks(JObject item, string id, string file, JObject catalog, IList<string> errors,
        IDictionary<(string Kind, string Id), IList<JObject>> liveItems)
    {
        switch (item["blocks"])
        {
            case null:
                break;
            case JArray blocks:
                ValidateItems(blocks, ModuleConstants.SchemaKinds.Blocks, file, catalog, errors, allowPageContent: false, liveItems);
                break;
            default:
                errors.Add($"{file}: '{id}' has blocks that are not a list");
                break;
        }
    }

    // an absent value is the field's default
    private static bool IsMissingRequiredValue(JObject field, JToken value) =>
        IsSet(field, "required") && (value != null || IsEmptyValue(field["default"]));

    private static JToken FindValueNotAllowed(List<JToken> chosen, IList<JToken> allowed) =>
        chosen.Find(x => !IsEmptyValue(x) && !allowed.Any(option => JToken.DeepEquals(option, x)));

    // a select with remote options has no list to check against
    [SuppressMessage("Major Code Smell", "S1168:Empty arrays and collections should be returned instead of null",
        Justification = "null means the options are not known here and the value is not checked; an empty list would reject every value.")]
    private static List<JToken> GetOptions(JObject field) =>
        field["request"] != null ? null : (field["options"] as JArray)?.OfType<JObject>().Select(x => x["value"]).Where(x => x != null).ToList();

    private static bool IsSet(JObject field, string name) => field[name] is JValue { Type: JTokenType.Boolean } flag && (bool)flag;

    private static bool IsEmptyValue(JToken value) =>
        value == null || value.Type == JTokenType.Null || IsEmptyText(value) || value is JArray { Count: 0 };

    private static bool IsEmptyText(JToken value) => value is JValue { Type: JTokenType.String } text && string.IsNullOrEmpty((string)text);

    // a scalar as it is, a list or an object by its kind, so that no content beyond the value goes into the error
    private static string DescribeValue(JToken value) => value switch
    {
        JValue { Type: JTokenType.String } text => $"'{(string)text}'",
        JValue scalar => scalar.ToString(Formatting.None),
        JArray => "a list",
        _ => "an object",
    };
}
