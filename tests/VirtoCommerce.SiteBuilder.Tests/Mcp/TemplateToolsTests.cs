using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using VirtoCommerce.MCP.Testing;
using VirtoCommerce.SiteBuilder.Data.Theme;
using VirtoCommerce.SiteBuilder.MCP.Services;
using VirtoCommerce.SiteBuilder.MCP.Tools;
using Xunit;
using static VirtoCommerce.SiteBuilder.Tests.Mcp.McpTestContext;
using Permissions = VirtoCommerce.SiteBuilder.Core.ModuleConstants.Security.Permissions;

namespace VirtoCommerce.SiteBuilder.Tests.Mcp;

public sealed class TemplateToolsTests : IAsyncDisposable
{
    private const string Rules = """{ "version": 2, "product": [ { "id": "bikes", "template": "product.bicycles", "when": { "inCategory": ["bikes"] } } ] }""";

    private readonly McpTestContext _context = new();

    public ValueTask DisposeAsync() => _context.DisposeAsync();

    private static McpTestUser Designer() => McpTestUser.Create("designer").WithPermissions(Permissions.Read, Permissions.Update, Permissions.Templates);

    private static McpTestUser StoreADesigner() =>
        McpTestUser.Create("store-a-designer").WithScopedPermission(Permissions.Read, StoreScope, StoreA).WithPermissions(Permissions.Update, Permissions.Templates);

    private async Task SeedAsync()
    {
        _context.UsePageStore();
        await _context.SeedThemeAsync(StoreA);
        await _context.SeedThemeAsync(StoreB);
        _context.SeedThemeFile(StoreA, "templates/product.bicycles.json", ProductTemplate, draft: true);
        _context.SeedThemeFile(StoreA, "config/template_rules.json", Rules);
    }

    [Fact]
    public void TheEdit_NeedsBuilderUpdateAndTemplates()
    {
        var tool = _context.Harness.GetTool("edit_template");

        Assert.True(_context.Harness.IsVisible(tool, Designer()));
        Assert.False(_context.Harness.IsVisible(tool, McpTestUser.Create("editor").WithPermissions(Permissions.Read, Permissions.Update)));
        Assert.False(_context.Harness.IsVisible(tool, McpTestUser.Create("theme").WithPermissions(Permissions.Read, Permissions.Update, Permissions.Theme)));
    }

    [Fact]
    public async Task TheList_TellsEachTemplate_AndTheRulesThatGiveItPages()
    {
        await SeedAsync();

        var search = (await _context.CallAsync(Reader(), "search_templates", new { store_id = StoreA })).EnsureSucceeded().Read<TemplateSearch>();

        Assert.Equal(["product", "product.bicycles"], search.Items.Select(x => x.Key));
        var bicycles = search.Items[1];
        Assert.Equal((false, false, true, "product"), (bicycles.IsDefault, bicycles.Published, bicycles.HasDraft, bicycles.PageType));
        Assert.Equal(["bikes"], bicycles.Rules);
        Assert.Contains(search.Rules, x => x.Id == "bikes" && x.PageType == "product" && x.Position == 0 && !x.IsDefault);
        Assert.False(string.IsNullOrEmpty(search.RulesVersionToken));
    }

    [Fact]
    public async Task OneTemplate_IsReadWithItsSectionsAndVersion()
    {
        await SeedAsync();

        var search = (await _context.CallAsync(Reader(), "search_templates", new { store_id = StoreA, template_key = "product" })).EnsureSucceeded().Read<TemplateSearch>();

        Assert.Equal(["main", "reviews"], search.Template.Sections.Select(x => x["id"]!.GetValue<string>()));
        Assert.Equal(("product-info", "Shown"), (search.Template.MainSection, search.Template.MainSectionState));
        Assert.False(string.IsNullOrEmpty(search.Template.VersionToken));
    }

    [Fact]
    public async Task TheSectionFilter_FindsTheTemplatesThatHoldTheSection()
    {
        await SeedAsync();
        _context.SeedThemeFile(StoreA, "templates/category.json", """{ "settings": {}, "content": [ { "id": "list", "type": "category-listing" } ] }""");

        var search = (await _context.CallAsync(Reader(), "search_templates", new { store_id = StoreA, section_type = "product-reviews" })).EnsureSucceeded().Read<TemplateSearch>();

        Assert.Equal(["product", "product.bicycles"], search.Items.Select(x => x.Key));
        Assert.All(search.Items, x => Assert.Equal("reviews", Assert.Single(x.Sections).Id));
    }

    [Fact]
    public async Task AUserOfStoreA_CannotReadOrEditTheTemplatesOfStoreB()
    {
        await SeedAsync();

        var read = await _context.CallAsync(StoreAReader(), "search_templates", new { store_id = StoreB });
        var edit = await _context.CallAsync(StoreADesigner(), "edit_template", new { store_id = StoreB, template_key = "product.bikes", copy_of = "product" });

        Assert.Equal(McpToolCallOutcome.Forbidden, read.Outcome);
        Assert.Equal(McpToolCallOutcome.Forbidden, edit.Outcome);
        Assert.Null(_context.ReadThemeFile(StoreB, "templates/product.bikes.json", draft: true));
    }

    [Fact]
    public async Task ACopy_CreatesTheAlternateTemplateAsADraft()
    {
        await SeedAsync();

        var change = (await _context.CallAsync(Designer(), "edit_template", new
        {
            store_id = StoreA,
            template_key = "product.gloves",
            copy_of = "product",
            operations = new[] { new { op = "add_section", type = "text", settings = new { title = "Sizes" } } },
        })).EnsureSucceeded().Read<ThemeFileChange>();

        var saved = JsonNode.Parse(_context.ReadThemeFile(StoreA, "templates/product.gloves.json", draft: true)!)!;
        Assert.Equal(["product-info", "product-reviews", "text"], saved["content"]!.AsArray().Select(x => x!["type"]!.GetValue<string>()));
        Assert.Null(_context.ReadThemeFile(StoreA, "templates/product.gloves.json"));
        Assert.Equal("create_template", change.Action);
        Assert.Contains(change.Warnings, x => x.Contains("edit_template_rules", StringComparison.Ordinal));
    }

    private const string BuiltInTemplates = """
        {
          "page": { "type": "pages" },
          "product-page": {
            "type": "themes",
            "previewMessage": { "templateKey": "product" },
            "default": {
              "version": 3,
              "settings": { "name": "Built in" },
              "content": [
                { "id": "info", "type": "product-info", "variationsLayout": "b2b", "blocks": [ { "id": "props", "type": "product-properties" }, { "id": "vars", "type": "product-variations" } ] },
                { "id": "reviews", "type": "product-reviews" }
              ]
            }
          }
        }
        """;

    private async Task SeedBuiltInTemplatesAsync()
    {
        _context.UsePageStore();
        await _context.SeedCatalogAsync(StoreA, [.. ThemeSections, "product-properties", "product-variations"], templates: BuiltInTemplates);
    }

    [Theory]
    [InlineData("product", null)]
    [InlineData("product", "product")]
    [InlineData("product.gloves", "product")]
    public async Task ATemplateTheThemeLacks_StartsFromTheStorefrontsBuiltInOne(string key, string copyOf)
    {
        await SeedBuiltInTemplatesAsync();

        (await _context.CallAsync(Designer(), "edit_template", new
        {
            store_id = StoreA,
            template_key = key,
            copy_of = copyOf,
            operations = new[] { new { op = "add_section", type = "text", settings = new { title = "Sizes" } } },
        })).EnsureSucceeded();

        var saved = JsonNode.Parse(_context.ReadThemeFile(StoreA, $"templates/{key}.json", draft: true)!)!;
        Assert.Null(saved["version"]);
        Assert.Null(saved["settings"]!["name"]);
        Assert.Equal(["product-info", "product-reviews", "text"], saved["content"]!.AsArray().Select(x => x!["type"]!.GetValue<string>()));
        Assert.Equal(["product-properties", "product-variations"], saved["content"]![0]!["blocks"]!.AsArray().Select(x => x!["type"]!.GetValue<string>()));
    }

    [Fact]
    public async Task ACopyOfATemplateWithoutABuiltInOne_IsRefused()
    {
        await SeedBuiltInTemplatesAsync();

        var result = await _context.CallAsync(Designer(), "edit_template", new { store_id = StoreA, template_key = "category.sale", copy_of = "category" });

        Assert.Equal(McpToolCallOutcome.Failed, result.Outcome);
        Assert.Contains("has no template 'category' to copy", result.Error, StringComparison.Ordinal);
        Assert.Null(_context.ReadThemeFile(StoreA, "templates/category.sale.json", draft: true));
    }

    [Fact]
    public async Task AKeyTheThemeDoesNotHave_WithoutCopyOf_IsRefused_AndCreatesNothing()
    {
        await SeedAsync();

        var result = await _context.CallAsync(Designer(), "edit_template", new
        {
            store_id = StoreA,
            template_key = "product.bicycels",
            operations = new[] { new { op = "add_section", type = "text", settings = new { title = "Sizes" } } },
        });

        Assert.Equal(McpToolCallOutcome.Failed, result.Outcome);
        Assert.Contains("The theme has no template 'product.bicycels'. To create it, pass copy_of", result.Error, StringComparison.Ordinal);
        Assert.Null(_context.ReadThemeFile(StoreA, "templates/product.bicycels.json", draft: true));
    }

    [Fact]
    public async Task ACopy_DoesNotTakeItsSourcesName_AndKeepsItsOtherSettings()
    {
        await SeedAsync();
        _context.SeedThemeFile(StoreA, "templates/product.bicycles.json",
            """{ "settings": { "name": "Bicycles", "color_scheme": "dark" }, "content": [ { "id": "main", "type": "product-info" } ] }""", draft: true);

        (await _context.CallAsync(Designer(), "edit_template", new { store_id = StoreA, template_key = "product.gloves", copy_of = "product.bicycles" }))
            .EnsureSucceeded();

        var settings = JsonNode.Parse(_context.ReadThemeFile(StoreA, "templates/product.gloves.json", draft: true)!)!["settings"]!.AsObject();
        Assert.Null(settings["name"]);
        Assert.Equal("dark", settings["color_scheme"]!.GetValue<string>());
    }

    [Fact]
    public async Task ADefaultTemplateCreated_IsNotSentToTheRules()
    {
        await SeedAsync();

        var change = (await _context.CallAsync(Designer(), "edit_template", new
        {
            store_id = StoreA,
            template_key = "category",
            operations = new[] { new { op = "add_section", type = "text", settings = new { title = "Sizes" } } },
        })).EnsureSucceeded().Read<ThemeFileChange>();

        Assert.Equal("create_template", change.Action);
        Assert.DoesNotContain(change.Warnings, x => x.Contains("edit_template_rules", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ADryRun_WritesNothing_AndShowsTheSectionChanges()
    {
        await SeedAsync();
        var before = _context.Blobs.Files.ToDictionary(x => x.Key, x => x.Value);
        var token = await VersionOfAsync("product");

        var change = (await _context.CallAsync(Designer(), "edit_template", new
        {
            store_id = StoreA,
            template_key = "product",
            version_token = token,
            operations = new[] { new { op = "hide_section", section_id = "reviews" } },
            dryRun = true,
        })).EnsureSucceeded().Read<ThemeFileChange>();

        Assert.True(change.DryRun);
        Assert.Contains(change.Changes, x => x.Field == "section product-reviews 'reviews' hidden" && x.To?.ToString() == "true");
        Assert.Equal(before, _context.Blobs.Files);
        Assert.Empty(_context.SavedVersions.Records);
    }

    [Fact]
    public async Task AnEdit_SavesTheDraft_AndAnswersTheNewVersion()
    {
        await SeedAsync();
        var token = await VersionOfAsync("product");

        var change = (await _context.CallAsync(Designer(), "edit_template", new
        {
            store_id = StoreA,
            template_key = "product",
            version_token = token,
            operations = new[] { new { op = "move_section", section_id = "reviews", position = 0 } },
        })).EnsureSucceeded().Read<ThemeFileChange>();

        Assert.Equal(["reviews", "main"], change.Sections.Select(x => x.Id));
        Assert.NotEqual(token, change.VersionTokens["default/templates/product.json"]);
        Assert.Contains("\"reviews\"", _context.ReadThemeFile(StoreA, "templates/product.json", draft: true), StringComparison.Ordinal);
        Assert.Single(_context.SavedVersions.Records);
    }

    [Theory]
    [InlineData("remove_section", "removed")]
    [InlineData("hide_section", "hidden")]
    public async Task TheMainSection_CannotBeRemovedOrHidden(string op, string verb)
    {
        await SeedAsync();

        var result = await _context.CallAsync(Designer(), "edit_template", new
        {
            store_id = StoreA,
            template_key = "product",
            version_token = await VersionOfAsync("product"),
            operations = new[] { new { op, section_id = "main" } },
        });

        Assert.Equal(McpToolCallOutcome.Failed, result.Outcome);
        Assert.Contains($"main section 'product-info' cannot be {verb}", result.Error, StringComparison.Ordinal);
        Assert.Null(_context.ReadThemeFile(StoreA, "templates/product.json", draft: true));
    }

    [Fact]
    public async Task ASectionTheTemplateDoesNotTake_IsAnsweredAsAnErrorOfTheDryRun()
    {
        await SeedAsync();
        await new SchemaCatalogService(_context.ThemeStorage).SaveAsync(StoreA,
            """
            {
              "hash": "product-sections",
              "templates": { "product": { "type": "themes", "previewMessage": { "templateKey": "product" }, "sections": [ "product-info", "product-reviews" ] } },
              "sections": { "product-info": {}, "product-reviews": {}, "announcement-bar": {} }
            }
            """, TestContext.Current.CancellationToken);

        var result = await _context.CallAsync(Designer(), "edit_template", new
        {
            store_id = StoreA,
            template_key = "product",
            version_token = await VersionOfAsync("product"),
            operations = new[] { new { op = "add_section", type = "announcement-bar" } },
            dryRun = true,
        });

        var change = result.EnsureSucceeded().Read<ThemeFileChange>();
        Assert.Contains(change.Errors, x => x.Contains("a product template cannot hold", StringComparison.Ordinal) && x.Contains("'announcement-bar'", StringComparison.Ordinal));
        Assert.Null(change.NextStep);
    }

    [Fact]
    public async Task ACustomSectionTypeTheThemeDoesNotHold_IsAnErrorOfTheDryRun_AsTheSaveRefusesIt()
    {
        await SeedAsync();
        var token = await VersionOfAsync("product");
        object Edit(bool dryRun) => new
        {
            store_id = StoreA,
            template_key = "product",
            version_token = token,
            operations = new[] { new { op = "add_section", type = "custom-stats" } },
            dryRun,
        };

        var preview = (await _context.CallAsync(Designer(), "edit_template", Edit(dryRun: true))).EnsureSucceeded().Read<ThemeFileChange>();
        var save = await _context.CallAsync(Designer(), "edit_template", Edit(dryRun: false));

        Assert.Contains(preview.Errors, x => x.Contains("has a type the storefront does not have, 'custom-stats'", StringComparison.Ordinal));
        Assert.Null(preview.NextStep);
        Assert.Equal(McpToolCallOutcome.Failed, save.Outcome);
        Assert.Contains("has a type the storefront does not have, 'custom-stats'", save.Error, StringComparison.Ordinal);
        Assert.Null(_context.ReadThemeFile(StoreA, "templates/product.json", draft: true));
    }

    [Fact]
    public async Task ACustomSectionTypeTheThemeHoldsAsADraft_IsPlacedWithoutAWarning_SinceTheThemePublishesThemTogether()
    {
        await SeedAsync();
        _context.SeedThemeFile(StoreA, "custom-sections/custom-stats.json", StatsSectionType, draft: true);

        var change = (await _context.CallAsync(Designer(), "edit_template", new
        {
            store_id = StoreA,
            template_key = "product",
            version_token = await VersionOfAsync("product"),
            operations = new[] { new { op = "add_section", type = "custom-stats" } },
        })).EnsureSucceeded().Read<ThemeFileChange>();

        Assert.Null(change.Errors);
        Assert.DoesNotContain(change.Warnings, x => x.Contains("custom-stats", StringComparison.Ordinal));
        Assert.Contains("custom-stats", _context.ReadThemeFile(StoreA, "templates/product.json", draft: true), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AStaleVersion_IsRefused()
    {
        await SeedAsync();

        var result = await _context.CallAsync(Designer(), "edit_template", new
        {
            store_id = StoreA,
            template_key = "product",
            version_token = "old",
            operations = new[] { new { op = "hide_section", section_id = "reviews" } },
        });

        Assert.Equal(McpToolCallOutcome.Failed, result.Outcome);
        Assert.Contains("search_templates", result.Error, StringComparison.Ordinal);
        Assert.Contains($"It is now at version_token '{await VersionOfAsync("product")}'", result.Error, StringComparison.Ordinal);
        Assert.Contains("read them again and check them", result.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ATemplate_CannotHoldASharedComponent()
    {
        await SeedAsync();

        var result = await _context.CallAsync(Designer(), "edit_template", new
        {
            store_id = StoreA,
            template_key = "product",
            version_token = await VersionOfAsync("product"),
            operations = new[] { new { op = "place_shared_component", shared_component_id = "c1" } },
        });

        Assert.Equal(McpToolCallOutcome.Failed, result.Outcome);
        Assert.Contains("pages only", result.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ALayout_IsForPageTemplatesOnly()
    {
        await SeedAsync();

        var result = await _context.CallAsync(Designer(), "edit_template", new
        {
            store_id = StoreA,
            template_key = "product",
            version_token = await VersionOfAsync("product"),
            layout = "blank",
        });

        Assert.Equal(McpToolCallOutcome.Failed, result.Outcome);
        Assert.Contains("page templates only", result.Error, StringComparison.Ordinal);
    }

    [Fact]
    public void TheDelete_NeedsBuilderUpdateAndTemplates()
    {
        var tool = _context.Harness.GetTool("delete_template");

        Assert.True(_context.Harness.IsVisible(tool, Designer()));
        Assert.False(_context.Harness.IsVisible(tool, McpTestUser.Create("editor").WithPermissions(Permissions.Read, Permissions.Update)));
        Assert.False(_context.Harness.IsVisible(tool, McpTestUser.Create("templates").WithPermissions(Permissions.Read, Permissions.Templates)));
    }

    [Fact]
    public async Task TheDeleteDryRun_ListsTheRulesThatNameTheTemplate_WithoutAskingOrDeleting()
    {
        await SeedAsync();
        var before = _context.ReadThemeFile(StoreA, "templates/product.bicycles.json", draft: true);

        var result = await _context.CallAsync(Designer(), "delete_template", new { store_id = StoreA, template_key = "product.bicycles", dryRun = true });

        var change = result.EnsureSucceeded().Read<ThemeFileChange>();
        Assert.False(result.AskedForConfirmation);
        Assert.True(change.DryRun);
        Assert.Equal(["product rule 'bikes' (number 1)"], change.Errors);
        Assert.Contains(change.Warnings, x => x.Contains("never published", StringComparison.Ordinal));
        Assert.Equal(before, _context.ReadThemeFile(StoreA, "templates/product.bicycles.json", draft: true));
    }

    [Fact]
    public async Task TheDeleteDryRun_OfATemplateTheStorefrontHasBuiltIn_WarnsOfTheRulesThatNameIt_AndRefusesNothing()
    {
        await SeedAsync();
        _context.SeedThemeFile(StoreA, "templates/product.b2c.json", ProductTemplate);
        _context.SeedThemeFile(StoreA, "config/template_rules.json", """{ "product": [ { "id": "b2c", "template": "product.b2c" } ] }""", draft: true);

        var result = await _context.CallAsync(Designer(), "delete_template", new { store_id = StoreA, template_key = "product.b2c", dryRun = true });

        var change = result.EnsureSucceeded().Read<ThemeFileChange>();
        Assert.Null(change.Errors);
        Assert.Contains("product rule 'b2c' (number 1) gets the storefront's own 'product.b2c' after publish_theme, without this theme's changes to it.", change.Warnings);
    }

    [Fact]
    public async Task TheDeleteDryRun_WarnsThatThePublishedTemplatesUnpublishedChangesAreLost()
    {
        await SeedAsync();
        _context.SeedThemeFile(StoreA, "templates/product.video.json", ProductTemplate);
        _context.SeedThemeFile(StoreA, "templates/product.video.json", ProductTemplate, draft: true);

        var result = await _context.CallAsync(Designer(), "delete_template", new { store_id = StoreA, template_key = "product.video", dryRun = true });

        var change = result.EnsureSucceeded().Read<ThemeFileChange>();
        Assert.Contains(change.Warnings, x => x.Contains("changes that are not published", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ATemplateInUse_IsNotDeleted()
    {
        await SeedAsync();

        var result = await _context.CallAsync(Designer(), "delete_template",
            new { store_id = StoreA, template_key = "product.bicycles", version_token = await VersionOfAsync("product.bicycles") });

        Assert.Equal(McpToolCallOutcome.Failed, result.Outcome);
        Assert.Contains("is in use", result.Error, StringComparison.Ordinal);
        Assert.Contains("product rule 'bikes'", result.Error, StringComparison.Ordinal);
        Assert.Equal(ProductTemplate, _context.ReadThemeFile(StoreA, "templates/product.bicycles.json", draft: true));
    }

    [Fact]
    public async Task AnUnusedPublishedTemplate_IsDeletedInTheDraftOnceConfirmed_AndTheLiveSiteKeepsIt()
    {
        await SeedAsync();
        _context.SeedThemeFile(StoreA, "templates/product.video.json", ProductTemplate);

        var result = await _context.CallAsync(Designer(), "delete_template",
            new { store_id = StoreA, template_key = "product.video", version_token = await VersionOfAsync("product.video") });

        var change = result.EnsureSucceeded().Read<ThemeFileChange>();
        Assert.True(result.AskedForConfirmation);
        Assert.Contains("publish_theme", change.NextStep, StringComparison.Ordinal);
        Assert.Equal(ProductTemplate, _context.ReadThemeFile(StoreA, "templates/product.video.json"));
        Assert.True(ThemeTemplateDeletion.IsTombstone(_context.ReadThemeFile(StoreA, "templates/product.video.json", draft: true)));

        var search = (await _context.CallAsync(Reader(), "search_templates", new { store_id = StoreA, template_key = "product.video" })).EnsureSucceeded().Read<TemplateSearch>();
        Assert.True(search.Items.Single().Deleted);
        Assert.Contains("deletes template 'product.video'", search.Template.Note, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ADeleteWithoutTheVersionToken_IsRefused_AndDeletesNothing()
    {
        await SeedAsync();
        _context.SeedThemeFile(StoreA, "templates/product.video.json", ProductTemplate);

        var result = await _context.CallAsync(Designer(), "delete_template", new { store_id = StoreA, template_key = "product.video" });

        Assert.Equal(McpToolCallOutcome.Failed, result.Outcome);
        Assert.Contains("pass version_token", result.Error, StringComparison.Ordinal);
        Assert.Null(_context.ReadThemeFile(StoreA, "templates/product.video.json", draft: true));
    }

    [Fact]
    public async Task ADeleteAtAnOlderVersion_IsAnErrorOfTheDryRun_AndIsRefused()
    {
        await SeedAsync();
        _context.SeedThemeFile(StoreA, "templates/product.video.json", ProductTemplate);
        var read = await VersionOfAsync("product.video");
        const string edited = """{ "settings": {}, "content": [ { "id": "main", "type": "product-info" } ] }""";
        _context.SeedThemeFile(StoreA, "templates/product.video.json", edited, draft: true);

        var review = await _context.CallAsync(Designer(), "delete_template", new { store_id = StoreA, template_key = "product.video", version_token = read, dryRun = true });
        var result = await _context.CallAsync(Designer(), "delete_template", new { store_id = StoreA, template_key = "product.video", version_token = read });

        Assert.Contains(review.EnsureSucceeded().Read<ThemeFileChange>().Errors, x => x.Contains("changed since you read it", StringComparison.Ordinal));
        Assert.Equal(McpToolCallOutcome.Failed, result.Outcome);
        Assert.Contains("changed since you read it", result.Error, StringComparison.Ordinal);
        Assert.Equal(edited, _context.ReadThemeFile(StoreA, "templates/product.video.json", draft: true));
    }

    [Fact]
    public async Task ADeletedTemplate_IsBroughtBackByDiscardDraft_AtTheVersionsItsDryRunAnswers()
    {
        await SeedAsync();
        _context.SeedThemeFile(StoreA, "templates/product.video.json", ProductTemplate);
        (await _context.CallAsync(Designer(), "delete_template",
            new { store_id = StoreA, template_key = "product.video", version_token = await VersionOfAsync("product.video") })).EnsureSucceeded();
        var discard = new Dictionary<string, object> { ["kind"] = "theme_file", ["store_id"] = StoreA, ["theme_file"] = "default/templates/product.video.json" };

        var result = await _context.CallAsync(Designer(), "discard_draft", await _context.ReviewAsync(Designer(), "discard_draft", discard));

        Assert.False(result.EnsureSucceeded().Read<SiteBuilderChange>().DryRun);
        Assert.Null(_context.ReadThemeFile(StoreA, "templates/product.video.json", draft: true));
        var search = (await _context.CallAsync(Reader(), "search_templates", new { store_id = StoreA, template_key = "product.video" })).EnsureSucceeded().Read<TemplateSearch>();
        Assert.Null(search.Items.Single().Deleted);
    }

    [Fact]
    public async Task ADeclinedDelete_DeletesNothing()
    {
        await SeedAsync();
        _context.SeedThemeFile(StoreA, "templates/product.video.json", ProductTemplate);

        var dryRun = (await _context.CallAsync(Designer(), "delete_template", new { store_id = StoreA, template_key = "product.video", dryRun = true }))
            .EnsureSucceeded().Read<ThemeFileChange>();

        var result = await _context.CallAsync(Designer(), "delete_template",
            new { store_id = StoreA, template_key = "product.video", version_token = Assert.Single(dryRun.VersionTokens).Value },
            new McpToolCallOptions { DeclineConfirmation = true });

        Assert.Equal(McpToolCallOutcome.Declined, result.Outcome);
        Assert.Null(_context.ReadThemeFile(StoreA, "templates/product.video.json", draft: true));
    }

    [Theory]
    [InlineData("product")]
    [InlineData("category")]
    [InlineData("page")]
    public async Task ADefaultTemplate_CannotBeDeleted(string key)
    {
        await SeedAsync();

        var result = await _context.CallAsync(Designer(), "delete_template", new { store_id = StoreA, template_key = key, dryRun = true });

        Assert.Equal(McpToolCallOutcome.Failed, result.Outcome);
        Assert.Contains("Only an alternate template", result.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AKeyThatIsNoTemplateKey_IsRefusedAsSuch()
    {
        await SeedAsync();

        var result = await _context.CallAsync(Designer(), "delete_template", new { store_id = StoreA, template_key = "Product.Video", dryRun = true });

        Assert.Equal(McpToolCallOutcome.Failed, result.Outcome);
        Assert.Contains("template_key must be a template key", result.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ADeletedTemplate_IsCreatedAgainByAnEditWithCopyOf()
    {
        await SeedAsync();
        _context.SeedThemeFile(StoreA, "templates/product.video.json", ProductTemplate);
        _context.SeedThemeFile(StoreA, "templates/product.video.json", ThemeTemplateDeletion.Tombstone, draft: true);

        var edit = await _context.CallAsync(Designer(), "edit_template", new { store_id = StoreA, template_key = "product.video", copy_of = "product" });

        Assert.Equal("create_template", edit.EnsureSucceeded().Read<ThemeFileChange>().Action);
        var search = (await _context.CallAsync(Reader(), "search_templates", new { store_id = StoreA })).EnsureSucceeded().Read<TemplateSearch>();
        Assert.Null(search.Items.Single(x => x.Key == "product.video").Deleted);
    }

    private async Task<string> VersionOfAsync(string key) =>
        (await _context.CallAsync(Reader(), "search_templates", new { store_id = StoreA, template_key = key })).EnsureSucceeded().Read<TemplateSearch>().Template.VersionToken;
}
