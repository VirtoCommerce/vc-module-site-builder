using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Newtonsoft.Json.Linq;
using VirtoCommerce.AssetsModule.Core.Services;
using VirtoCommerce.Platform.Core.Exceptions;
using VirtoCommerce.SiteBuilder.Core.Theme;
using VirtoCommerce.SiteBuilder.Data.Theme;
using VirtoCommerce.SiteBuilder.Data.Validation;
using VirtoCommerce.SiteBuilder.Web.Controllers.Api;
using VirtoCommerce.StoreModule.Core.Model;
using Xunit;

namespace VirtoCommerce.SiteBuilder.Tests;

/// <summary>A theme's design kept as two JSON files, its sources and its build, and its published CSS as one more, by the CSS's hash.</summary>
public sealed class ThemeDesignStorageTests : IDisposable
{
    // The snapshot cache region is static and keyed by store id, and other classes publish for "s1" in parallel.
    private const string StoreId = "design-storage";
    private const string Name = "sb-acme";
    private const string FrontendVersion = "2.40.0";
    private const string Css = """@layer theme { html[data-design="sb-acme"] { color: red; } }""";

    private static readonly Dictionary<string, string> Sources = new(StringComparer.Ordinal)
    {
        ["assets/presets/sb-acme.json"] = """{ "primary": "#112233" }""",
        ["assets/presets/sb-acme.dark.json"] = """{ "primary": "#445566" }""",
        ["designs/sb-acme/index.scss"] = """html[data-design="sb-acme"] { color: red; }""",
    };

    private readonly FakeBlobStorage _storage = new();
    private readonly TestPlatformMemoryCache _cache = new();
    private readonly InProcessDistributedLock _lock = new();
    private readonly FakeStoreService _stores = new(new Store { Id = StoreId, DefaultLanguage = "en-US", Languages = ["en-US"], DynamicProperties = [] });
    private readonly ThemeStorageFactory _storageFactory;

    public ThemeDesignStorageTests()
    {
        _storageFactory = new ThemeStorageFactory(_stores, _storage, _storage, _storage, TestServices.ThemeMigration());
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _cache.Dispose();

    [Fact]
    public async Task SaveSourcesAsync_Folder_IsOneDraftThatReadsBackWithTheSameHash()
    {
        await OpenThemeAsync();
        var service = CreateService();

        var saved = await service.SaveSourcesAsync(StoreId, SourcesRequest(), Ct);

        Assert.Equal([Theme("design/sources.json-draft")], _storage.Written);
        var draft = JObject.Parse(_storage.Files[Theme("design/sources.json-draft")]);
        Assert.Equal(Name, draft.Value<string>("name"));
        Assert.Equal(Sources, ((JObject)draft["files"]!).Properties().ToDictionary(x => x.Name, x => (string)x.Value));

        var read = await service.GetSourcesAsync(StoreId, Ct);
        Assert.Equal(Name, read.Theme);
        Assert.Equal(Sources, read.Files);
        Assert.Equal(ThemeDesignFiles.ComputeSourcesHash(Sources), read.SourcesHash);
        Assert.Equal(read.SourcesHash, saved.SourcesHash);
        Assert.True(read.Stale);
    }

    [Fact]
    public async Task SaveCssAsync_Css_IsOneDraftWithWhatItWasBuiltFrom()
    {
        var service = CreateService();
        var sources = await service.SaveSourcesAsync(StoreId, SourcesRequest(), Ct);
        _storage.Written.Clear();

        var build = await service.SaveCssAsync(StoreId, CssRequest(sources.SourcesHash), Ct);

        Assert.Equal([Theme("design/build.json-draft")], _storage.Written);
        var draft = JObject.Parse(_storage.Files[Theme("design/build.json-draft")]);
        Assert.Equal(Css, draft.Value<string>("css"));
        Assert.Equal(sources.SourcesHash, draft.Value<string>("sourcesHash"));
        Assert.Equal(ThemeDesignFiles.ComputeHash(Css), draft.Value<string>("cssHash"));
        Assert.Equal(FrontendVersion, draft.Value<string>("builtWith"));
        Assert.Equal(ThemeDesignFiles.ComputeHash(Css), build.CssHash);

        var read = await service.GetSourcesAsync(StoreId, Ct);
        Assert.False(read.Stale);
        Assert.Equal(build.CssHash, read.Build.CssHash);
    }

    [Fact]
    public async Task SaveSourcesAsync_NoFiles_DeletesBothLiveFiles()
    {
        await PutLiveDesignAsync();
        var service = CreateService();

        var saved = await service.SaveSourcesAsync(StoreId, DeleteRequest(ThemeDesignFiles.ComputeSourcesHash(Sources)), Ct);

        Assert.Null(saved.Theme);
        Assert.Empty(saved.Files);
        Assert.True(ThemeTemplateDeletion.IsTombstone(_storage.Files[Theme("design/sources.json-draft")]));
        Assert.True(ThemeTemplateDeletion.IsTombstone(_storage.Files[Theme("design/build.json-draft")]));
    }

    [Fact]
    public async Task SaveSourcesAsync_NoFilesAndTheSecondWriteFails_PutsTheFirstDraftBack()
    {
        await PutLiveDesignAsync();
        var edited = new Dictionary<string, string>(Sources) { ["designs/sb-acme/_tokens.scss"] = "$a: 1;" };
        var draft = ThemeDesignState.SerializeSources(Name, edited);
        _storage.Files[Theme("design/sources.json-draft")] = draft;
        _storage.BeforeWrite = path =>
        {
            if (path == Theme("design/build.json-draft"))
            {
                throw new IOException("The connection drops.");
            }
        };
        var service = CreateService();

        await Assert.ThrowsAsync<IOException>(() =>
            service.SaveSourcesAsync(StoreId, DeleteRequest(ThemeDesignFiles.ComputeSourcesHash(edited)), Ct));

        Assert.Equal(draft, _storage.Files[Theme("design/sources.json-draft")]);
        Assert.False(_storage.Files.ContainsKey(Theme("design/build.json-draft")));
    }

    [Fact]
    public async Task PublishAsync_Design_PublishesItsCssByHashAndTheEndpointServesIt()
    {
        var catalog = await SaveCatalogAsync();
        var service = CreateService();
        var sources = await service.SaveSourcesAsync(StoreId, SourcesRequest(), Ct);
        var build = await service.SaveCssAsync(StoreId, CssRequest(sources.SourcesHash), Ct);

        await CreatePublisher().PublishAsync(StoreId, catalog, null, Ct);

        Assert.True(_storage.Files.ContainsKey(Theme("design/sources.json")));
        Assert.True(_storage.Files.ContainsKey(Theme("design/build.json")));
        Assert.DoesNotContain(_storage.Files.Keys, x => x.EndsWith("-draft", StringComparison.Ordinal));
        Assert.Equal(Css, JObject.Parse(_storage.Files[Theme($"design/published/{build.CssHash}.json")]).Value<string>("css"));
        Assert.DoesNotContain(_storage.Files.Keys, x => x.EndsWith(".css", StringComparison.Ordinal) || x.EndsWith(".scss", StringComparison.Ordinal));

        var snapshot = await CreateSnapshotService().GetPublishedAsync(StoreId, "en-US", Ct);
        Assert.Equal($"/api/site-builder/theme/css/{StoreId}/{build.CssHash}.css", JObject.Parse(snapshot.Content)["design"]!.Value<string>("cssUrl"));

        var controller = CreateController(service);
        var served = Assert.IsType<ContentResult>(await controller.GetPublishedCss(StoreId, build.CssHash, Ct));
        Assert.Equal(Css, served.Content);
        Assert.Equal("text/css; charset=utf-8", served.ContentType);
        Assert.Equal("public, max-age=31536000, immutable", controller.Response.Headers.CacheControl.ToString());
    }

    [Theory]
    [InlineData("{\"css\":")]
    [InlineData("[\"css\"]")]
    [InlineData("{\"css\":\"html{}\"}")]
    public async Task GetPublishedCssAsync_DamagedOrOtherFile_IsNotServed(string content)
    {
        var hash = ThemeDesignFiles.ComputeHash(Css);
        _storage.Files[Theme($"design/published/{hash}.json")] = content;

        Assert.Null(await CreateService().GetPublishedCssAsync(StoreId, hash, Ct));
    }

    [Fact]
    public async Task GetSourcesAsync_BuildCutShort_ReadsAsNotBuilt()
    {
        var service = CreateService();
        await service.SaveSourcesAsync(StoreId, SourcesRequest(), Ct);
        _storage.Files[Theme("design/build.json-draft")] = "{\"css\":\"@layer theme {";

        var read = await service.GetSourcesAsync(StoreId, Ct);

        Assert.Equal(Name, read.Theme);
        Assert.Null(read.Build);
        Assert.True(read.Stale);
    }

    [Fact]
    public async Task GetSourcesAsync_SourcesCutShort_ReadsAsNoDesignThatASaveReplaces()
    {
        _storage.Files[Theme("design/sources.json-draft")] = "{\"name\":\"sb-acme\",\"files\":{\"assets/pre";
        var service = CreateService();

        var read = await service.GetSourcesAsync(StoreId, Ct);
        Assert.Null(read.Theme);
        Assert.Empty(read.Files);

        var saved = await service.SaveSourcesAsync(StoreId, SourcesRequest(), Ct);
        Assert.Equal(Sources, saved.Files);
    }

    [Fact]
    public async Task PublishAsync_SourcesCutShort_IsRefused()
    {
        var catalog = await SaveCatalogAsync();
        _storage.Files[Theme("design/sources.json-draft")] = "{\"name\":\"sb-acme\",\"files\":{\"assets/pre";

        var exception = await Assert.ThrowsAsync<ThemeValidationException>(() => CreatePublisher().PublishAsync(StoreId, catalog, null, Ct));

        Assert.Contains("design/sources.json: not valid JSON", exception.Errors);
        Assert.False(_storage.Files.ContainsKey(Theme("design/sources.json")));
    }

    [Theory]
    [InlineData(null, StatusCodes.Status428PreconditionRequired)]
    [InlineData("", StatusCodes.Status412PreconditionFailed)]
    [InlineData("0123", StatusCodes.Status412PreconditionFailed)]
    public async Task SaveSources_WithoutTheVersionHeld_IsRefusedAndWritesNothing(string baseHash, int status)
    {
        await PutLiveDesignAsync();
        var controller = CreateController(CreateService());
        var request = SourcesRequest(baseHash);
        request.Files["designs/sb-acme/_tokens.scss"] = "$a: 1;";

        var saved = await controller.SaveSources(StoreId, request, Ct);
        var deleted = await controller.SaveSources(StoreId, DeleteRequest(baseHash), Ct);

        Assert.Equal(status, Assert.IsType<ObjectResult>(saved.Result).StatusCode);
        Assert.Equal(status, Assert.IsType<ObjectResult>(deleted.Result).StatusCode);
        Assert.Empty(_storage.Written);
    }

    [Fact]
    public async Task SaveSourcesAsync_SameFolderSentAgain_Passes()
    {
        var service = CreateService();
        var first = await service.SaveSourcesAsync(StoreId, SourcesRequest(), Ct);

        var second = await service.SaveSourcesAsync(StoreId, SourcesRequest(), Ct);
        await service.SaveSourcesAsync(StoreId, DeleteRequest(first.SourcesHash), Ct);
        var deleted = await service.SaveSourcesAsync(StoreId, DeleteRequest(first.SourcesHash), Ct);

        Assert.Equal(first.SourcesHash, second.SourcesHash);
        Assert.Null(deleted.Theme);
    }

    [Theory]
    [InlineData("assets/presets/sb-acme.json", "{ // brand\n\"primary\": \"#112233\" }", 1)]
    [InlineData("assets/presets/sb-acme.dark.json", "{\n'primary': '#112233' }", 2)]
    [InlineData("designs/sb-acme/design.json", "{\n\"fonts\": [],\n}", 3)]
    public void ValidateSources_JsonTheStorefrontCannotRead_NamesTheLine(string path, string content, int line)
    {
        var files = new Dictionary<string, string>(Sources) { [path] = content };

        var error = Assert.Single(CreateService().ValidateSources(Name, files));

        Assert.StartsWith($"{path}: not standard JSON at line {line}:", error);
    }

    [Fact]
    public async Task SaveSources_ExtensionTheWhitelistRefuses_AnswersBadRequestAndWritesNothing()
    {
        await OpenThemeAsync();
        var controller = CreateController(CreateService(TestServices.FileExtensions(".json")));

        var result = await controller.SaveSources(StoreId, SourcesRequest(), Ct);

        var errors = GetErrors(Assert.IsType<BadRequestObjectResult>(result.Result));
        Assert.Equal([ThemeFileExtensions.GetRefusedError("design/sources.json-draft")], errors);
        Assert.Contains("\".json-draft\"", errors[0]);
        Assert.Contains("docs/admin/setup.md", errors[0]);
        Assert.Empty(_storage.Written);
        Assert.DoesNotContain(_storage.Files.Keys, x => x.Contains("/design/", StringComparison.Ordinal));
    }

    [Fact]
    public async Task SaveSources_WithoutFiles_AnswersBadRequestAndKeepsTheDesign()
    {
        var service = CreateService();
        var sources = await service.SaveSourcesAsync(StoreId, SourcesRequest(), Ct);
        _storage.Written.Clear();

        var result = await CreateController(service).SaveSources(StoreId, new ThemeDesignSourcesSaveRequest { Theme = Name, BaseHash = sources.SourcesHash }, Ct);

        Assert.StartsWith("files: missing", Assert.Single(GetErrors(Assert.IsType<BadRequestObjectResult>(result.Result))));
        Assert.Empty(_storage.Written);
        Assert.Equal(sources.SourcesHash, (await service.GetSourcesAsync(StoreId, Ct)).SourcesHash);
    }

    [Fact]
    public async Task SaveSources_StorageRefusesTheFile_AnswersBadRequestAndWritesNothing()
    {
        await OpenThemeAsync();
        _storage.BeforeWrite = path => throw new PlatformException($"File extension {Path.GetExtension(path)} is not allowed. Please contact administrator.");
        var controller = CreateController(CreateService());

        var result = await controller.SaveSources(StoreId, SourcesRequest(), Ct);

        var error = Assert.Single(GetErrors(Assert.IsType<BadRequestObjectResult>(result.Result)));
        Assert.Equal("design/sources.json-draft: the platform did not store the file: File extension .json-draft is not allowed. Please contact administrator.", error);
        Assert.Empty(_storage.Written);
        Assert.DoesNotContain(_storage.Files.Keys, x => x.Contains("/design/", StringComparison.Ordinal));
    }

    [Fact]
    public async Task SaveCss_ExtensionTheWhitelistRefuses_AnswersBadRequestAndKeepsTheBuild()
    {
        var service = CreateService();
        var sources = await service.SaveSourcesAsync(StoreId, SourcesRequest(), Ct);
        var build = await service.SaveCssAsync(StoreId, CssRequest(sources.SourcesHash), Ct);
        var before = _storage.Files[Theme("design/build.json-draft")];
        _storage.Written.Clear();
        var controller = CreateController(CreateService(TestServices.FileExtensions(".json")));

        var result = await controller.SaveCss(StoreId, CssRequest(sources.SourcesHash, "2.41.0"), Ct);

        Assert.Equal([ThemeFileExtensions.GetRefusedError("design/build.json-draft")], GetErrors(Assert.IsType<BadRequestObjectResult>(result.Result)));
        Assert.Empty(_storage.Written);
        Assert.Equal(before, _storage.Files[Theme("design/build.json-draft")]);
        Assert.Equal(build.BuiltWith, (await service.GetSourcesAsync(StoreId, Ct)).Build.BuiltWith);
    }

    [Fact]
    public async Task PublishAsync_ExtensionTheWhitelistRefuses_IsRefusedBeforeAnyWrite()
    {
        var catalog = await SaveCatalogAsync();
        var service = CreateService();
        var sources = await service.SaveSourcesAsync(StoreId, SourcesRequest(), Ct);
        var build = await service.SaveCssAsync(StoreId, CssRequest(sources.SourcesHash), Ct);
        _storage.Written.Clear();

        var exception = await Assert.ThrowsAsync<ThemeValidationException>(() =>
            CreatePublisher(TestServices.FileExtensions(".json-draft")).PublishAsync(StoreId, catalog, null, Ct));

        string[] refused = ["design/sources.json", "design/build.json", $"design/published/{build.CssHash}.json"];
        Assert.Equal(refused.Select(ThemeFileExtensions.GetRefusedError).Order(StringComparer.Ordinal), exception.Errors.Order(StringComparer.Ordinal));
        Assert.Empty(_storage.Written);
        Assert.True(_storage.Files.ContainsKey(Theme("design/sources.json-draft")));
        Assert.True(_storage.Files.ContainsKey(Theme("design/build.json-draft")));
    }

    [Fact]
    public async Task PreviewPublishAsync_ExtensionTheWhitelistRefuses_IsRefusedAsThePublicationIs()
    {
        var catalog = await SaveCatalogAsync();
        var service = CreateService();
        var sources = await service.SaveSourcesAsync(StoreId, SourcesRequest(), Ct);
        await service.SaveCssAsync(StoreId, CssRequest(sources.SourcesHash), Ct);
        var publisher = CreatePublisher(TestServices.FileExtensions(".json-draft"));

        var preview = await Assert.ThrowsAsync<ThemeValidationException>(() => publisher.PreviewPublishAsync(StoreId, catalog, Ct));
        var publication = await Assert.ThrowsAsync<ThemeValidationException>(() => publisher.PublishAsync(StoreId, catalog, null, Ct));

        Assert.Equal(publication.Errors, preview.Errors);
    }

    private ThemeDesignService CreateService(IFileExtensionService fileExtensions = null) =>
        new(_storageFactory, _lock, _stores, TestServices.CustomSectionUrlPolicy(), _cache, Options.Create(new ThemeSnapshotOptions()),
            fileExtensions ?? TestServices.FileExtensions(), NullLogger<ThemeDesignService>.Instance);

    private ThemePublisher CreatePublisher(IFileExtensionService fileExtensions = null) =>
        new(_storageFactory, TestServices.ThemeSnapshotBuilder(), new ThemeValidator(), _stores, new SchemaCatalogService(_storageFactory), _lock, _storage,
            new NoContentHistory(), Options.Create(new ThemeSnapshotOptions()), NullLogger<ThemePublisher>.Instance, new SiteBuilderContentGuard(),
            new ThemePaletteService(), TestServices.CustomSectionValidator(), new TestServices.NoTemplatePageReferences(), () => TestServices.CustomSectionUrlPolicy(),
            fileExtensions ?? TestServices.FileExtensions());

    private ThemeSnapshotService CreateSnapshotService() =>
        new(_stores, _storageFactory, CreatePublisher(), _cache, Options.Create(new ThemeSnapshotOptions()));

    private static ThemeDesignController CreateController(IThemeDesignService service) =>
        new(service, new FakeAuthorizationService(allowed: true), RequestValidators.Stores(StoreId))
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, "john")], "test")) },
            },
        };

    // the first open of a theme writes the marker of its copy to Site Builder's folder, which is no write of the design
    private async Task<IThemeStorage> OpenThemeAsync()
    {
        var storage = await _storageFactory.OpenAsync(StoreId, Ct);
        _storage.Written.Clear();

        return storage;
    }

    private async Task PutLiveDesignAsync()
    {
        var storage = await OpenThemeAsync();
        var build = new ThemeDesignBuild { SourcesHash = ThemeDesignFiles.ComputeSourcesHash(Sources), CssHash = ThemeDesignFiles.ComputeHash(Css), BuiltWith = FrontendVersion };
        await storage.WriteAsync(ThemeDesignFiles.SourcesFile, ThemeDesignState.SerializeSources(Name, Sources));
        await storage.WriteAsync(ThemeDesignFiles.BuildFile, ThemeDesignState.SerializeBuild(Css, build));
        _storage.Written.Clear();
    }

    private Task<string> SaveCatalogAsync() =>
        new SchemaCatalogService(_storageFactory).SaveAsync(StoreId,
            $$"""{ "hash": "abc12345", "sections": {}, "blocks": {}, "shared": {}, "theme": { "frontendVersion": "{{FrontendVersion}}" } }""", Ct);

    private static ThemeDesignSourcesSaveRequest SourcesRequest(string baseHash = "") =>
        new() { Theme = Name, Files = new Dictionary<string, string>(Sources), BaseHash = baseHash };

    private static ThemeDesignSourcesSaveRequest DeleteRequest(string baseHash) =>
        new() { Files = new Dictionary<string, string>(), BaseHash = baseHash };

    private static ThemeDesignCssSaveRequest CssRequest(string sourcesHash, string builtWith = FrontendVersion) =>
        new() { Css = Css, SourcesHash = sourcesHash, BuiltWith = builtWith };

    private static List<string> GetErrors(BadRequestObjectResult result) =>
        JObject.FromObject(result.Value!)["errors"]!.Values<string>().ToList();

    private static string Theme(string path) => $"sitebuilder/{StoreId}/default/{path}";
}
