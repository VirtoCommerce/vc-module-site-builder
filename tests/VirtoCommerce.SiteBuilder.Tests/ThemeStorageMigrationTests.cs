using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using VirtoCommerce.SiteBuilder.Data.Theme;
using Xunit;

namespace VirtoCommerce.SiteBuilder.Tests;

public class ThemeStorageMigrationTests
{
    private const string ThemeFolder = "themes/s1/default/";
    private const string BuilderRoot = "sitebuilder/s1/default/";

    private static readonly string[] BuilderFiles =
    [
        "snapshots/current.json",
        "snapshots/1/publication.json",
        "snapshots/1/en-US.json",
        "templates/product.json",
        "templates/product.json-draft",
        "sections/header-group.json",
        "config/palette.json",
        "config/brand.json-draft",
        "custom-sections/custom-hero.json",
        "catalogs/current.json",
    ];

    private static readonly string[] PackageFiles = ["index.html", "config/builder_settings.json", "config/schemas/sections/text.json", "assets/app.js"];

    private readonly FakeBlobStorage _storage = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task OpenAsync_ThemeFolderWithFilesTheBuilderWrote_CopiesThemToTheBuilderRootAndKeepsTheOriginals()
    {
        SeedThemeFolder();
        var themeFolder = _storage.Files.ToDictionary();

        var storage = await Factory().OpenAsync("s1");

        Assert.Equal(1, await storage.GetCurrentPublicationAsync());
        Assert.Equal(BuilderFiles.Select(x => BuilderRoot + x).Order(), _storage.Files.Keys.Where(x => x.StartsWith(BuilderRoot, StringComparison.Ordinal)).Order());
        Assert.All(BuilderFiles, x => Assert.Equal(_storage.Files[ThemeFolder + x], _storage.Files[BuilderRoot + x]));
        Assert.Equal(themeFolder, _storage.Files.Where(x => x.Key.StartsWith(ThemeFolder, StringComparison.Ordinal)).ToDictionary());
    }

    [Fact]
    public async Task OpenAsync_BuilderRootInUse_CopiesNothing()
    {
        SeedThemeFolder();
        _storage.Files[BuilderRoot + "config/palette.json"] = "saved since";

        var storage = await Factory().OpenAsync("s1");

        Assert.Null(await storage.GetCurrentPublicationAsync());
        Assert.Equal([BuilderRoot + "config/palette.json"], _storage.Files.Keys.Where(x => x.StartsWith(BuilderRoot, StringComparison.Ordinal)));
    }

    [Fact]
    public async Task OpenAsync_AfterTheCopy_CopiesNothingAgain()
    {
        SeedThemeFolder();
        await Factory().OpenAsync("s1");
        _storage.Files[BuilderRoot + "config/palette.json"] = "saved since";
        _storage.Written.Clear();

        await Factory().OpenAsync("s1");

        Assert.Empty(_storage.Written);
        Assert.Equal("saved since", _storage.Files[BuilderRoot + "config/palette.json"]);
    }

    [Theory]
    [InlineData("themes", "default/templates/product.json", "sitebuilder/s1")]
    [InlineData("themes", "default/config/palette.json-draft", "sitebuilder/s1")]
    [InlineData("themes", "default/custom-sections", "sitebuilder/s1")]
    [InlineData("themes", "default/config/schemas/sections/text.json", "themes/s1")]
    [InlineData("themes", "default/config/builder_settings.json", "themes/s1")]
    [InlineData("themes", "default", "themes/s1")]
    [InlineData("pages", "templates/product.json", "pages/s1")]
    public async Task GetContentBasePathAsync_FileOrFolder_IsKeptWhereItsOwnerWritesIt(string contentType, string path, string expected)
    {
        Assert.Equal(expected, await Factory().GetContentBasePathAsync(contentType, "s1", "default", path, Ct));
    }

    private void SeedThemeFolder()
    {
        foreach (var file in BuilderFiles.Concat(PackageFiles))
        {
            _storage.Files[ThemeFolder + file] = file;
        }

        _storage.Files[ThemeFolder + "snapshots/current.json"] = """{ "publication": 1 }""";
    }

    private ThemeStorageFactory Factory() => new(_storage.StoreService, _storage, _storage, _storage, TestServices.ThemeMigration());
}
