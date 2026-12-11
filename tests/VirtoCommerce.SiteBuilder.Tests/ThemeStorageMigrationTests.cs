using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using VirtoCommerce.ContentModule.Core.Model;
using VirtoCommerce.ContentModule.Core.Services;
using VirtoCommerce.ContentModule.Data.Services;
using VirtoCommerce.Platform.Core.DistributedLock;
using VirtoCommerce.SiteBuilder.Core;
using VirtoCommerce.SiteBuilder.Core.Theme;
using VirtoCommerce.SiteBuilder.Data.Theme;
using VirtoCommerce.SiteBuilder.Web;
using Xunit;

namespace VirtoCommerce.SiteBuilder.Tests;

public class ThemeStorageMigrationTests
{
    private const string ThemeFolder = "themes/s1/default/";
    private const string BuilderRoot = "sitebuilder/s1/default/";
    private const string Marker = BuilderRoot + ThemeStorageMigration.MarkerFile;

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
        "config/settings_data.json",
        "config/settings_data.json-draft",
        "custom-sections/custom-hero.json",
        "catalogs/current.json",
    ];

    private static readonly string[] PackageFiles =
        ["index.html", "templates/index.liquid", "config/builder_settings.json", "config/schemas/sections/text.json", "assets/app.js"];

    private readonly FakeBlobStorage _storage = new();
    private readonly InProcessDistributedLock _lock = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task OpenAsync_ThemeFolderWithFilesTheBuilderWrote_CopiesThemToTheBuilderRootAndKeepsTheOriginals()
    {
        SeedThemeFolder();
        var themeFolder = _storage.Files.ToDictionary();

        var storage = await Factory().OpenAsync("s1", Ct);

        Assert.Equal(1, await storage.GetCurrentPublicationAsync());
        Assert.Equal(BuilderFiles.Select(x => BuilderRoot + x).Append(Marker).Order(), BuilderRootFiles().Order());
        Assert.All(BuilderFiles, x => Assert.Equal(_storage.Files[ThemeFolder + x], _storage.Files[BuilderRoot + x]));
        Assert.Equal(themeFolder, _storage.Files.Where(x => x.Key.StartsWith(ThemeFolder, StringComparison.Ordinal)).ToDictionary());
    }

    [Fact]
    public async Task OpenAsync_CopyThatStoppedInTheMiddleOfAFile_IsMadeAgainInFullByTheNextOpen()
    {
        SeedThemeFolder();
        const string cutFile = BuilderRoot + "snapshots/1/en-US.json";
        var cut = false;
        _storage.CutWrite = path =>
        {
            if (path != cutFile || cut)
            {
                return false;
            }

            cut = true;
            return true;
        };
        var migration = Migration();

        await Assert.ThrowsAsync<IOException>(() => Factory(migration).OpenAsync("s1", Ct));
        Assert.Equal("snapshots/1", _storage.Files[cutFile]);
        Assert.DoesNotContain(Marker, _storage.Files.Keys);

        var storage = await Factory(migration).OpenAsync("s1", Ct);

        Assert.Equal("snapshots/1/en-US.json", await storage.ReadSnapshotAsync(1, "en-US"));
        Assert.Equal(BuilderFiles.Select(x => BuilderRoot + x).Append(Marker).Order(), BuilderRootFiles().Order());
        Assert.All(BuilderFiles, x => Assert.Equal(_storage.Files[ThemeFolder + x], _storage.Files[BuilderRoot + x]));
    }

    [Fact]
    public async Task OpenAsync_AfterTheCopy_CopiesNothingAgain()
    {
        SeedThemeFolder();
        await Factory().OpenAsync("s1", Ct);
        _storage.Files[BuilderRoot + "config/palette.json"] = "saved since";
        _storage.Written.Clear();

        // another node, with nothing in memory
        await Factory().OpenAsync("s1", Ct);

        Assert.Empty(_storage.Written);
        Assert.Equal("saved since", _storage.Files[BuilderRoot + "config/palette.json"]);
    }

    [Fact]
    public async Task OpenAsync_TwoNodesOpeningAtOnce_CopyEachFileOnce()
    {
        SeedThemeFolder();
        _lock.Hold(callers: 2);
        var first = Factory().OpenAsync("s1", Ct);
        var second = Factory().OpenAsync("s1", Ct);
        await _lock.Waiting.Task.WaitAsync(Ct);

        _lock.Release();
        await Task.WhenAll(first, second);

        Assert.Equal(BuilderFiles.Select(x => BuilderRoot + x).Append(Marker).Order(), _storage.Written.Order());
        // a node waits for another one's copy, not for the platform's default timeout
        Assert.All(_lock.Timeouts, x => Assert.Equal(Timeout.InfiniteTimeSpan, x));
    }

    [Fact]
    public async Task OpenAsync_OneOfTheRequestsWaitingForTheCopyIsCancelled_TheOthersGetTheCopy()
    {
        SeedThemeFolder();
        var factory = Factory();
        _lock.Hold();
        using var cancelled = new CancellationTokenSource();
        var leaving = factory.OpenAsync("s1", "default", cancelled.Token);
        var staying = factory.OpenAsync("s1", "default", Ct);
        await _lock.Waiting.Task.WaitAsync(Ct);

        await cancelled.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => leaving);
        _lock.Release();

        Assert.Equal(1, await (await staying).GetCurrentPublicationAsync());
        Assert.Contains(Marker, _storage.Files.Keys);
    }

    [Fact]
    public async Task OpenAsync_ThemeWithNoFolder_KeepsWhatTheBuilderWritesWhenItsFolderIsDeployed()
    {
        var storage = await Factory().OpenAsync("s1", "default", Ct);
        await storage.WriteAsync(ThemeStorage.PaletteFile, "written before the deploy");

        SeedThemeFolder();
        // another node, with nothing in memory
        storage = await Factory().OpenAsync("s1", "default", Ct);

        Assert.Equal("written before the deploy", await storage.ReadAsync(ThemeStorage.PaletteFile));
        Assert.Null(await storage.GetCurrentPublicationAsync());
    }

    [Fact]
    public async Task OpenAsync_ThemeOtherThanTheStoresWithNoFolder_MarksNothing()
    {
        await Factory().OpenAsync("s1", "other", Ct);

        Assert.Empty(_storage.Written);
        Assert.Empty(_lock.Timeouts);
    }

    [Fact]
    public async Task OpenForReadingAsync_ThemeWithNoFolder_LeavesItToBeCopiedOnceItsFolderIsDeployed()
    {
        var factory = Factory();

        await factory.OpenForReadingAsync("s1", Ct);
        Assert.Empty(_storage.Written);

        SeedThemeFolder();
        var storage = await factory.OpenAsync("s1", "default", Ct);

        Assert.Equal(1, await storage.GetCurrentPublicationAsync());
        Assert.Contains(Marker, _storage.Files.Keys);
    }

    [Fact]
    public async Task OpenAsync_LockLostWithTheLastFile_LeavesNoMarkerSoTheCopyIsMadeAgain()
    {
        _storage.Files[ThemeFolder + ThemeStorage.PaletteFile] = "palette";
        _storage.CutWrite = _ =>
        {
            _lock.LoseHeldLocks();
            return false;
        };

        await Assert.ThrowsAsync<DistributedLockLostException>(() => Factory().OpenAsync("s1", Ct));

        Assert.Equal("palette", _storage.Files[BuilderRoot + ThemeStorage.PaletteFile]);
        Assert.DoesNotContain(Marker, _storage.Files.Keys);
    }

    [Fact]
    public async Task OpenAsync_BuilderRootMappedOntoTheThemeFolder_CopiesNothing()
    {
        SeedThemeFolder();
        var themeFolder = _storage.Files.ToDictionary();
        var factory = new ThemeFolderRootFactory(_storage, Migration());

        var storage = await factory.OpenAsync("s1", "default", Ct);
        var reader = await factory.OpenForReadingAsync("s1", Ct);

        Assert.Equal(1, await storage.GetCurrentPublicationAsync());
        Assert.Equal("snapshots/1/en-US.json", await reader.ReadSnapshotAsync(1, "en-US"));
        Assert.Empty(_storage.Written);
        Assert.Equal(themeFolder, _storage.Files.ToDictionary());
    }

    [Fact]
    public async Task OpenForReadingAsync_StorageOfTheFactory_IsTheOneRead()
    {
        SeedThemeFolder();
        var factory = new CountingFactory(_storage, Migration());

        await factory.OpenForReadingAsync("s1", Ct);

        Assert.Equal(1, factory.Created);
    }

    [Fact]
    public async Task SaveDraftsAsync_CopyRunningOnAnotherNode_WaitsForItWithoutTheThemeLock()
    {
        SeedThemeFolder();
        var drafts = new ThemeDraftService(Factory(), _lock, _storage, NullLogger<ThemeDraftService>.Instance);
        var copy = await _lock.AcquireAsync(ThemeStorageMigration.GetLockResource("s1"), cancellationToken: Ct);

        var save = drafts.SaveDraftsAsync("s1", new Dictionary<string, string> { ["default/" + ThemeStorage.PaletteFile] = "{}" }, eTags: null,
            _ => Task.FromResult(true), Ct);
        await _lock.Blocked.Task.WaitAsync(Ct);

        await using (var themeLock = await _lock.TryAcquireAsync(ThemeStorage.GetLockResource("s1"), TimeSpan.Zero, Ct))
        {
            Assert.NotNull(themeLock);
        }

        await copy.DisposeAsync();
        await save;
        Assert.Equal("{}", _storage.Files[BuilderRoot + ThemeStorage.PaletteFile + ModuleConstants.DraftSuffix]);
    }

    [Fact]
    public async Task OpenForReadingAsync_CopyNotDoneYet_ReadsTheThemeFolderWithoutWaiting()
    {
        SeedThemeFolder();
        var factory = Factory();
        _lock.Hold();

        var storage = await factory.OpenForReadingAsync("s1", Ct);

        Assert.Equal("snapshots/1/en-US.json", await storage.ReadSnapshotAsync(1, "en-US"));
        Assert.DoesNotContain(BuilderRoot + "snapshots/1/en-US.json", _storage.Read);

        _lock.Release();
        await factory.OpenAsync("s1", Ct);
        _storage.Files[BuilderRoot + "snapshots/1/en-US.json"] = "published since";

        Assert.Equal("published since", await (await factory.OpenForReadingAsync("s1", Ct)).ReadSnapshotAsync(1, "en-US"));
    }

    [Fact]
    public async Task OpenForReadingAsync_CopiedByAnotherNode_ReadsTheBuilderRoot()
    {
        SeedThemeFolder();
        await Factory().OpenAsync("s1", Ct);
        _storage.Files[BuilderRoot + "snapshots/1/en-US.json"] = "published since";
        _lock.Hold();

        var storage = await Factory().OpenForReadingAsync("s1", Ct);

        Assert.Equal("published since", await storage.ReadSnapshotAsync(1, "en-US"));
    }

    [Fact]
    public async Task OpenAsync_SettingsInTheThemeFolder_AreTheBuildersFromThenOnAndALaterDeployDoesNotRevertThem()
    {
        SeedThemeFolder();
        _storage.Files[ThemeFolder + ThemeStorage.SettingsDataFile] = "published before the upgrade";

        var storage = await Factory().OpenAsync("s1", Ct);
        _storage.Files[ThemeFolder + ThemeStorage.SettingsDataFile] = "deployed since";

        Assert.Equal("published before the upgrade", await storage.ReadAsync(ThemeStorage.SettingsDataFile));
    }

    [Fact]
    public async Task OpenForReadingAsync_CopyNotDoneYet_RefusesWritesToTheThemeFolder()
    {
        SeedThemeFolder();
        var themeFolder = _storage.Files.ToDictionary();
        _lock.Hold();

        var storage = await Factory().OpenForReadingAsync("s1", Ct);

        await Assert.ThrowsAsync<InvalidOperationException>(() => storage.WriteAsync(ThemeStorage.PaletteFile, "{}"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => storage.SetCurrentPublicationAsync(2));
        await Assert.ThrowsAsync<InvalidOperationException>(() => storage.RemovePublicationAsync(1));
        Assert.Equal(themeFolder, _storage.Files.ToDictionary());
        _lock.Release();
    }

    [Fact]
    public async Task OpenForReadingAsync_CopyDone_RefusesWritesToTheBuilderRoot()
    {
        SeedThemeFolder();
        await Factory().OpenAsync("s1", Ct);
        var builderRoot = BuilderRootFiles().ToDictionary(x => x, x => _storage.Files[x]);

        var storage = await Factory().OpenForReadingAsync("s1", Ct);

        await Assert.ThrowsAsync<InvalidOperationException>(() => storage.WriteJsonAsync(ThemeStorage.PaletteFile, new { }));
        await Assert.ThrowsAsync<InvalidOperationException>(() => storage.WriteSnapshotAsync(2, "en-US", "{}"));
        Assert.Equal(builderRoot, BuilderRootFiles().ToDictionary(x => x, x => _storage.Files[x]));
    }

    [Theory]
    [InlineData("themes", "default/templates/product.json", "sitebuilder/s1")]
    [InlineData("themes", "default/config/palette.json-draft", "sitebuilder/s1")]
    [InlineData("themes", "default/config/settings_data.json-draft", "sitebuilder/s1")]
    [InlineData("themes", "default/config/settings_data.json", "sitebuilder/s1")]
    [InlineData("themes", "default/custom-sections", "sitebuilder/s1")]
    [InlineData("themes", "default/templates", "sitebuilder/s1")]
    [InlineData("themes", "default/templates/index.liquid", "themes/s1")]
    [InlineData("themes", "default/templates/old/page.json", "themes/s1")]
    [InlineData("themes", "default/config/schemas/sections/text.json", "themes/s1")]
    [InlineData("themes", "default/config/builder_settings.json", "themes/s1")]
    [InlineData("themes", "default", "themes/s1")]
    [InlineData("pages", "templates/product.json", "pages/s1")]
    public async Task GetContentBasePathAsync_FileOrFolder_IsKeptWhereItsOwnerWritesIt(string contentType, string path, string expected)
    {
        Assert.Equal(expected, await Factory().GetContentBasePathAsync(contentType, "s1", "default", path, Ct));
    }

    [Fact]
    public async Task GetContentBasePathAsync_FileOfAnotherThemeThanTheOneNamed_CopiesThatThemesFiles()
    {
        foreach (var file in BuilderFiles)
        {
            _storage.Files["themes/s1/other/" + file] = file;
        }

        await Factory().GetContentBasePathAsync("themes", "s1", "default", "other/templates/product.json", Ct);

        Assert.Contains("sitebuilder/s1/other/" + ThemeStorageMigration.MarkerFile, _storage.Files.Keys);
    }

    [Theory]
    [InlineData(null, "SiteBuilder/s1/")]
    [InlineData("Content:PathMappings:sitebuilder", "Builder/s1/")]
    [InlineData("Content:PathMappings:SiteBuilder", "Builder/s1/")]
    public void ContentPathMappings_SiteBuilderContentType_HasTheModulesDefaultUnlessTheOperatorMapsIt(string operatorKey, string expected)
    {
        var settings = new Dictionary<string, string>();
        if (operatorKey != null)
        {
            settings[operatorKey + ":0"] = "Builder";
            settings[operatorKey + ":1"] = "_storeId";
        }

        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        var services = new ServiceCollection();
        services.AddOptions();
        services.Configure<ContentOptions>(configuration.GetSection("Content"));
        Module.AddSiteBuilderOptions(services, configuration);
        var options = services.BuildServiceProvider().GetRequiredService<IOptions<ContentOptions>>();

        var resolver = new ContentPathResolver(options, _storage.StoreService);

        Assert.Equal(expected, resolver.GetContentBasePath(ModuleConstants.Theme.ContentType, "s1", "default"));
        Assert.Equal("Themes/s1/", resolver.GetContentBasePath("themes", "s1", "default"));
    }

    private void SeedThemeFolder()
    {
        foreach (var file in BuilderFiles.Concat(PackageFiles))
        {
            _storage.Files[ThemeFolder + file] = file;
        }

        _storage.Files[ThemeFolder + "snapshots/current.json"] = """{ "publication": 1 }""";
    }

    private IEnumerable<string> BuilderRootFiles() => _storage.Files.Keys.Where(x => x.StartsWith(BuilderRoot, StringComparison.Ordinal));

    private ThemeStorageMigration Migration() => new(_lock, NullLogger<ThemeStorageMigration>.Instance);

    // each factory with its own migration, as each node has
    private ThemeStorageFactory Factory(ThemeStorageMigration migration = null) =>
        new(_storage.StoreService, _storage, _storage, _storage, migration ?? Migration());

    private sealed class ThemeFolderRootFactory(FakeBlobStorage storage, ThemeStorageMigration migration)
        : ThemeStorageFactory(storage.StoreService, storage, storage, storage, migration)
    {
        protected override string GetBuilderBasePath(string storeId, string themeName) => GetThemeFolderBasePath(storeId, themeName);
    }

    private sealed class CountingFactory(FakeBlobStorage storage, ThemeStorageMigration migration)
        : ThemeStorageFactory(storage.StoreService, storage, storage, storage, migration)
    {
        public int Created { get; private set; }

        protected override IThemeStorage CreateStorage(IBlobContentStorageProvider provider, string themeName)
        {
            Created++;
            return base.CreateStorage(provider, themeName);
        }
    }
}
