using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Moq;
using Newtonsoft.Json.Linq;
using VirtoCommerce.MCP.Testing;
using VirtoCommerce.SiteBuilder.Core.Models;
using VirtoCommerce.SiteBuilder.Data.Services;
using VirtoCommerce.SiteBuilder.Data.Theme;
using VirtoCommerce.SiteBuilder.MCP.Tools;
using Xunit;
using static VirtoCommerce.SiteBuilder.Tests.Mcp.McpTestContext;
using Permissions = VirtoCommerce.SiteBuilder.Core.ModuleConstants.Security.Permissions;

namespace VirtoCommerce.SiteBuilder.Tests.Mcp;

public sealed class EditPageDraftToolTests : IAsyncDisposable
{
    private const string Tool = "edit_page_draft";
    private const string Content = """{ "settings": { "name": "Home", "seoInfo": { "pageTitle": "Home" } }, "content": [ { "id": "hero", "type": "hero-banner", "title": "Spring" }, { "id": "text", "type": "text" } ] }""";

    private readonly McpTestContext _context = new();

    public EditPageDraftToolTests()
    {
        _context.UsePageStore();
        _context.SeedDraft("a1", StoreA, Content);
        _context.SeedDraft("b1", StoreB, Content);
    }

    public ValueTask DisposeAsync() => _context.DisposeAsync();

    [Theory]
    [InlineData("edit_page_draft")]
    [InlineData("update_sections_bulk")]
    [InlineData("set_translations")]
    public void TheToolsThatTakeSettingValues_TellTheFormAMarkdownSettingHolds(string tool)
    {
        var schema = _context.Harness.GetTool(tool).ProtocolTool.InputSchema.GetRawText();

        Assert.Contains("resultType is markdown", schema, StringComparison.Ordinal);
    }

    [Fact]
    public void TheTool_IsVisibleWithBuilderReadAndUpdate_Only()
    {
        Assert.True(_context.Harness.IsVisible(_context.Harness.GetTool(Tool), Editor()));
        Assert.True(_context.Harness.IsVisible(_context.Harness.GetTool(Tool), StoreAEditor()));
        Assert.False(_context.Harness.IsVisible(_context.Harness.GetTool(Tool), Reader()));
        Assert.False(_context.Harness.IsVisible(_context.Harness.GetTool(Tool), McpTestUser.Create("updater").WithPermissions(Permissions.Update)));
    }

    [Fact]
    public async Task ASave_ChangesTheDraft_AndAnswersTheNewVersion()
    {
        var edit = await EditAsync(Editor(), "a1", await _context.DraftVersionAsync("a1"), [SetTitle("Summer")]);

        var draft = await _context.LoadDraftAsync("a1");
        Assert.False(edit.DryRun);
        Assert.Equal("Summer", SiteBuilderPageItems.GetString(JsonNode.Parse(draft.Content)!["content"]![0]!["title"]));
        Assert.Equal(draft.ETag, edit.VersionToken);
        Assert.Contains(edit.Changes, x => x.Field == "section hero-banner 'hero': title" && x.From?.ToString() == "Spring" && x.To?.ToString() == "Summer");
        Assert.Equal(["hero", "text"], edit.Sections.Select(x => x.Id));
        Assert.Single(_context.SavedVersions.Records);
    }

    [Fact]
    public async Task TheNewVersion_TakesTheNextEdit()
    {
        var first = await EditAsync(Editor(), "a1", await _context.DraftVersionAsync("a1"), [SetTitle("Summer")]);
        var second = await EditAsync(Editor(), "a1", first.VersionToken, [new { op = "hide_section", section_id = "text" }]);

        Assert.Contains(second.Changes, x => x.Field == "section text 'text' hidden");
    }

    [Fact]
    public async Task ADryRun_WritesNothing_AndShowsTheChange()
    {
        var token = await _context.DraftVersionAsync("a1");

        var edit = await EditAsync(Editor(), "a1", token, [SetTitle("Summer"), new { op = "add_section", type = "faq", position = 0 }], dryRun: true);

        Assert.True(edit.DryRun);
        Assert.Equal(token, edit.VersionToken);
        Assert.Contains(edit.Changes, x => x.Field == "section hero-banner 'hero': title");
        Assert.Contains(edit.Changes, x => x.Field.StartsWith("section faq '") && x.To?.ToString() == "added at position 0");
        Assert.Equal(Content, await _context.DraftContentAsync("a1"));
        Assert.Empty(_context.SavedVersions.Records);
    }

    [Fact]
    public async Task AStaleVersion_IsRefused_AndTheAgentToldToReadAgain()
    {
        var token = await _context.DraftVersionAsync("a1");
        await EditAsync(Editor(), "a1", token, [SetTitle("Summer")]);

        var result = await _context.CallAsync(Editor(), Tool, new { page_id = "a1", version_token = token, operations = new[] { SetTitle("Autumn") } });

        Assert.Equal(McpToolCallOutcome.Failed, result.Outcome);
        Assert.Contains("changed since you read it", result.Error);
        Assert.Contains("search_site_pages", result.Error);
        Assert.Contains($"It is now at version_token '{await _context.DraftVersionAsync("a1")}'", result.Error);
        Assert.Contains("read them again and check them", result.Error);
    }

    [Fact]
    public async Task AStaleVersion_IsRefused_OnADryRunToo()
    {
        var result = await _context.CallAsync(Editor(), Tool,
            new { page_id = "a1", version_token = "\"stale\"", operations = new[] { SetTitle("Autumn") }, dryRun = true });

        Assert.Contains("changed since you read it", result.Error);
    }

    [Fact]
    public async Task APageOfAnotherStore_IsRefused()
    {
        var token = await _context.DraftVersionAsync("b1");

        var result = await _context.CallAsync(StoreAEditor(), Tool, new { page_id = "b1", version_token = token, operations = new[] { SetTitle("Summer") } });

        Assert.Equal(McpToolCallOutcome.Forbidden, result.Outcome);
        Assert.Equal(Content, await _context.DraftContentAsync("b1"));
    }

    [Fact]
    public async Task AStoreEditor_EditsAPageOfTheirStore()
    {
        var edit = await EditAsync(StoreAEditor(), "a1", await _context.DraftVersionAsync("a1"), [SetTitle("Summer")]);

        Assert.NotEmpty(edit.Changes);
    }

    [Fact]
    public async Task AnAccountBoundToAnotherStore_IsRefused()
    {
        _context.BindAccountsTo(StoreB);
        var token = await _context.DraftVersionAsync("a1");

        var result = await _context.CallAsync(Editor(), Tool, new { page_id = "a1", version_token = token, operations = new[] { SetTitle("Summer") } });

        Assert.Equal(McpToolCallOutcome.Forbidden, result.Outcome);
    }

    [Fact]
    public async Task AnInvalidOperation_IsRefused_AndNothingSaved()
    {
        var token = await _context.DraftVersionAsync("a1");

        var result = await _context.CallAsync(Editor(), Tool,
            new { page_id = "a1", version_token = token, operations = new object[] { SetTitle("Summer"), new { op = "remove_section", section_id = "missing" } } });

        Assert.Equal(McpToolCallOutcome.Failed, result.Outcome);
        Assert.Contains("Operation 2 (remove_section)", result.Error);
        Assert.Equal(Content, await _context.DraftContentAsync("a1"));
    }

    [Fact]
    public async Task ContentTheSaveRefuses_IsReportedWithItsReason()
    {
        var result = await _context.CallAsync(Editor(), Tool, new
        {
            page_id = "a1",
            version_token = await _context.DraftVersionAsync("a1"),
            operations = new[] { new { op = "set_section_settings", section_id = "hero", settings = new { link = "javascript:alert(1)" } } },
        });

        Assert.Equal(McpToolCallOutcome.Failed, result.Outcome);
        Assert.Contains("was not saved", result.Error);
        Assert.Contains("content[0].link", result.Error);
        Assert.Equal(Content, await _context.DraftContentAsync("a1"));
    }

    [Fact]
    public async Task CopyingFromAPageOfAnotherStore_TheUserDoesNotRead_IsRefused()
    {
        var token = await _context.DraftVersionAsync("a1");

        var result = await _context.CallAsync(StoreAEditor(), Tool,
            new { page_id = "a1", version_token = token, operations = new[] { new { op = "copy_sections_from", source_page_id = "b1" } } });

        Assert.Equal(McpToolCallOutcome.Forbidden, result.Outcome);
    }

    [Fact]
    public async Task CopyingFromAnotherPage_AddsItsSections()
    {
        _context.SeedDraft("a2", StoreA, """{ "settings": {}, "content": [ { "id": "faq", "type": "faq" } ] }""");

        var token = await _context.DraftVersionAsync("a1");

        var edit = await EditAsync(Editor(), "a1", token, [new { op = "copy_sections_from", source_page_id = "a2", after = "hero" }]);

        Assert.Equal(["hero-banner", "faq", "text"], edit.Sections.Select(x => x.Type));
    }

    [Fact]
    public async Task PlacingASharedComponent_NeedsSharedComponentsRead()
    {
        _context.SharedComponents
            .Setup(x => x.GetAsync(It.IsAny<System.Collections.Generic.IList<string>>(), It.IsAny<string>(), It.IsAny<bool>()))
            .ReturnsAsync([new SiteBuilderSharedComponent { Id = "sc1", StoreId = StoreA, Name = "Banner" }]);
        var withComponents = McpTestUser.Create("components").WithPermissions(Permissions.Read, Permissions.Update, Permissions.SharedComponentsRead);
        var operations = new[] { new { op = "place_shared_component", shared_component_id = "sc1" } };

        var refused = await _context.CallAsync(Editor(), Tool, new { page_id = "a1", version_token = await _context.DraftVersionAsync("a1"), operations });
        var placed = await EditAsync(withComponents, "a1", await _context.DraftVersionAsync("a1"), operations);

        Assert.Equal(McpToolCallOutcome.Forbidden, refused.Outcome);
        Assert.Equal("sc1", placed.Sections.Last().SharedComponentId);
    }

    [Fact]
    public async Task AnEditThatChangesNothing_SavesNothing()
    {
        var edit = await EditAsync(Editor(), "a1", await _context.DraftVersionAsync("a1"), [SetTitle("Spring")]);

        Assert.Empty(edit.Changes);
        Assert.Contains(edit.Warnings, x => x.Contains("nothing was saved"));
        Assert.Empty(_context.SavedVersions.Records);
    }

    [Fact]
    public async Task ThePagesOwnTemplate_IsSet_WhenTheThemeOrTheStorefrontHasIt()
    {
        _context.SeedThemeFile(StoreA, "templates/page.landing.json", ProductTemplate);

        var own = await EditAsync(Editor(), "a1", await _context.DraftVersionAsync("a1"), [SetTemplate("page.landing")]);
        var builtIn = await EditAsync(Editor(), "a1", own.VersionToken, [SetTemplate("page")]);

        Assert.Contains(own.Changes, x => x.Field.Contains("template", StringComparison.Ordinal) && x.To?.ToString() == "page.landing");
        Assert.Contains(builtIn.Changes, x => x.Field.Contains("template", StringComparison.Ordinal) && x.To?.ToString() == "page");
    }

    [Theory]
    [InlineData("page.missing")]
    [InlineData("product")]
    public async Task ATemplateThatIsNotAPageTemplateOfTheStore_IsRefused(string template)
    {
        _context.SeedThemeFile(StoreA, "templates/page.landing.json", ProductTemplate);
        var token = await _context.DraftVersionAsync("a1");

        var result = await _context.CallAsync(Editor(), Tool, new { page_id = "a1", version_token = token, operations = new[] { SetTemplate(template) } });

        Assert.Equal(McpToolCallOutcome.Failed, result.Outcome);
        Assert.Contains($"no page template '{template}'", result.Error, StringComparison.Ordinal);
        Assert.Contains("page.landing", result.Error, StringComparison.Ordinal);
        Assert.Equal(Content, await _context.DraftContentAsync("a1"));
    }

    [Fact]
    public async Task ATemplateTheThemeDraftDeletes_IsRefused()
    {
        _context.SeedThemeFile(StoreA, "templates/page.landing.json", ProductTemplate);
        _context.SeedThemeFile(StoreA, "templates/page.landing.json", ThemeTemplateDeletion.Tombstone, draft: true);
        var token = await _context.DraftVersionAsync("a1");

        var result = await _context.CallAsync(Editor(), Tool, new { page_id = "a1", version_token = token, operations = new[] { SetTemplate("page.landing") } });

        Assert.Equal(McpToolCallOutcome.Failed, result.Outcome);
        Assert.Contains("no page template 'page.landing'", result.Error, StringComparison.Ordinal);
        Assert.Equal(Content, await _context.DraftContentAsync("a1"));
    }

    [Fact]
    public async Task ATemplateOnlyInTheThemeDraft_IsSet_WithAWarning()
    {
        _context.SeedThemeFile(StoreA, "templates/page.new.json", ProductTemplate, draft: true);

        var edit = await EditAsync(Editor(), "a1", await _context.DraftVersionAsync("a1"), [SetTemplate("page.new")]);

        Assert.Contains(edit.Warnings, x => x.Contains("only in the theme's draft", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(false, "the theme does not hold")]
    [InlineData(true, "the theme holds only as a draft")]
    public async Task AddingASectionOfACustomSectionTypeThePublishedThemeLacks_WarnsThatThePageIsPublishedWithoutIt(bool draftType, string why)
    {
        await _context.SeedThemeAsync(StoreA);
        if (draftType)
        {
            _context.SeedThemeFile(StoreA, "custom-sections/custom-stats.json", StatsSectionType, draft: true);
        }

        var edit = await EditAsync(Editor(), "a1", await _context.DraftVersionAsync("a1"), [new { op = "add_section", type = "custom-stats" }], dryRun: true);

        var warning = Assert.Single(edit.Warnings, x => x.Contains("(custom-stats)", StringComparison.Ordinal));
        Assert.Contains($"places custom section types {why} (custom-stats): it can still be published, but the storefront shows nothing in their place",
            warning, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("custom-Agent-Test")]
    [InlineData("custom-agent-test-")]
    public async Task AddingASectionOfATypeThatIsNoValidCustomSectionTypeName_WarnsThatThePageShowsNothingInItsPlace(string type)
    {
        await _context.SeedThemeAsync(StoreA);

        var edit = await EditAsync(Editor(), "a1", await _context.DraftVersionAsync("a1"), [new { op = "add_section", type }], dryRun: true);

        var warning = Assert.Single(edit.Warnings, x => x.Contains($"('{type}')", StringComparison.Ordinal));
        Assert.Contains($"places sections whose types are not valid custom section type names ('{type}'): it can still be published, but the " +
            "storefront shows nothing in their place", warning, StringComparison.Ordinal);
        Assert.DoesNotContain(edit.Warnings, x => x.Contains("has no section type", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AddingASectionOfAPublishedCustomSectionType_HasNoSectionTypeWarning()
    {
        await _context.SeedThemeAsync(StoreA);
        _context.SeedThemeFile(StoreA, "custom-sections/custom-stats.json", StatsSectionType);

        var edit = await EditAsync(Editor(), "a1", await _context.DraftVersionAsync("a1"), [new { op = "add_section", type = "custom-stats" }]);

        Assert.DoesNotContain(edit.Warnings, x => x.Contains("custom-stats", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ASectionOfACustomSectionType_StartsFromTheDefaultsOfItsSchema()
    {
        await _context.SeedThemeAsync(StoreA);
        _context.SeedThemeFile(StoreA, "custom-sections/custom-stats.json", StatsSectionType.Replace("\"translatable\": true", "\"translatable\": true, \"default\": \"Our year\"",
            StringComparison.Ordinal));

        await EditAsync(Editor(), "a1", await _context.DraftVersionAsync("a1"), [new { op = "add_section", type = "custom-stats" }]);

        var added = JsonNode.Parse((await _context.LoadDraftAsync("a1")).Content)["content"][2];
        Assert.Equal("Our year", SiteBuilderPageItems.GetString(added["title"]));
    }

    [Fact]
    public async Task ATextPerLanguageDefault_IsTheTextOfThePagesLanguage()
    {
        _context.SeedDraft("d1", StoreA, Content, language: "de-DE");
        await _context.SeedGreetingAsync(StoreA, storeLanguage: "en-US");

        await EditAsync(Editor(), "d1", await _context.DraftVersionAsync("d1"), [new { op = "add_section", type = "greeting" }]);

        var added = JsonNode.Parse(await _context.DraftContentAsync("d1"))["content"][2];
        Assert.Equal("Hallo", SiteBuilderPageItems.GetString(added["title"]));
    }

    [Fact]
    public async Task ADefaultBlockOfACustomSectionType_StartsFromTheDefaultsOfItsSchema()
    {
        await _context.SeedThemeAsync(StoreA);
        _context.SeedThemeFile(StoreA, "custom-sections/custom-stats.json", StatsSectionType.Replace("\"translatable\": true", "\"translatable\": true, \"default\": \"Our year\"",
            StringComparison.Ordinal));
        await _context.SaveCatalogAsync(StoreA, """
            { "sections": { "stats-row": { "blocks": ["custom-stats"], "default": { "blocks": [ { "type": "custom-stats" } ] } } } }
            """);

        await EditAsync(Editor(), "a1", await _context.DraftVersionAsync("a1"), [new { op = "add_section", type = "stats-row" }]);

        var block = JsonNode.Parse((await _context.LoadDraftAsync("a1")).Content)["content"][2]["blocks"][0];
        Assert.Equal("Our year", SiteBuilderPageItems.GetString(block["title"]));
    }

    [Theory]
    [InlineData("""{ "sections": { "faq": {} }, "blocks": null }""")]
    [InlineData("""{ "sections": { "faq": { "default": true } } }""")]
    public async Task AnAdd_OnACatalogWithAKindOfNoSchemas_OrADefaultThatIsNoObject_IsSaved(string catalog)
    {
        await _context.SeedThemeAsync(StoreA);
        await _context.SaveCatalogAsync(StoreA, catalog);

        var edit = await EditAsync(Editor(), "a1", await _context.DraftVersionAsync("a1"), [new { op = "add_section", type = "faq" }]);

        Assert.Equal("faq", edit.Sections.Last().Type);
    }

    [Fact]
    public async Task AnAdd_OnAStoreWhoseStorefrontSentNoSchemaCatalog_WarnsThatTheNewItemsStartWithoutTheirDefaults()
    {
        var edit = await EditAsync(Editor(), "a1", await _context.DraftVersionAsync("a1"), [new { op = "add_section", type = "faq" }], dryRun: true);

        Assert.Equal($"The storefront of store '{StoreA}' has not sent its schema catalog yet, so the new sections and blocks start without their defaults " +
            "and default blocks. Open the store once in the designer (its preview sends the catalog), then replace them: remove the sections and blocks " +
            "this call added and add them again.", Assert.Single(edit.Warnings));
    }

    [Fact]
    public async Task AValueOfANewSection_ThatTheMissingSchemaCatalogLeftWithoutItsPlace_IsRefusedWithTheCatalogAsItsCause()
    {
        var token = await _context.DraftVersionAsync("a1");
        object[] newBlockText = [new { op = "add_section", type = "announcement-bar", settings = new Dictionary<string, object> { ["blocks.0.text"] = "Sale" } }];
        object[] oldBlockText = [new { op = "add_section", type = "faq" }, new { op = "set_section_settings", section_id = "hero", settings = new Dictionary<string, object> { ["blocks.0.text"] = "Sale" } }];

        var refused = await _context.CallAsync(Editor(), Tool, new { page_id = "a1", version_token = token, operations = newBlockText, dryRun = true });
        var refusedOnAnOldSection = await _context.CallAsync(Editor(), Tool, new { page_id = "a1", version_token = token, operations = oldBlockText, dryRun = true });

        Assert.Equal(McpToolCallOutcome.Failed, refused.Outcome);
        Assert.Equal("Operation 1 (add_section): There is no block '0' for 'blocks.0.text'. The storefront has not sent the store's schema catalog yet, " +
            "so the new section has none of the defaults and default blocks of its type. Open the store once in the designer (its preview sends the " +
            "catalog), then repeat the call. Nothing was changed.", refused.Error);
        Assert.Equal(McpToolCallOutcome.Failed, refusedOnAnOldSection.Outcome);
        Assert.DoesNotContain("schema catalog", refusedOnAnOldSection.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ALanguageForANewSectionOfAPageWithoutOne_IsRefusedWithoutTheMissingSchemaCatalogAsItsCause()
    {
        _context.SeedDraft("n1", StoreA, Content, language: null);
        object[] operations = [new { op = "add_section", type = "faq", language = "fr-FR", settings = new Dictionary<string, object> { ["title"] = "Questions" } }];

        var refused = await _context.CallAsync(Editor(), Tool, new { page_id = "n1", version_token = await _context.DraftVersionAsync("n1"), operations, dryRun = true });

        Assert.Equal(McpToolCallOutcome.Failed, refused.Outcome);
        Assert.Contains("'title' holds one text for every language, so language does not apply", refused.Error, StringComparison.Ordinal);
        Assert.DoesNotContain("schema catalog", refused.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnEditThatAddsNothing_OrAnAddOnAStoreWithASchemaCatalog_HasNoSchemaCatalogWarning()
    {
        var token = await _context.DraftVersionAsync("a1");
        var edit = await EditAsync(Editor(), "a1", token, [SetTitle("Summer")], dryRun: true);
        await _context.SeedThemeAsync(StoreA);
        var add = await EditAsync(Editor(), "a1", token, [new { op = "add_section", type = "text" }], dryRun: true);

        Assert.DoesNotContain(edit.Warnings.Concat(add.Warnings), x => x.Contains("schema catalog", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AnAdd_OfATypeTheSchemaCatalogLacks_WarnsThatItStartsWithoutDefaults_AndNamesNoOtherType()
    {
        await _context.SeedThemeAsync(StoreA);

        var edit = await EditAsync(Editor(), "a1", await _context.DraftVersionAsync("a1"),
            [new { op = "add_section", type = "faq" }, new { op = "add_section", type = "text" }, new { op = "add_section", type = "custom-stats" }], dryRun: true);

        Assert.Equal($"The schema catalog of store '{StoreA}' has no section type 'faq', so the ones this call added start without defaults.",
            Assert.Single(edit.Warnings, x => x.Contains("schema catalog", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task AnAdd_OfATypeTheSchemaCatalogLacks_QuotesTheTypeOnOneLine()
    {
        await _context.SeedThemeAsync(StoreA);

        var edit = await EditAsync(Editor(), "a1", await _context.DraftVersionAsync("a1"), [new { op = "add_section", type = "it's\nfaq" }], dryRun: true);

        Assert.Contains("has no section type 'it''s faq', so", Assert.Single(edit.Warnings, x => x.Contains("schema catalog", StringComparison.Ordinal)),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnAddedSection_OfATypeTheCatalogHoldsOnlyAsABlock_IsNamedAsLackingASchema()
    {
        await _context.SaveCatalogAsync(StoreA, """{ "sections": { "text": {} }, "blocks": { "note": {} } }""");

        var edit = await EditAsync(Editor(), "a1", await _context.DraftVersionAsync("a1"),
            [new { op = "add_section", type = "note" }, new { op = "add_section", type = "text" }], dryRun: true);

        Assert.Equal($"The schema catalog of store '{StoreA}' has no section type 'note', so the ones this call added start without defaults.",
            Assert.Single(edit.Warnings, x => x.Contains("schema catalog", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task AnAdd_ReadsTheThemesCustomSectionTypes_OnlyWhenItAddsOne()
    {
        await _context.SeedThemeAsync(StoreA);
        _context.SeedThemeFile(StoreA, "custom-sections/custom-stats.json", StatsSectionType);
        var token = await _context.DraftVersionAsync("a1");

        await EditAsync(Editor(), "a1", token, [new { op = "add_section", type = "text" }], dryRun: true);
        _context.CustomSections.Verify(x => x.GetTypesAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<IDictionary<string, JToken>>(),
            It.IsAny<ICollection<string>>(), It.IsAny<CancellationToken>()), Times.Never);
        await EditAsync(Editor(), "a1", token, [new { op = "add_section", type = "custom-stats" }], dryRun: true);

        _context.CustomSections.Verify(x => x.GetTypesAsync(StoreA, null, null, new[] { "custom-stats" }, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task ATextInThePagesLanguage_ForOneText_IsSet()
    {
        _context.SeedDraft("d1", StoreA, Content, language: "de-DE");

        await EditAsync(Editor(), "d1", await _context.DraftVersionAsync("d1"), [SetTitle("Frühling", language: "de-DE")]);

        Assert.Equal("Frühling", SiteBuilderPageItems.GetString(JsonNode.Parse(await _context.DraftContentAsync("d1"))["content"][0]["title"]));
    }

    [Fact]
    public async Task ATextInAnotherLanguageThanThePages_ForOneText_IsRefused()
    {
        _context.SeedDraft("d1", StoreA, Content, language: "de-DE");

        var result = await _context.CallAsync(Editor(), Tool,
            new { page_id = "d1", version_token = await _context.DraftVersionAsync("d1"), operations = new[] { SetTitle("Printemps", language: "fr-FR") } });

        Assert.Equal(McpToolCallOutcome.Failed, result.Outcome);
        Assert.Contains("must be de-DE", result.Error, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("title", """{ "en-US": "Spring", "de-DE": "Frühling" }""")]
    [InlineData("button", """{ "text": { "en-US": "Shop", "de-DE": "Kaufen" } }""")]
    [InlineData("columns", """[ { "title": { "en-US": "Fast", "de-DE": "Schnell" } } ]""")]
    public async Task ATextPerLanguage_InThePagesLanguage_ForOneText_IsRefused(string setting, string value)
    {
        _context.SeedDraft("d1", StoreA, Content, language: "de-DE");

        var result = await _context.CallAsync(Editor(), Tool, new
        {
            page_id = "d1",
            version_token = await _context.DraftVersionAsync("d1"),
            operations = new[] { new { op = "set_section_settings", section_id = "hero", language = "de-DE", settings = new Dictionary<string, JsonNode> { [setting] = JsonNode.Parse(value) } } },
        });

        Assert.Equal(McpToolCallOutcome.Failed, result.Outcome);
        Assert.Contains($"'{setting}' takes one text", result.Error, StringComparison.Ordinal);
        Assert.Equal(Content, await _context.DraftContentAsync("d1"));
    }

    [Fact]
    public async Task ANullInThePagesLanguage_ForOneText_RemovesTheSetting()
    {
        _context.SeedDraft("d1", StoreA, Content, language: "de-DE");

        await EditAsync(Editor(), "d1", await _context.DraftVersionAsync("d1"), [SetTitle(null, language: "de-DE")]);

        Assert.False(JsonNode.Parse(await _context.DraftContentAsync("d1"))["content"][0].AsObject().ContainsKey("title"));
    }

    [Fact]
    public async Task AnEditThatAddsNoSuchSection_DoesNotWarnAgainOfOneThePageAlreadyPlaces()
    {
        await _context.SeedThemeAsync(StoreA);
        _context.SeedDraft("stats", StoreA, """{ "settings": {}, "content": [ { "id": "hero", "type": "hero-banner", "title": "Spring" }, { "id": "s1", "type": "custom-stats" } ] }""");

        var edit = await EditAsync(Editor(), "stats", await _context.DraftVersionAsync("stats"), [SetTitle("Summer")]);

        Assert.DoesNotContain(edit.Warnings, x => x.Contains("custom-stats", StringComparison.Ordinal));
    }

    private async Task<PageDraftEdit> EditAsync(McpTestUser user, string pageId, string token, object[] operations, bool dryRun = false)
    {
        var result = await _context.CallAsync(user, Tool, new { page_id = pageId, version_token = token, operations, dryRun });
        return result.EnsureSucceeded().Read<PageDraftEdit>();
    }

    private static object SetTemplate(string template) => new { op = "set_page_settings", settings = new { template } };

    private static object SetTitle(string title, string language = null) =>
        new { op = "set_section_settings", section_id = "hero", language, settings = new { title } };
}
