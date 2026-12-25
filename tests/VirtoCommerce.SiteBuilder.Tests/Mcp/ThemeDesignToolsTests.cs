using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using VirtoCommerce.MCP.Core.Models;
using VirtoCommerce.MCP.Testing;
using VirtoCommerce.SiteBuilder.MCP.Tools;
using Xunit;
using static VirtoCommerce.SiteBuilder.Tests.Mcp.McpTestContext;
using Permissions = VirtoCommerce.SiteBuilder.Core.ModuleConstants.Security.Permissions;

namespace VirtoCommerce.SiteBuilder.Tests.Mcp;

public sealed class ThemeDesignToolsTests : IAsyncDisposable
{
    private const string Tool = "edit_theme_design";

    private static readonly Dictionary<string, string> Sources = new(StringComparer.Ordinal)
    {
        ["assets/presets/sb-acme.json"] = """{ "primary": "#112233" }""",
        ["assets/presets/sb-acme.dark.json"] = """{ "primary": "#445566" }""",
        ["designs/sb-acme/index.scss"] = """html[data-design="sb-acme"] { color: red; }""",
    };

    // soft is the second one: the example to start from is its, not the first design's
    private const string CatalogWithDesigns = """
        {
          "sections": {},
          "theme": {
            "frontendVersion": "2.40.0",
            "designs": ["classic", "soft"],
            "layers": ["base", "blocks"],
            "blocks": { "button": { "tokens": ["--radius"] } },
            "examples": {
              "classic": {
                "assets/presets/sb-example.json": "{ \"primary\": \"#112233\" }",
                "assets/presets/sb-example.dark.json": "{ \"primary\": \"#445566\" }",
                "designs/sb-example/index.scss": "/* classic */"
              },
              "soft": {
                "assets/presets/sb-example.json": "{ \"primary\": \"#112233\" }",
                "assets/presets/sb-example.dark.json": "{ \"primary\": \"#445566\" }",
                "designs/sb-example/index.scss": "/* soft */"
              }
            }
          }
        }
        """;

    private readonly McpTestContext _context = new();

    public ValueTask DisposeAsync() => _context.DisposeAsync();

    private static McpTestUser Designer() => McpTestUser.Create("designer").WithPermissions(Permissions.Read, Permissions.Update, Permissions.Theme);

    [Fact]
    public async Task EditThemeDesign_EmptyFiles_IsRefusedAndNamesDeleteDesign()
    {
        var hash = await SaveDesignAsync();

        var result = await _context.CallAsync(Designer(), Tool, new { store_id = StoreA, base_hash = hash, files = new Dictionary<string, string>() });

        Assert.NotNull(result.Error);
        Assert.Contains("delete_design", result.Error, StringComparison.Ordinal);
        Assert.Equal(Sources, (await ReadDesignAsync()).Files);
    }

    [Fact]
    public async Task EditThemeDesign_TitleAlone_RenamesTheDesignAndKeepsItsFiles()
    {
        var hash = await SaveDesignAsync();

        (await _context.CallAsync(Designer(), Tool, new { store_id = StoreA, base_hash = hash, title = "Acme spring" })).EnsureSucceeded();

        var read = await ReadDesignAsync();
        Assert.Equal("Acme spring", read.Title);
        Assert.Equal(Sources, read.Files);
    }

    [Fact]
    public async Task EditThemeDesign_DeleteDesignWithTitle_IsRefused()
    {
        var hash = await SaveDesignAsync();

        var result = await _context.CallAsync(Designer(), Tool, new { store_id = StoreA, base_hash = hash, title = "Acme spring", delete_design = true });

        Assert.NotNull(result.Error);
        Assert.False((await ReadDesignAsync()).Deleted);
    }

    [Fact]
    public async Task EditThemeDesign_DeleteDesignWithFiles_IsRefused()
    {
        var hash = await SaveDesignAsync();

        var result = await _context.CallAsync(Designer(), Tool, new { store_id = StoreA, base_hash = hash, files = Sources, delete_design = true });

        Assert.NotNull(result.Error);
        Assert.Equal(Sources, (await ReadDesignAsync()).Files);
    }

    [Fact]
    public async Task EditThemeDesign_DeleteDesignDryRun_ReportsTheFilesAndDeletesNothing()
    {
        var hash = await SaveDesignAsync();

        var change = (await _context.CallAsync(Designer(), Tool, new { store_id = StoreA, base_hash = hash, delete_design = true, dryRun = true }))
            .EnsureSucceeded().Read<ThemeDesignChange>();

        Assert.Null(change.Errors);
        Assert.Equal(Sources.Keys.Order(StringComparer.Ordinal), change.Changes.Select(x => x.Field));
        Assert.All(change.Changes, x => Assert.Null(x.To));
        Assert.Contains("to delete the design", change.NextStep, StringComparison.Ordinal);
        Assert.Equal(Sources, (await ReadDesignAsync()).Files);
    }

    [Fact]
    public async Task EditThemeDesign_DeleteDesign_DeletesItUntilItIsRestored()
    {
        var hash = await SaveDesignAsync();

        (await _context.CallAsync(Designer(), Tool, new { store_id = StoreA, base_hash = hash, delete_design = true })).EnsureSucceeded();

        Assert.True((await ReadDesignAsync("sb-acme")).Deleted);
        (await _context.CallAsync(Designer(), "restore_theme_design", new { store_id = StoreA, theme = "sb-acme" })).EnsureSucceeded();
        var restored = await ReadDesignAsync("sb-acme");
        Assert.False(restored.Deleted);
        Assert.Equal(Sources, restored.Files);
    }

    [Fact]
    public async Task EditThemeDesign_DeleteOfAMissingDesign_SaysThereIsNone()
    {
        await SaveDesignAsync();

        var result = await _context.CallAsync(Designer(), Tool, new { store_id = StoreA, theme = "sb-none", base_hash = "", delete_design = true });
        var change = (await _context.CallAsync(Designer(), Tool, new { store_id = StoreA, theme = "sb-none", base_hash = "", delete_design = true, dryRun = true }))
            .EnsureSucceeded().Read<ThemeDesignChange>();

        Assert.Contains("has no design \"sb-none\"", result.Error, StringComparison.Ordinal);
        Assert.Contains("has no design \"sb-none\"", Assert.Single(change.Errors), StringComparison.Ordinal);
    }

    [Fact]
    public async Task EditThemeDesign_DeleteOfADeletedDesign_SaysItChangesNothing()
    {
        var hash = await SaveDesignAsync();
        (await _context.CallAsync(Designer(), Tool, new { store_id = StoreA, base_hash = hash, delete_design = true })).EnsureSucceeded();

        foreach (var dryRun in new[] { true, false })
        {
            var change = (await _context.CallAsync(Designer(), Tool, new { store_id = StoreA, theme = "sb-acme", base_hash = hash, delete_design = true, dryRun }))
                .EnsureSucceeded().Read<ThemeDesignChange>();

            Assert.Empty(change.Changes ?? []);
            Assert.Contains("The call changes nothing: the design is deleted already.", change.Warnings);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RestoreThemeDesign_DesignNotDeleted_SaysItChangesNothing(bool dryRun)
    {
        await SaveDesignAsync();

        var change = (await _context.CallAsync(Designer(), "restore_theme_design", new { store_id = StoreA, theme = "sb-acme", dryRun }))
            .EnsureSucceeded().Read<ThemeDesignChange>();

        Assert.Empty(change.Changes ?? []);
        Assert.Contains("The call changes nothing: the design is not deleted.", change.Warnings);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RestoreThemeDesign_DeletedDesign_ReportsTheDeletionTakenBack(bool dryRun)
    {
        var hash = await SaveDesignAsync();
        (await _context.CallAsync(Designer(), Tool, new { store_id = StoreA, base_hash = hash, delete_design = true })).EnsureSucceeded();

        var change = (await _context.CallAsync(Designer(), "restore_theme_design", new { store_id = StoreA, theme = "sb-acme", dryRun }))
            .EnsureSucceeded().Read<ThemeDesignChange>();

        Assert.Equal("deleted", Assert.Single(change.Changes).Field);
        Assert.Equal(dryRun, (await ReadDesignAsync("sb-acme")).Deleted);
    }

    [Fact]
    public async Task EditThemeDesign_TitleOverSourcesChangedSince_IsRefused()
    {
        await SaveDesignAsync();

        var result = await _context.CallAsync(Designer(), Tool, new { store_id = StoreA, base_hash = "0123", title = "Acme spring" });

        Assert.Contains("was not saved", result.Error, StringComparison.Ordinal);
        Assert.NotEqual("Acme spring", (await ReadDesignAsync()).Title);
    }

    [Fact]
    public async Task TheReadingTools_StorefrontWithDesigns_AnswerWhatItTakes()
    {
        await _context.SaveCatalogAsync(StoreA, CatalogWithDesigns);

        var list = (await _context.CallAsync(Designer(), "list_theme_designs", new { store_id = StoreA })).EnsureSucceeded().Read<McpPage<ThemeDesignRow>>();
        var view = await ReadDesignAsync();

        Assert.Equal(["classic", "soft"], list.Items.Select(x => x.Name));
        Assert.All(list.Items, x => Assert.Equal(ThemeDesignRow.BuiltInKind, x.Kind));
        Assert.Equal(["classic", "soft"], view.Designs);
        Assert.Equal("2.40.0", view.FrontendVersion);
        Assert.Equal("""["base","blocks"]""", view.Layers.ToJsonString());
        Assert.Equal("""{"button":{"tokens":["--radius"]}}""", view.Blocks.ToJsonString());
        Assert.Null(view.Tokens);
        Assert.Contains("soft", view.Example["designs/sb-example/index.scss"], StringComparison.Ordinal);
    }

    [Fact]
    public async Task CreateAndChooseThemeDesign_DryRunFirst_ChangeTheDraftOnlyWithoutIt()
    {
        await _context.SaveCatalogAsync(StoreA, CatalogWithDesigns);

        await CreateAsync(dryRun: true);
        Assert.Null((await ReadDesignAsync()).Theme);

        var created = await CreateAsync(dryRun: false);
        Assert.Equal("sb-acme-spring", created.Theme);
        Assert.Equal("sb-acme-spring", (await ReadDesignAsync()).Choice);

        await ChooseAsync(dryRun: true);
        Assert.Equal("sb-acme-spring", (await ReadDesignAsync()).Choice);

        await ChooseAsync(dryRun: false);
        Assert.Equal("classic", (await ReadDesignAsync("sb-acme-spring")).Choice);

        async Task<ThemeDesignChange> CreateAsync(bool dryRun) =>
            (await _context.CallAsync(Designer(), "create_theme_design", new { store_id = StoreA, title = "Acme spring", @base = "soft", dryRun }))
                .EnsureSucceeded().Read<ThemeDesignChange>();

        async Task ChooseAsync(bool dryRun) =>
            (await _context.CallAsync(Designer(), "choose_theme_design", new { store_id = StoreA, name = "classic", dryRun })).EnsureSucceeded();
    }

    [Theory]
    [InlineData("list_theme_designs", false)]
    [InlineData("get_theme_design", false)]
    [InlineData(Tool, true)]
    [InlineData("create_theme_design", true)]
    [InlineData("choose_theme_design", true)]
    [InlineData("restore_theme_design", true)]
    [InlineData("reset_theme_design", true)]
    public void TheTools_NeedBuilderReadAndTheme_AndUpdateToWrite(string name, bool writes)
    {
        var tool = _context.Harness.GetTool(name);

        Assert.True(_context.Harness.IsVisible(tool, Designer()));
        Assert.False(_context.Harness.IsVisible(tool, McpTestUser.Create("no-read").WithPermissions(Permissions.Update, Permissions.Theme)));
        Assert.False(_context.Harness.IsVisible(tool, McpTestUser.Create("no-theme").WithPermissions(Permissions.Read, Permissions.Update)));
        Assert.Equal(!writes, _context.Harness.IsVisible(tool, McpTestUser.Create("no-update").WithPermissions(Permissions.Read, Permissions.Theme)));
    }

    [Fact]
    public async Task TheTools_CalledForAnotherStore_AreForbidden()
    {
        await SaveDesignAsync();
        var user = McpTestUser.Create("store-a-designer").WithScopedPermission(Permissions.Read, StoreScope, StoreA)
            .WithPermissions(Permissions.Update, Permissions.Theme);

        (await _context.CallAsync(user, "get_theme_design", new { store_id = StoreA })).EnsureSucceeded();

        Assert.Equal(McpToolCallOutcome.Forbidden, (await _context.CallAsync(user, "list_theme_designs", new { store_id = StoreB })).Outcome);
        Assert.Equal(McpToolCallOutcome.Forbidden, (await _context.CallAsync(user, "get_theme_design", new { store_id = StoreB })).Outcome);
        Assert.Equal(McpToolCallOutcome.Forbidden,
            (await _context.CallAsync(user, Tool, new { store_id = StoreB, base_hash = string.Empty, files = Sources })).Outcome);
        Assert.Equal(McpToolCallOutcome.Forbidden,
            (await _context.CallAsync(user, "create_theme_design", new { store_id = StoreB, title = "Acme", @base = "soft" })).Outcome);
        Assert.Equal(McpToolCallOutcome.Forbidden, (await _context.CallAsync(user, "choose_theme_design", new { store_id = StoreB, name = "soft" })).Outcome);
        Assert.Equal(McpToolCallOutcome.Forbidden, (await _context.CallAsync(user, "restore_theme_design", new { store_id = StoreB })).Outcome);
        Assert.Equal(McpToolCallOutcome.Forbidden, (await _context.CallAsync(user, "reset_theme_design", new { store_id = StoreB, base_hash = "0123" })).Outcome);
    }

    private async Task<string> SaveDesignAsync()
    {
        await _context.SeedThemeAsync(StoreA);

        return (await _context.CallAsync(Designer(), Tool, new { store_id = StoreA, base_hash = string.Empty, files = Sources }))
            .EnsureSucceeded().Read<ThemeDesignChange>().SourcesHash;
    }

    private async Task<ThemeDesignView> ReadDesignAsync(string theme = null) =>
        (await _context.CallAsync(Designer(), "get_theme_design", new { store_id = StoreA, theme })).EnsureSucceeded().Read<ThemeDesignView>();
}
