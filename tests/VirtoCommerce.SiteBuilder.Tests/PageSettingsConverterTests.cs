using System;
using System.Linq;
using System.Text.Json.Nodes;
using VirtoCommerce.SiteBuilder.Core;
using VirtoCommerce.SiteBuilder.Core.Models;
using VirtoCommerce.SiteBuilder.Data.Services;
using Xunit;

namespace VirtoCommerce.SiteBuilder.Tests;

public class PageSettingsConverterTests
{
    private const string Text = """{ "id": "text1", "type": "text", "text": "Body" }""";

    [Fact]
    public void Header_and_shown_breadcrumbs_become_the_first_two_sections()
    {
        var result = PageSettingsConverter.Convert(Page("""{ "name": "about", "header": "About us" }""", Text));

        Assert.Equal(PageSettingsConversionStatus.Converted, result.Status);
        Assert.True(result.AddedBreadcrumbs);
        Assert.True(result.AddedHeading);
        Assert.Equal(["breadcrumbs", "page-heading", "text"], Types(result.Content));
        Assert.Equal("About us", (string)Sections(result.Content)[1]["text"]);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse("""{ "name": "about", "hideBreadcrumbs": true }"""), Settings(result.Content)));
    }

    [Fact]
    public void Hidden_breadcrumbs_are_not_added()
    {
        var result = PageSettingsConverter.Convert(Page("""{ "header": "About us", "hideBreadcrumbs": true }""", Text));

        Assert.Equal(["page-heading", "text"], Types(result.Content));
        Assert.False(result.AddedBreadcrumbs);
    }

    [Fact]
    public void Breadcrumbs_without_a_header_are_added_alone()
    {
        var result = PageSettingsConverter.Convert(Page("{}", Text));

        Assert.Equal(["breadcrumbs", "text"], Types(result.Content));
        Assert.False(result.AddedHeading);
    }

    [Theory]
    [InlineData("1", false)]
    [InlineData("\"false\"", false)]
    [InlineData("0", true)]
    [InlineData("\"\"", true)]
    [InlineData("null", true)]
    [InlineData("false", true)]
    public void Breadcrumbs_are_hidden_as_the_storefront_reads_the_setting(string hidden, bool added)
    {
        var result = PageSettingsConverter.Convert(Page($$"""{ "hideBreadcrumbs": {{hidden}} }""", Text));

        Assert.Equal(added, result.AddedBreadcrumbs);
    }

    [Theory]
    [InlineData("""{ "hideBreadcrumbs": true }""")]
    [InlineData("""{ "hideBreadcrumbs": true, "header": "" }""")]
    [InlineData("""{ "hideBreadcrumbs": true, "header": null }""")]
    [InlineData("""{ "hideBreadcrumbs": "true" }""")]
    public void Page_with_nothing_to_move_is_unchanged(string settings)
    {
        var content = Page(settings, Text);

        var result = PageSettingsConverter.Convert(content);

        Assert.Equal(PageSettingsConversionStatus.Unchanged, result.Status);
        Assert.Same(content, result.Content);
    }

    [Fact]
    public void Second_run_changes_nothing()
    {
        var first = PageSettingsConverter.Convert(Page("""{ "header": "About us" }""", Text));

        Assert.Equal(PageSettingsConversionStatus.Unchanged, PageSettingsConverter.Convert(first.Content).Status);
    }

    [Fact]
    public void New_page_is_a_blank_page_as_a_move_leaves_it()
    {
        var moved = PageSettingsConverter.Convert(ModuleConstants.DefaultPageContent);

        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(PageSettingsConverter.NewPageContent), JsonNode.Parse(moved.Content)));
    }

    [Theory]
    [InlineData("false")]
    [InlineData("true")]
    public void Section_already_on_the_page_is_not_added_again(string hidden)
    {
        var sections = $$"""{ "id": "a", "type": "page-heading", "text": "New", "hidden": {{hidden}} }, { "id": "b", "type": "breadcrumbs", "hidden": {{hidden}} }""";

        var result = PageSettingsConverter.Convert(Page("""{ "name": "about", "header": "Old" }""", sections));

        Assert.Equal(PageSettingsConversionStatus.Converted, result.Status);
        Assert.Equal(["page-heading", "breadcrumbs"], Types(result.Content));
        Assert.Equal("New", (string)Sections(result.Content)[0]["text"]);
        Assert.False(Settings(result.Content).ContainsKey("header"));
        Assert.False(result.AddedHeading);
        Assert.False(result.AddedBreadcrumbs);
    }

    [Theory]
    [InlineData("{ \"header\": \"About us\" }")]
    [InlineData("{ \"header\": \"About us\", \"name\": \"\" }")]
    public void Page_without_a_name_is_named_by_its_header(string settings)
    {
        Assert.Equal("About us", (string)Settings(PageSettingsConverter.Convert(Page(settings, Text)).Content)["name"]);
    }

    [Fact]
    public void Legacy_array_keeps_its_shape()
    {
        var result = PageSettingsConverter.Convert($$"""[{ "type": "settings", "name": "about", "header": "About us" }, {{Text}}]""");

        var page = JsonNode.Parse(result.Content).AsArray();
        Assert.Equal(["settings", "breadcrumbs", "page-heading", "text"], page.Select(x => (string)x["type"]));
        Assert.True((bool)page[0]["hideBreadcrumbs"]);
        Assert.Null(page[0]["header"]);
    }

    [Theory]
    [InlineData(null, PageSettingsMigrationReasons.Empty)]
    [InlineData("", PageSettingsMigrationReasons.Empty)]
    [InlineData("{", PageSettingsMigrationReasons.InvalidJson)]
    [InlineData("""{ "settings": {}, "settings": {}, "content": [] }""", PageSettingsMigrationReasons.InvalidJson)]
    [InlineData("""{ "pageContent": [] }""", PageSettingsMigrationReasons.UnknownFormat)]
    [InlineData("""{ "content": [] }""", PageSettingsMigrationReasons.UnknownFormat)]
    [InlineData("""[{ "type": "text" }]""", PageSettingsMigrationReasons.UnknownFormat)]
    [InlineData("""{ "settings": { "header": { "en-US": "About us" } }, "content": [] }""", PageSettingsMigrationReasons.HeaderIsNotText)]
    public void Page_that_cannot_be_converted_is_skipped_with_the_reason(string content, string problem)
    {
        var result = PageSettingsConverter.Convert(content);

        Assert.Equal(PageSettingsConversionStatus.Skipped, result.Status);
        Assert.Equal(problem, result.Problem);
        Assert.Same(content, result.Content);
    }

    [Fact]
    public void New_section_ids_do_not_repeat_the_page_s()
    {
        var result = PageSettingsConverter.Convert(Page("""{ "header": "About us" }""", """{ "id": "breadcrumbs1", "type": "text" }, { "id": "pageheading1", "type": "text" }"""));

        var ids = Sections(result.Content).Select(x => (string)x["id"]).ToArray();
        Assert.Equal(ids.Length, ids.Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public void Rest_of_the_page_stays_as_it_is_written()
    {
        const string rest = """{"id":"t","type":"text","text":"<p style=\"color:#262626\">Ünïcode «текст» & more</p>","price":1.50,"date":"2026-01-01T00:00:00.000Z"}""";

        var result = PageSettingsConverter.Convert("""{"settings":{"hideBreadcrumbs":true,"name":"a","header":"H"},"content":[""" + rest + "]}");

        Assert.Contains(rest, result.Content, StringComparison.Ordinal);
    }

    [Fact]
    public void Indented_page_stays_indented()
    {
        var result = PageSettingsConverter.Convert("{\n  \"settings\": {},\n  \"content\": []\n}");

        Assert.Contains("\n  \"settings\": {", result.Content, StringComparison.Ordinal);
        Assert.DoesNotContain("\r", result.Content, StringComparison.Ordinal);
    }

    private static string Page(string settings, string sections) => $$"""{ "settings": {{settings}}, "content": [{{sections}}] }""";

    private static JsonObject Settings(string content) => JsonNode.Parse(content)["settings"].AsObject();

    private static JsonArray Sections(string content) => JsonNode.Parse(content)["content"].AsArray();

    private static string[] Types(string content) => [.. Sections(content).Select(x => (string)x["type"])];

    [Theory]
    [InlineData("Čeština 😀 日本語")]
    [InlineData("a\u00A0b \u2028 \uE001 \u200B")]
    [InlineData("""<p style=\"a\">C:\\u00e9 \u0001 \n 'x' & &amp;</p>""")]
    public void Convert_Text_StaysAsItIsWritten(string text)
    {
        var converted = PageSettingsConverter.Convert($$"""{"settings":{"header":"H"},"content":[{"type":"text","html":"{{text}}"}]}""");

        Assert.Equal(PageSettingsConversionStatus.Converted, converted.Status);
        Assert.EndsWith($$"""{"type":"text","html":"{{text}}"}]}""", converted.Content, System.StringComparison.Ordinal);
    }

    [Fact]
    public void Convert_HalfOfASurrogatePair_IsSkipped()
    {
        const string content = """{"settings":{"header":"H"},"content":[{"type":"text","html":"\uD83D"}]}""";

        var converted = PageSettingsConverter.Convert(content);

        Assert.Equal((PageSettingsConversionStatus.Skipped, PageSettingsMigrationReasons.InvalidJson, content), (converted.Status, converted.Problem, converted.Content));
    }
}
