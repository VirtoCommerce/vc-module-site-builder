using System.Diagnostics.CodeAnalysis;
using System.Text.Json.Nodes;
using VirtoCommerce.SiteBuilder.Data.Theme;
using static VirtoCommerce.SiteBuilder.Core.ModuleConstants;
using static VirtoCommerce.SiteBuilder.Data.Services.SiteBuilderPageItems;

namespace VirtoCommerce.SiteBuilder.MCP.Services;

// Mirrors the designer's new item, so an agent and the designer create the same one; the shared new item cases in the test data pin the two together.
public static class SchemaDefaults
{
    internal const string DefaultKey = "default";

    public static JsonObject CreateItem(JsonObject catalog, string type, bool block, ISet<string> used) => CreateItem(catalog, type, block, used, values: null);

    public static bool HasSchema(JsonObject catalog, string type, bool block) => FindSchema(catalog, type, block) != null;

    private static JsonObject CreateItem(JsonObject catalog, string type, bool block, ISet<string> used, JsonObject values)
    {
        var schema = FindSchema(catalog, type, block);
        var item = new JsonObject { [IdKey] = NewId(type, used), [TypeKey] = type };
        Merge(item, GetValues(GetFields(catalog, schema, block)));
        Merge(item, schema?[DefaultKey] as JsonObject);
        Merge(item, values);

        if (schema?[BlocksKey] is JsonArray)
        {
            // A block's default blocks may name the block itself, so only a section's are built from their schemas.
            var blocks = GetBlocks(item)?.OfType<JsonObject>().Select(x => block ? Copy(x, used) : CreateItem(catalog, GetItemType(x), block: true, used, x)) ?? [];
            item[BlocksKey] = new JsonArray([.. blocks]);
        }
        else if (GetBlocks(item) is { } blocks)
        {
            // Blocks the schema does not declare are kept, but with ids of their own, as every item made from the defaults would share theirs.
            item[BlocksKey] = new JsonArray([.. blocks.OfType<JsonObject>().Select(x => Copy(x, used))]);
        }

        return item;
    }

    private static void Merge(JsonObject item, JsonObject values)
    {
        if (values == null)
        {
            return;
        }

        foreach (var (key, value) in values)
        {
            if (key is not (IdKey or TypeKey))
            {
                item[key] = value?.DeepClone();
            }
        }
    }

    // Sorted as the designer sorts them: the sort sets the order of the setting keys and which of two shared fields with one id gives the value.
    // The shared fields are picked as the designer and the theme reader pick them, so an agent's item has the fields theirs have.
    private static IEnumerable<JsonObject> GetFields(JsonObject catalog, JsonObject schema, bool block)
    {
        if (schema == null)
        {
            return [];
        }

        var own = GetSettings(schema).ToList();
        var ownIds = own.Select(GetId).Where(x => x != null).ToHashSet(StringComparer.Ordinal);

        return own
            .Concat(GetSharedFields(catalog, schema, block).Where(x => !ownIds.Contains(GetId(x) ?? string.Empty)))
            .OrderBy(x => x["sort"] is JsonValue sort && sort.TryGetValue<double>(out var value) ? value : 0);
    }

    private static IEnumerable<JsonObject> GetSharedFields(JsonObject catalog, JsonObject schema, bool block)
    {
        var shared = catalog[SchemaKinds.Shared] as JsonObject;
        var included = GetStrings(schema[CustomSectionFields.IncludeSharedKey]).SelectMany(x => GetSettings(shared?[x]));
        var common = GetSettings(shared?[block ? CustomSectionFields.SharedBlocksKey : CustomSectionFields.SharedSectionsKey]);

        return schema[CustomSectionFields.ExcludeSharedKey] switch
        {
            JsonValue all when all.TryGetValue<bool>(out var excludesAll) && excludesAll => included,
            JsonArray excluded => common.Concat(included).Where(x => !GetStrings(excluded).Contains(GetId(x))),
            _ => common.Concat(included),
        };
    }

    private static JsonObject GetValues(IEnumerable<JsonObject> fields)
    {
        var values = new JsonObject();
        foreach (var field in fields)
        {
            if (GetId(field) is not { Length: > 0 } id)
            {
                continue;
            }

            // as in the designer, of two fields with one id the later one gives the value, also when it has none
            if (TryGetDefault(field, out var value))
            {
                values[id] = value;
            }
            else
            {
                values.Remove(id);
            }
        }

        return values;
    }

    private static bool TryGetDefault(JsonObject field, out JsonNode value)
    {
        if (field.TryGetPropertyValue(DefaultKey, out value))
        {
            value = value?.DeepClone();
            return true;
        }

        value = GetString(field[TypeKey]) switch
        {
            CustomSectionFields.ListType => new JsonArray(),
            CustomSectionFields.ObjectType => GetValues(AsFields(field["element"])),
            _ => null,
        };

        return value != null;
    }

    private static JsonObject FindSchema(JsonObject catalog, string type, bool block) =>
        (block ? GetSchema(catalog, SchemaKinds.Blocks, type) : null) ?? GetSchema(catalog, SchemaKinds.Sections, type);

    [SuppressMessage("Major Code Smell", "S1168:Empty arrays and collections should be returned instead of null",
        Justification = "null means the catalog has no such schema; an empty schema would be read as one without fields.")]
    private static JsonObject GetSchema(JsonObject catalog, string kind, string type) =>
        type == null ? null : (catalog?[kind] as JsonObject)?[type] as JsonObject;

    private static IEnumerable<JsonObject> GetSettings(JsonNode schema) => AsFields((schema as JsonObject)?[CustomSectionFields.SettingsKey]);

    private static IEnumerable<JsonObject> AsFields(JsonNode fields) => (fields as JsonArray)?.OfType<JsonObject>() ?? [];

    private static IEnumerable<string> GetStrings(JsonNode node) => (node as JsonArray)?.Select(GetString).Where(x => x != null) ?? [];
}
