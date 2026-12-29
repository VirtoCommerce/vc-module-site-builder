using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Newtonsoft.Json.Linq;
using VirtoCommerce.AssetsModule.Core.Services;
using VirtoCommerce.SiteBuilder.Core.Theme;
using VirtoCommerce.SiteBuilder.Data.Theme;
using VirtoCommerce.StoreModule.Core.Model;
using Xunit;

namespace VirtoCommerce.SiteBuilder.Tests;

/// <summary>A theme's own design and the storage, store and service its tests share.</summary>
/// <remarks>Each class names its own store: the snapshot cache region is static and keyed by store id, and test classes run in parallel.</remarks>
public abstract class ThemeDesignTestBase : IDisposable
{
    protected const string Name = "sb-acme";
    protected const string FrontendVersion = "2.40.0";
    protected const string Css = """@layer theme { html[data-design="sb-acme"] { color: red; } }""";

    protected ThemeDesignTestBase(string storeId)
    {
        StoreId = storeId;
        Store = new Store { Id = storeId, DefaultLanguage = "en-US", Languages = ["en-US"], DynamicProperties = [], Settings = [] };
        Stores = new FakeStoreService(Store);
        StorageFactory = new ThemeStorageFactory(Stores, Storage, Storage, Storage, TestServices.ThemeMigration());
    }

    protected static CancellationToken Ct => TestContext.Current.CancellationToken;

    protected static Dictionary<string, string> Sources { get; } = new(StringComparer.Ordinal)
    {
        ["assets/presets/sb-acme.json"] = """{ "primary": "#112233" }""",
        ["assets/presets/sb-acme.dark.json"] = """{ "primary": "#445566" }""",
        ["designs/sb-acme/index.scss"] = """html[data-design="sb-acme"] { color: red; }""",
    };

    protected string StoreId { get; }

    protected Store Store { get; }

    protected ThemeStorageFactory StorageFactory { get; }

    private protected FakeBlobStorage Storage { get; } = new();

    private protected TestPlatformMemoryCache Cache { get; } = new();

    private protected InProcessDistributedLock Lock { get; } = new();

    private protected FakeStoreService Stores { get; }

    public void Dispose()
    {
        Dispose(disposing: true);
        GC.SuppressFinalize(this);
    }

    protected virtual void Dispose(bool disposing)
    {
        if (disposing)
        {
            Cache.Dispose();
        }
    }

    protected ThemeDesignService CreateService(IFileExtensionService fileExtensions = null) =>
        new(StorageFactory, Lock, Stores, TestServices.CustomSectionUrlPolicy(), fileExtensions ?? TestServices.FileExtensions(),
            NullLogger<ThemeDesignService>.Instance, new SchemaCatalogService(StorageFactory), TestServices.ThemeCssValidator());

    // the first open of a theme writes the marker of its copy to Site Builder's folder, which is no write of the design
    protected async Task<IThemeStorage> OpenThemeAsync()
    {
        var storage = await StorageFactory.OpenAsync(StoreId, Ct);
        Storage.Written.Clear();

        return storage;
    }

    protected async Task PutLiveDesignAsync()
    {
        var storage = await OpenThemeAsync();
        await storage.WriteAsync(ThemeDesignFiles.GetSourcesFile(Name), ThemeDesignState.SerializeSources(Sources));
        await storage.WriteAsync(ThemeDesignFiles.GetBuildFile(Name), ThemeDesignState.SerializeBuild(Css, LiveBuild()));
        Storage.Written.Clear();
    }

    // a second design beside the one a test reads or writes, with the store showing the first
    private protected void PutLiveOtherDesign()
    {
        Storage.Files[Theme("design/sb-other/sources.json")] = ThemeDesignState.SerializeSources(ThemeDesignFiles.RenameDesign(Sources, Name, "sb-other"));
        Storage.Files[Theme(ThemeDesignFiles.ChoiceFile)] = ThemeDesignState.SerializeChoice(Name);
        Storage.LookedUp.Clear();
    }

    private protected bool IsOtherDesignRead() => Storage.LookedUp.Exists(x => x.Contains("/design/sb-other/", StringComparison.Ordinal));

    protected static ThemeDesignBuild LiveBuild() =>
        new() { SourcesHash = ThemeDesignFiles.ComputeSourcesHash(Sources), CssHash = ThemeDesignFiles.ComputeHash(Css), BuiltWith = FrontendVersion };

    protected Task<string> SaveCatalogAsync() =>
        new SchemaCatalogService(StorageFactory).SaveAsync(StoreId,
            $$"""{ "hash": "abc12345", "sections": {}, "blocks": {}, "shared": {}, "theme": { "frontendVersion": "{{FrontendVersion}}", "designs": ["classic", "soft"], "examples": { "soft": {{Example}} } } }""",
            Ct);

    protected static string Example => JObject.FromObject(new Dictionary<string, string>
    {
        ["assets/presets/sb-example.json"] = """{ "primary": "#112233" }""",
        ["assets/presets/sb-example.dark.json"] = """{ "primary": "#445566" }""",
        ["designs/sb-example/index.scss"] = """html[data-design="sb-example"] { color: red; }""",
    }).ToString(Newtonsoft.Json.Formatting.None);

    protected static ThemeDesignSourcesSaveRequest SourcesRequest(string baseHash = "", string tokens = null)
    {
        var files = new Dictionary<string, string>(Sources);
        if (tokens != null)
        {
            files["designs/sb-acme/_tokens.scss"] = tokens;
        }

        return new() { Theme = Name, Files = files, BaseHash = baseHash };
    }

    protected static ThemeDesignSourcesSaveRequest DeleteRequest(string baseHash) =>
        new() { Files = new Dictionary<string, string>(), BaseHash = baseHash };

    protected static ThemeDesignCssSaveRequest CssRequest(string sourcesHash, string builtWith = FrontendVersion, string css = Css) =>
        new() { Css = css, SourcesHash = sourcesHash, BuiltWith = builtWith };

    protected string Theme(string path) => $"sitebuilder/{StoreId}/default/{path}";
}
