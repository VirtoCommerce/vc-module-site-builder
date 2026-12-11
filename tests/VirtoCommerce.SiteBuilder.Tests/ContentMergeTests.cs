using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using VirtoCommerce.SiteBuilder.Core.Models;
using VirtoCommerce.SiteBuilder.Data.Services;
using Xunit;

namespace VirtoCommerce.SiteBuilder.Tests;

public class ContentMergeTests
{
    private const string Base = """
        {"settings":{"type":"settings","seoInfo":{"pageTitle":"Home"},"layout":"wide"},
         "content":[{"id":"hero","type":"hero","title":"Hello"},{"id":"text","type":"text","body":"Old"},{"id":"cta","type":"cta","label":"Buy"}]}
        """;

    [Fact]
    public void Merge_DifferentSectionsChanged_KeepsBothAndHasNoConflict()
    {
        var mine = Base.Replace("\"Hello\"", "\"Hello there\"");
        var theirs = Base.Replace("\"Old\"", "\"New\"");

        var result = ContentMerge.Merge(Base, mine, theirs);

        Assert.False(result.HasConflicts);
        Assert.Equal(["Hello there", "New"], [Section(result, "hero")["title"]!.GetValue<string>(), Section(result, "text")["body"]!.GetValue<string>()]);
        Assert.Equal([("section:hero", "changed", (string)null), ("section:text", null, "changed")], result.Changes.Select(x => (x.Key, x.Mine, x.Theirs)));
    }

    [Fact]
    public void Merge_SameSectionChangedDifferently_IsAConflictWithoutContentUntilPicked()
    {
        var mine = Base.Replace("\"Hello\"", "\"Mine\"");
        var theirs = Base.Replace("\"Hello\"", "\"Theirs\"");

        var unresolved = ContentMerge.Merge(Base, mine, theirs);
        var theirsPicked = ContentMerge.Merge(Base, mine, theirs, new Dictionary<string, string> { ["section:hero"] = "theirs" });
        var minePicked = ContentMerge.Merge(Base, mine, theirs, new Dictionary<string, string> { ["section:hero"] = "mine" });

        var conflict = Assert.Single(unresolved.Changes);
        Assert.True(conflict.Conflict);
        Assert.Equal(("hero", "hero", (string)null), (conflict.Id, conflict.Type, conflict.Resolution));
        Assert.Null(unresolved.Content);
        Assert.Equal("Theirs", Section(theirsPicked, "hero")["title"]!.GetValue<string>());
        Assert.Equal("Mine", Section(minePicked, "hero")["title"]!.GetValue<string>());
        Assert.Equal("mine", Assert.Single(minePicked.Changes).Resolution);
    }

    [Fact]
    public void Merge_SameChangeOnBothSides_IsNoConflict()
    {
        var both = Base.Replace("\"Hello\"", "\"Same\"");

        var result = ContentMerge.Merge(Base, both, both);

        var change = Assert.Single(result.Changes);
        Assert.Equal(("changed", "changed", false), (change.Mine, change.Theirs, change.Conflict));
        Assert.Equal("Same", Section(result, "hero")["title"]!.GetValue<string>());
    }

    [Fact]
    public void Merge_SectionRemovedByOneSideAndChangedByTheOther_IsAConflict()
    {
        var mine = Base.Replace("""{"id":"cta","type":"cta","label":"Buy"}""", """{"id":"cta","type":"cta","label":"Order now"}""");
        var theirs = Base.Replace(""",{"id":"cta","type":"cta","label":"Buy"}""", "");

        var removed = ContentMerge.Merge(Base, mine, theirs, new Dictionary<string, string> { ["section:cta"] = "theirs" });
        var kept = ContentMerge.Merge(Base, mine, theirs, new Dictionary<string, string> { ["section:cta"] = "mine" });

        var change = Assert.Single(removed.Changes);
        Assert.Equal(("changed", "removed", true), (change.Mine, change.Theirs, change.Conflict));
        Assert.Equal(["hero", "text"], Ids(removed));
        Assert.Equal(["hero", "text", "cta"], Ids(kept));
    }

    [Fact]
    public void Merge_SectionsAddedOnBothSides_GoAfterTheSectionTheyFollow()
    {
        var mine = Base.Replace("""{"id":"text",""", """{"id":"mine1","type":"banner"},{"id":"text",""");
        var theirs = Base.Replace("""{"id":"cta",""", """{"id":"theirs1","type":"faq"},{"id":"cta",""");

        var result = ContentMerge.Merge(Base, mine, theirs);

        Assert.False(result.HasConflicts);
        Assert.Equal(["hero", "mine1", "text", "theirs1", "cta"], Ids(result));
        Assert.Equal([("section:mine1", "added", (string)null), ("section:theirs1", null, "added")], result.Changes.Select(x => (x.Key, x.Mine, x.Theirs)));
    }

    [Fact]
    public void Merge_SectionsRemovedByOneSide_StayRemoved()
    {
        var mine = Base.Replace("\"Old\"", "\"Mine\"");
        var theirs = Base.Replace("""{"id":"hero","type":"hero","title":"Hello"},""", "");

        var result = ContentMerge.Merge(Base, mine, theirs);

        Assert.Equal(["text", "cta"], Ids(result));
        Assert.Equal("Mine", Section(result, "text")["body"]!.GetValue<string>());
    }

    [Fact]
    public void Merge_OneSideMovedSections_KeepsTheMoveAndTheOtherSidesChanges()
    {
        var mine = """
            {"settings":{"type":"settings","seoInfo":{"pageTitle":"Home"},"layout":"wide"},
             "content":[{"id":"cta","type":"cta","label":"Buy"},{"id":"hero","type":"hero","title":"Hello"},{"id":"text","type":"text","body":"Old"}]}
            """;
        var theirs = Base.Replace("\"Old\"", "\"New\"");

        var result = ContentMerge.Merge(Base, mine, theirs);

        Assert.False(result.HasConflicts);
        Assert.Equal(["cta", "hero", "text"], Ids(result));
        Assert.Equal("New", Section(result, "text")["body"]!.GetValue<string>());
        Assert.Contains(result.Changes, x => x.Key == "order" && x.Mine == "moved" && x.Theirs == null);
    }

    [Fact]
    public void Merge_BothSidesMovedSectionsDifferently_IsAnOrderConflict()
    {
        var mine = """{"settings":{},"content":[{"id":"b","type":"t"},{"id":"a","type":"t"},{"id":"c","type":"t"}]}""";
        var theirs = """{"settings":{},"content":[{"id":"a","type":"t"},{"id":"c","type":"t"},{"id":"b","type":"t"}]}""";
        const string baseContent = """{"settings":{},"content":[{"id":"a","type":"t"},{"id":"b","type":"t"},{"id":"c","type":"t"}]}""";

        var unresolved = ContentMerge.Merge(baseContent, mine, theirs);
        var theirsPicked = ContentMerge.Merge(baseContent, mine, theirs, new Dictionary<string, string> { ["order"] = "theirs" });

        Assert.True(Assert.Single(unresolved.Changes).Conflict);
        Assert.Null(unresolved.Content);
        Assert.Equal(["a", "c", "b"], Ids(theirsPicked));
    }

    [Fact]
    public void Merge_PageSettings_AreMergedOneByOne()
    {
        var mine = Base.Replace("\"wide\"", "\"narrow\"");
        var theirs = Base.Replace("\"pageTitle\":\"Home\"", "\"pageTitle\":\"Welcome\"");

        var result = ContentMerge.Merge(Base, mine, theirs);

        var settings = JsonNode.Parse(result.Content)!["settings"]!;
        Assert.False(result.HasConflicts);
        Assert.Equal(("narrow", "Welcome"), (settings["layout"]!.GetValue<string>(), settings["seoInfo"]!["pageTitle"]!.GetValue<string>()));
        Assert.Equal(["setting:layout", "setting:seoInfo"], result.Changes.Select(x => x.Key).Order());
    }

    [Fact]
    public void Merge_LegacyArray_KeepsItsShape()
    {
        const string baseContent = """[{"type":"settings","name":"Home"},{"id":"a","type":"text","body":"1"},{"id":"b","type":"text","body":"2"}]""";
        var mine = baseContent.Replace("\"1\"", "\"one\"");
        var theirs = baseContent.Replace("\"2\"", "\"two\"");

        var result = ContentMerge.Merge(baseContent, mine, theirs);

        var root = Assert.IsType<JsonArray>(JsonNode.Parse(result.Content));
        Assert.Equal(3, root.Count);
        Assert.Equal(("one", "two"), (root[1]!["body"]!.GetValue<string>(), root[2]!["body"]!.GetValue<string>()));
    }

    [Fact]
    public void Merge_SectionGroupFile_KeepsItsPropertiesAndGetsNoSettings()
    {
        const string baseContent = """{"type":"header","name":"Header","content":[{"id":"h1","type":"site-header","logo":"a.png"},{"id":"bar","type":"announcement-bar","text":"Hi"}]}""";
        var mine = baseContent.Replace("a.png", "b.png");
        var theirs = baseContent.Replace("\"Hi\"", "\"Sale\"");

        var result = ContentMerge.Merge(baseContent, mine, theirs);

        var root = JsonNode.Parse(result.Content)!.AsObject();
        Assert.False(root.ContainsKey("settings"));
        Assert.Equal(("header", "Header"), (root["type"]!.GetValue<string>(), root["name"]!.GetValue<string>()));
        Assert.Equal(("b.png", "Sale"), (Section(result, "h1")["logo"]!.GetValue<string>(), Section(result, "bar")["text"]!.GetValue<string>()));
    }

    [Fact]
    public void Merge_ObjectWithoutSections_IsMergedPropertyByProperty()
    {
        const string baseContent = """{"primary":"#000","secondary":"#111","accent":"#222"}""";
        const string mine = """{"primary":"#f00","secondary":"#111","accent":"#222"}""";
        const string theirs = """{"primary":"#000","secondary":"#0f0","accent":"#222","info":"#00f"}""";

        var result = ContentMerge.Merge(baseContent, mine, theirs);

        Assert.False(result.HasConflicts);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse("""{"primary":"#f00","secondary":"#0f0","accent":"#222","info":"#00f"}"""), JsonNode.Parse(result.Content)));
        Assert.Equal(["property:info", "property:primary", "property:secondary"], result.Changes.Select(x => x.Key).Order());
    }

    [Fact]
    public void Merge_TokensOfPlainValues_AreMergedByTheirKeys()
    {
        const string baseContent = """{"fonts":[{"family":"Inter"}],"shadow":"soft"}""";
        const string mine = """{"fonts":[{"family":"Inter"}],"tokens":{"vc_radius":"8px","vc_frame_gap":"0"},"shadow":"soft"}""";
        const string theirs = """{"fonts":[{"family":"Inter"}],"tokens":{"vc_base_font_family":"Inter","vc_frame_gap":"16px"},"shadow":"soft"}""";

        var result = ContentMerge.Merge(baseContent, mine, theirs, new Dictionary<string, string> { ["property:tokens/vc_frame_gap"] = "theirs" });

        Assert.True(JsonNode.DeepEquals(
            JsonNode.Parse("""{"fonts":[{"family":"Inter"}],"tokens":{"vc_radius":"8px","vc_frame_gap":"16px","vc_base_font_family":"Inter"},"shadow":"soft"}"""),
            JsonNode.Parse(result.Content)));
        Assert.Equal(
            [("property:tokens/vc_base_font_family", false), ("property:tokens/vc_frame_gap", true), ("property:tokens/vc_radius", false)],
            result.Changes.Select(x => (x.Key, x.Conflict)).Order());
    }

    [Fact]
    public void Merge_TokensRemovedOnOneSide_RemovesTheKeysTheOtherDidNotChange()
    {
        const string baseContent = """{"tokens":{"vc_radius":"8px","vc_frame_gap":"0"}}""";
        const string mine = """{"tokens":{"vc_radius":"8px","vc_frame_gap":"0","vc_widget_radius":"4px"}}""";

        var result = ContentMerge.Merge(baseContent, mine, "{}");

        Assert.False(result.HasConflicts);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse("""{"tokens":{"vc_widget_radius":"4px"}}"""), JsonNode.Parse(result.Content)));
    }

    [Fact]
    public void Merge_TokensThatAreNotAnObjectOfPlainValuesOnEverySide_AreMergedWhole()
    {
        const string baseContent = """{"tokens":{"a":"1"}}""";
        const string mine = """{"tokens":{"a":"1","b":"2"}}""";
        const string theirs = """{"tokens":{"a":"1","c":{"d":"3"}}}""";

        var result = ContentMerge.Merge(baseContent, mine, theirs);

        Assert.Equal([("property:tokens", true)], result.Changes.Select(x => (x.Key, x.Conflict)));
    }

    [Fact]
    public void Merge_ObjectOfPlainValuesOtherThanTokens_IsMergedWhole()
    {
        const string baseContent = """{"current":{"a":"1"}}""";
        const string mine = """{"current":{"a":"1","b":"2"}}""";
        const string theirs = """{"current":{"a":"1","c":"3"}}""";

        var result = ContentMerge.Merge(baseContent, mine, theirs);

        Assert.Equal([("property:current", true)], result.Changes.Select(x => (x.Key, x.Conflict)));
    }

    [Fact]
    public void Merge_DocumentThatDidNotExist_TakesBothSidesSections()
    {
        const string mine = """{"type":"footer","name":"Footer","content":[{"id":"m","type":"site-footer"}]}""";
        const string theirs = """{"type":"footer","name":"Footer","content":[{"id":"t","type":"site-footer"}]}""";

        var result = ContentMerge.Merge(null, mine, theirs);

        Assert.Equal(["m", "t"], Ids(result));
        Assert.Contains(result.Changes, x => x.Key == "property:type" && x.Mine == "added" && x.Theirs == "added" && !x.Conflict);
    }

    [Fact]
    public void Merge_StoredSectionsWithoutIds_AreNamedByTheirPlaceOnEverySide()
    {
        // stored without ids; the designer's base names them by place
        const string stored = """{"settings":{},"content":[{"type":"hero","title":"Hello"},{"type":"text","body":"Old"}]}""";
        const string baseContent = """{"settings":{},"content":[{"id":"hero1","type":"hero","title":"Hello"},{"id":"text2","type":"text","body":"Old"}]}""";
        var mine = baseContent.Replace("\"Hello\"", "\"Mine\"");

        var theirsAsStored = ContentMerge.Merge(baseContent, mine, stored.Replace("\"Old\"", "\"New\""));
        var theirsWithIds = ContentMerge.Merge(baseContent, mine, baseContent.Replace("\"Old\"", "\"New\""));

        foreach (var result in new[] { theirsAsStored, theirsWithIds })
        {
            Assert.False(result.HasConflicts);
            Assert.Equal(["hero1", "text2"], Ids(result));
            Assert.Equal(("Mine", "New"), (Section(result, "hero1")["title"]!.GetValue<string>(), Section(result, "text2")["body"]!.GetValue<string>()));
        }
    }

    [Fact]
    public void Merge_SectionsSharingAnId_KeepsEachOne()
    {
        const string baseContent = """{"settings":{},"content":[{"id":"x","type":"text","body":"One"},{"id":"x","type":"text","body":"Two"}]}""";
        var mine = baseContent.Replace("\"One\"", "\"One mine\"");
        var theirs = baseContent.Replace("\"Two\"", "\"Two theirs\"");

        var result = ContentMerge.Merge(baseContent, mine, theirs);

        Assert.False(result.HasConflicts);
        var bodies = JsonNode.Parse(result.Content)!["content"]!.AsArray().Select(x => x!["body"]!.GetValue<string>());
        Assert.Equal(["One mine", "Two theirs"], bodies);
    }

    [Fact]
    public void Merge_DocumentsThatAreNotJsonObjects_AreMergedAsAWhole()
    {
        var unresolved = ContentMerge.Merge("[1]", "[2]", "[3]");
        var oneSide = ContentMerge.Merge("[1]", "[1]", "[3]");

        Assert.Equal(("document", true), (Assert.Single(unresolved.Changes).Key, unresolved.HasConflicts));
        Assert.Equal("[3]", oneSide.Content);
    }

    [Fact]
    public void Merge_DocumentRemovedMeanwhile_IsOneConflictForTheWholeDocument()
    {
        var mine = Base.Replace("\"Hello\"", "\"Mine\"");

        var unresolved = ContentMerge.Merge(Base, mine, null);
        var minePicked = ContentMerge.Merge(Base, mine, null, new Dictionary<string, string> { ["document"] = "mine" });
        var theirsPicked = ContentMerge.Merge(Base, mine, null, new Dictionary<string, string> { ["document"] = "theirs" });

        var change = Assert.Single(unresolved.Changes);
        Assert.Equal(("document", "changed", "removed", true), (change.Key, change.Mine, change.Theirs, change.Conflict));
        Assert.Null(unresolved.Content);
        Assert.Equal(mine, minePicked.Content);
        Assert.False(theirsPicked.IsResolved);
        Assert.Null(theirsPicked.Content);
    }

    [Fact]
    public void Merge_NothingChangedMeanwhile_KeepsWhatIsSaved()
    {
        var mine = Base.Replace("\"Hello\"", "\"Mine\"");

        var result = ContentMerge.Merge(Base, mine, Base);

        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(mine), JsonNode.Parse(result.Content)));
    }

    private static JsonObject Section(ContentMergeResult result, string id) =>
        JsonNode.Parse(result.Content)!["content"]!.AsArray().OfType<JsonObject>().Single(x => x["id"]!.GetValue<string>() == id);

    private static List<string> Ids(ContentMergeResult result)
    {
        var root = JsonNode.Parse(result.Content)!;
        var sections = root is JsonArray legacy ? legacy.Skip(1) : root["content"]!.AsArray();
        return sections.Select(x => x!["id"]!.GetValue<string>()).ToList();
    }
}
