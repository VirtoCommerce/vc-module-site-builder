using System.Linq;
using System.Text.Json.Nodes;
using VirtoCommerce.SiteBuilder.Data.Services;
using Xunit;

namespace VirtoCommerce.SiteBuilder.Tests;

public class SiteBuilderPageItemsTests
{
    [Fact]
    public void AssignMissingIds_NamesItemsByTheirPlace_AsTheDesignerDoes()
    {
        // the same case as the designer's "items without an id are named by their place" test: both sides must name them alike
        var sections = JsonNode.Parse("""
            [{"type":"slider","blocks":[{"type":"text"},{"id":"keep","type":"image"}]},{"id":"slider1","type":"hero"},{"type":"my-hero"},{"blocks":[{}]}]
            """)!.AsArray();

        SiteBuilderPageItems.AssignMissingIds(sections);

        Assert.Equal(["slider1-2", "slider1", "myhero3", "item4"], sections.Select(SiteBuilderPageItems.GetId));
        Assert.Equal(["slider1-2-text1", "keep"], sections[0]!["blocks"]!.AsArray().Select(SiteBuilderPageItems.GetId));
        Assert.Equal(["item4-item1"], sections[3]!["blocks"]!.AsArray().Select(SiteBuilderPageItems.GetId));
    }

    [Fact]
    public void AssignMissingIds_LeavesBlocksInsideABlockAsStored_AsTheDesignerDoes()
    {
        var sections = JsonNode.Parse("""[{"type":"slider","blocks":[{"type":"row","blocks":[{"type":"text"}]}]}]""")!.AsArray();

        SiteBuilderPageItems.AssignMissingIds(sections);

        var row = sections[0]!["blocks"]![0]!;
        Assert.Equal("slider1-row1", SiteBuilderPageItems.GetId(row));
        Assert.Null(SiteBuilderPageItems.GetId(row["blocks"]![0]));
    }
}
