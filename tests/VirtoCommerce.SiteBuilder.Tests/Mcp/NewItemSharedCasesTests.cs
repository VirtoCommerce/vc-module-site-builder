using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using VirtoCommerce.SiteBuilder.MCP.Services;
using Xunit;
using static VirtoCommerce.SiteBuilder.Data.Services.SiteBuilderPageItems;

namespace VirtoCommerce.SiteBuilder.Tests.Mcp;

public sealed class NewItemSharedCasesTests
{
    // Cases shared with the site builder shell tests, so an agent and the designer create the same item.
    private static readonly JsonObject Fixture = JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "TestData", "new-item-cases.json"))).AsObject();

    public static TheoryData<string, string, string> Cases
    {
        get
        {
            var cases = new TheoryData<string, string, string>();
            foreach (var item in Fixture["cases"].AsArray().OfType<JsonObject>())
            {
                cases.Add(GetString(item["type"]), GetString(item["kind"]), item["expected"].ToJsonString());
            }
            return cases;
        }
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void CreateItem_MatchesTheSharedCase_ItsKeysInTheSameOrder(string type, string kind, string expected)
    {
        var item = SchemaDefaults.CreateItem(Fixture["schemas"].AsObject(), type, kind == "block", new HashSet<string>(StringComparer.Ordinal));

        Assert.Equal(expected, WithoutIds(item).ToJsonString());
    }

    // The ids are random, so they are left out; the type goes first, as the two place it differently.
    private static JsonObject WithoutIds(JsonObject item)
    {
        var result = new JsonObject { [TypeKey] = item[TypeKey]?.DeepClone() };
        foreach (var (key, value) in item.Where(x => x.Key is not (IdKey or TypeKey)))
        {
            result[key] = key == BlocksKey && value is JsonArray blocks
                ? new JsonArray([.. blocks.OfType<JsonObject>().Select(WithoutIds)])
                : value?.DeepClone();
        }
        return result;
    }
}
