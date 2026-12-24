using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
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

    private async Task<string> SaveDesignAsync()
    {
        await _context.SeedThemeAsync(StoreA);

        return (await _context.CallAsync(Designer(), Tool, new { store_id = StoreA, base_hash = string.Empty, files = Sources }))
            .EnsureSucceeded().Read<ThemeDesignChange>().SourcesHash;
    }

    private async Task<ThemeDesignView> ReadDesignAsync(string theme = null) =>
        (await _context.CallAsync(Designer(), "get_theme_design", new { store_id = StoreA, theme })).EnsureSucceeded().Read<ThemeDesignView>();
}
