using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using VirtoCommerce.MCP.Testing;
using VirtoCommerce.SiteBuilder.Data.Theme;
using VirtoCommerce.SiteBuilder.MCP.Services;
using Xunit;
using static VirtoCommerce.SiteBuilder.Tests.Mcp.McpTestContext;
using Permissions = VirtoCommerce.SiteBuilder.Core.ModuleConstants.Security.Permissions;

namespace VirtoCommerce.SiteBuilder.Tests.Mcp;

public sealed class ThemeDraftToolsTests : IAsyncDisposable
{
    private const string Tool = "edit_theme_draft";
    private const string Header = """{ "type": "header", "name": "Header", "content": [ { "id": "top", "type": "site-header" } ] }""";

    private readonly McpTestContext _context = new();

    public ThemeDraftToolsTests()
    {
        _context.UsePageStore();
    }

    public ValueTask DisposeAsync() => _context.DisposeAsync();

    private static McpTestUser Designer() => McpTestUser.Create("designer").WithPermissions(Permissions.Read, Permissions.Update, Permissions.Theme);

    private static McpTestUser StoreADesigner() =>
        McpTestUser.Create("store-a-designer").WithScopedPermission(Permissions.Read, StoreScope, StoreA).WithPermissions(Permissions.Update, Permissions.Theme);

    [Fact]
    public void TheTool_NeedsBuilderUpdateAndTheme()
    {
        var tool = _context.Harness.GetTool(Tool);

        Assert.True(_context.Harness.IsVisible(tool, Designer()));
        Assert.False(_context.Harness.IsVisible(tool, McpTestUser.Create("editor").WithPermissions(Permissions.Read, Permissions.Update)));
        Assert.False(_context.Harness.IsVisible(tool, McpTestUser.Create("templates").WithPermissions(Permissions.Read, Permissions.Update, Permissions.Templates)));
    }

    [Fact]
    public async Task TheHeader_IsReadAndEditedWithTheSectionOperations()
    {
        await _context.SeedThemeAsync(StoreA);
        _context.SeedThemeFile(StoreA, "sections/header-group.json", Header);

        var read = (await _context.CallAsync(Designer(), Tool, new { store_id = StoreA, part = "header", dryRun = true })).EnsureSucceeded().Read<ThemeFileChange>();
        var change = (await _context.CallAsync(Designer(), Tool, new
        {
            store_id = StoreA,
            part = "header",
            version_token = read.VersionTokens["default/sections/header-group.json"],
            operations = new[] { new { op = "add_section", type = "announcement-bar", settings = new { text = "Free shipping" }, position = 0 } },
        })).EnsureSucceeded().Read<ThemeFileChange>();

        Assert.Equal(["top"], read.Sections.Select(x => x.Id));
        Assert.Equal(["announcement-bar", "site-header"], change.Sections.Select(x => x.Type));
        var saved = JsonNode.Parse(_context.ReadThemeFile(StoreA, "sections/header-group.json", draft: true)!)!.AsObject();
        Assert.Equal(["type", "name", "content"], saved.Select(x => x.Key));
    }

    [Fact]
    public async Task ASectionAddedToTheHeader_HoldsTheDefaultBlocksOfItsSchema()
    {
        await _context.SeedThemeAsync(StoreA);
        await new SchemaCatalogService(_context.ThemeStorage).SaveAsync(StoreA, """
            {
              "sections": {
                "site-header": {},
                "announcement-bar": { "blocks": ["announcement"], "default": { "blocks": [ { "type": "announcement" } ] } }
              },
              "blocks": { "announcement": { "settings": [ { "id": "text", "type": "string", "translatable": true, "default": "Announce something here" } ] } }
            }
            """, TestContext.Current.CancellationToken);
        _context.SeedThemeFile(StoreA, "sections/header-group.json", Header);
        var read = (await _context.CallAsync(Designer(), Tool, new { store_id = StoreA, part = "header", dryRun = true })).EnsureSucceeded().Read<ThemeFileChange>();

        var change = (await _context.CallAsync(Designer(), Tool, new
        {
            store_id = StoreA,
            part = "header",
            version_token = read.VersionTokens["default/sections/header-group.json"],
            operations = new[] { new { op = "add_section", type = "announcement-bar", position = 0 } },
        })).EnsureSucceeded().Read<ThemeFileChange>();

        Assert.Equal(1, change.Sections[0].BlockCount);
        var saved = JsonNode.Parse(_context.ReadThemeFile(StoreA, "sections/header-group.json", draft: true)!)!;
        Assert.Equal("Announce something here", saved["content"]![0]!["blocks"]![0]!["text"]!.GetValue<string>());
    }

    [Fact]
    public async Task TheBrand_StartsFromTheLogosOfTheSettings_WhenTheThemeHasNoBrandFile()
    {
        await _context.SeedThemeAsync(StoreA);
        _context.SeedThemeFile(StoreA, "config/settings_data.json", """{ "current": { "logo_image": "/logo.svg", "favicon_image": "/favicon.ico" } }""");

        var change = (await _context.CallAsync(Designer(), Tool, new { store_id = StoreA, part = "brand", favicon_url = "/new.ico" })).EnsureSucceeded().Read<ThemeFileChange>();

        var saved = JsonNode.Parse(_context.ReadThemeFile(StoreA, "config/brand.json", draft: true)!)!;
        Assert.Equal(("/logo.svg", "/new.ico"), (saved["logoUrl"]!.GetValue<string>(), saved["faviconUrl"]!.GetValue<string>()));
        Assert.Contains(change.Changes, x => x.Field == "faviconUrl" && x.To?.ToString() == "/new.ico");
    }

    private const string StyleTokens = """{ "vc_base_font_family": { "type": "font", "level": "basic" }, "vc_radius": { "type": "length", "level": "basic" } }""";
    private const string StylesFile = "config/styles.json";

    private static readonly object Roboto = new { source = "google", family = "Roboto", weights = new[] { 400, 700 } };

    [Fact]
    public async Task TheStyles_AreSavedAsADraft_AndReadBack()
    {
        await _context.SeedThemeAsync(StoreA, styleTokens: StyleTokens);

        var change = (await _context.CallAsync(Designer(), Tool, new
        {
            store_id = StoreA,
            part = "styles",
            fonts = new[] { Roboto },
            style_tokens = new Dictionary<string, string> { ["vc_base_font_family"] = "Roboto", ["vc_radius"] = "4px" },
            shadow = "none",
        })).EnsureSucceeded().Read<ThemeFileChange>();

        var expected = JsonNode.Parse("""
            { "fonts": [ { "source": "google", "family": "Roboto", "weights": [400, 700] } ], "tokens": { "vc_base_font_family": "Roboto", "vc_radius": "4px" }, "shadow": "none" }
            """);
        Assert.False(change.DryRun);
        Assert.True(JsonNode.DeepEquals(expected, JsonNode.Parse(_context.ReadThemeFile(StoreA, StylesFile, draft: true)!)));
        Assert.Null(_context.ReadThemeFile(StoreA, StylesFile));

        var read = (await _context.CallAsync(Designer(), Tool, new { store_id = StoreA, part = "styles", dryRun = true })).EnsureSucceeded().Read<ThemeFileChange>();

        Assert.True(read.DryRun);
        Assert.True(JsonNode.DeepEquals(expected, read.Values));
        Assert.True(read.VersionTokens.ContainsKey($"default/{StylesFile}"));
    }

    [Fact]
    public async Task ReadingTheStyles_ListsTheTokensTheStorefrontTakes_WithTheirTypeAndLevel_AndAnEditDoesNot()
    {
        await _context.SeedThemeAsync(StoreA, styleTokens: StyleTokens);

        var read = (await _context.CallAsync(Designer(), Tool, new { store_id = StoreA, part = "styles", dryRun = true })).EnsureSucceeded().Read<ThemeFileChange>();
        var edit = (await _context.CallAsync(Designer(), Tool, new { store_id = StoreA, part = "styles", shadow = "none", dryRun = true })).EnsureSucceeded().Read<ThemeFileChange>();

        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(StyleTokens), read.StyleTokens));
        Assert.Null(edit.StyleTokens);
    }

    [Fact]
    public async Task AStylesEdit_ChangesWhatItNames_AndNullOrAnEmptyTextRemoves()
    {
        await _context.SeedThemeAsync(StoreA, styleTokens: StyleTokens);
        _context.SeedThemeFile(StoreA, StylesFile, """{ "fonts": [ { "source": "google", "family": "Roboto" } ], "tokens": { "vc_radius": "4px", "vc_base_font_family": "Roboto" }, "shadow": "none" }""");

        (await _context.CallAsync(Designer(), Tool, new
        {
            store_id = StoreA,
            part = "styles",
            style_tokens = new Dictionary<string, string> { ["vc_radius"] = null },
            shadow = "",
        })).EnsureSucceeded();

        Assert.True(JsonNode.DeepEquals(
            JsonNode.Parse("""{ "fonts": [ { "source": "google", "family": "Roboto" } ], "tokens": { "vc_base_font_family": "Roboto" } }"""),
            JsonNode.Parse(_context.ReadThemeFile(StoreA, StylesFile, draft: true)!)));
    }

    [Fact]
    public async Task AStylesDryRun_ShowsTheChanges_AndWritesNothing()
    {
        await _context.SeedThemeAsync(StoreA, styleTokens: StyleTokens);
        var before = _context.Blobs.Files.ToDictionary(x => x.Key, x => x.Value);

        var change = (await _context.CallAsync(Designer(), Tool, new
        {
            store_id = StoreA,
            part = "styles",
            style_tokens = new Dictionary<string, string> { ["vc_radius"] = "4px" },
            dryRun = true,
        })).EnsureSucceeded().Read<ThemeFileChange>();

        Assert.True(change.DryRun);
        Assert.NotEmpty(change.Changes);
        Assert.Equal(before, _context.Blobs.Files);
    }

    [Theory]
    [InlineData("vc_radius", "65px", "'vc_radius' must be 0, or up to 64px or 4rem")]
    [InlineData("vc_base_font_family", "Roboto", "names the font 'Roboto'")]
    [InlineData("vc_other", "4px", "is not a style token the storefront has")]
    public async Task AnInvalidStyle_IsRefusedWithTheRule_AndNothingIsSaved(string token, string value, string reason)
    {
        await _context.SeedThemeAsync(StoreA, styleTokens: StyleTokens);

        var result = await _context.CallAsync(Designer(), Tool, new { store_id = StoreA, part = "styles", style_tokens = new Dictionary<string, string> { [token] = value } });

        Assert.Equal(McpToolCallOutcome.Failed, result.Outcome);
        Assert.Contains(reason, result.Error, StringComparison.Ordinal);
        Assert.Null(_context.ReadThemeFile(StoreA, StylesFile, draft: true));
    }

    [Fact]
    public async Task AStorefrontWithoutStyleTokens_IsNamedInTheRefusal_ButReadingWorks()
    {
        await _context.SeedThemeAsync(StoreA);

        var edit = await _context.CallAsync(Designer(), Tool, new { store_id = StoreA, part = "styles", shadow = "none" });
        var read = await _context.CallAsync(Designer(), Tool, new { store_id = StoreA, part = "styles", dryRun = true });

        Assert.Equal(McpToolCallOutcome.Failed, edit.Outcome);
        Assert.Contains("storefront", edit.Error, StringComparison.Ordinal);
        Assert.Null(_context.ReadThemeFile(StoreA, StylesFile, draft: true));
        read.EnsureSucceeded();
    }

    [Fact]
    public async Task TheStyles_AreRefusedWithAnOldVersionToken_AndTheirArgumentsWithAnotherPart()
    {
        await _context.SeedThemeAsync(StoreA, styleTokens: StyleTokens);

        var old = await _context.CallAsync(Designer(), Tool, new { store_id = StoreA, part = "styles", version_token = "\"old\"", shadow = "none" });
        var misplaced = await _context.CallAsync(Designer(), Tool, new { store_id = StoreA, part = "palette", shadow = "none" });

        Assert.Equal(McpToolCallOutcome.Failed, old.Outcome);
        Assert.Contains("changed since you read it", old.Error, StringComparison.Ordinal);
        Assert.Equal(McpToolCallOutcome.Failed, misplaced.Outcome);
        Assert.Contains("do not apply to part 'palette'", misplaced.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task APaletteDryRun_ShowsTheFailingPairs_AndWritesNothing()
    {
        await _context.SeedThemeAsync(StoreA);
        var before = _context.Blobs.Files.ToDictionary(x => x.Key, x => x.Value);

        var change = (await _context.CallAsync(Designer(), Tool, new
        {
            store_id = StoreA,
            part = "palette",
            // #777777 on white is 4.47:1, short of the 4.5:1 body text needs
            light_colors = new Dictionary<string, string> { ["color_neutral_950"] = "#777777", ["color_neutral_50"] = "#ffffff" },
            dryRun = true,
        })).EnsureSucceeded().Read<ThemeFileChange>();

        Assert.True(change.DryRun);
        var failure = Assert.Single(change.ContrastFailures, x => x.Pair == "body-text");
        Assert.Equal((4.47, "#777777"), (failure.Ratio, failure.TextColor));
        Assert.Contains(change.Warnings, x => x.Contains("'body-text' has a contrast of 4.47:1", StringComparison.Ordinal) && x.Contains("cannot be published", StringComparison.Ordinal));
        Assert.Equal(before, _context.Blobs.Files);
    }

    [Fact]
    public async Task APaletteGenerated_FromABrandColor_WritesTheLightAndDarkDrafts()
    {
        await _context.SeedThemeAsync(StoreA);

        var change = (await _context.CallAsync(Designer(), Tool, new { store_id = StoreA, part = "palette", primary_color = "#0A5F38" })).EnsureSucceeded().Read<ThemeFileChange>();

        Assert.False(change.DryRun);
        Assert.Empty(change.ContrastFailures);
        Assert.Equal(StorefrontPaletteTokens.Light.Order(), JsonNode.Parse(_context.ReadThemeFile(StoreA, "config/palette.json", draft: true)!)!.AsObject().Select(x => x.Key).Order());
        Assert.NotNull(_context.ReadThemeFile(StoreA, "config/palette.dark.json", draft: true));
    }

    [Fact]
    public async Task ThePalette_TakesTheVersionTokenOfTheDarkPalette()
    {
        await _context.SeedThemeAsync(StoreA);
        var read = (await _context.CallAsync(Designer(), Tool, new { store_id = StoreA, part = "palette", dryRun = true })).EnsureSucceeded().Read<ThemeFileChange>();

        var result = await _context.CallAsync(Designer(), Tool, new
        {
            store_id = StoreA,
            part = "palette",
            version_token = read.VersionTokens["default/config/palette.dark.json"],
            dark_colors = new Dictionary<string, string> { ["color_primary_500"] = "#0a5f38" },
        });

        result.EnsureSucceeded();
        Assert.Contains("#0a5f38", _context.ReadThemeFile(StoreA, "config/palette.dark.json", draft: true), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnEditOfOnePalette_DoesNotWriteTheOther_WhenTheThemeHasNone()
    {
        await _context.SeedThemeAsync(StoreA);

        (await _context.CallAsync(Designer(), Tool, new
        {
            store_id = StoreA,
            part = "palette",
            dark_colors = new Dictionary<string, string> { ["color_primary_500"] = "#0a5f38" },
        })).EnsureSucceeded();

        Assert.NotNull(_context.ReadThemeFile(StoreA, "config/palette.dark.json", draft: true));
        Assert.Null(_context.ReadThemeFile(StoreA, "config/palette.json", draft: true));
    }

    [Fact]
    public async Task AUserOfStoreA_CannotEditTheThemeOfStoreB()
    {
        await _context.SeedThemeAsync(StoreB);

        var result = await _context.CallAsync(StoreADesigner(), Tool, new { store_id = StoreB, part = "brand", logo_url = "/logo.svg" });

        Assert.Equal(McpToolCallOutcome.Forbidden, result.Outcome);
        Assert.Null(_context.ReadThemeFile(StoreB, "config/brand.json", draft: true));
    }

    [Fact]
    public async Task AnArgumentOfAnotherPart_IsRefused()
    {
        await _context.SeedThemeAsync(StoreA);

        var result = await _context.CallAsync(Designer(), Tool, new { store_id = StoreA, part = "brand", primary_color = "#0a5f38" });

        Assert.Equal(McpToolCallOutcome.Failed, result.Outcome);
        Assert.Contains("do not apply to part 'brand'", result.Error, StringComparison.Ordinal);
    }
}
