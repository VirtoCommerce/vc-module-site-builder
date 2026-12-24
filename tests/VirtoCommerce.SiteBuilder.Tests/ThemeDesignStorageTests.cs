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
using VirtoCommerce.Platform.Core.DistributedLock;
using VirtoCommerce.Platform.Core.Exceptions;
using VirtoCommerce.Platform.Core.Settings;
using VirtoCommerce.SiteBuilder.Core;
using VirtoCommerce.SiteBuilder.Core.Models;
using VirtoCommerce.SiteBuilder.Core.Services;
using VirtoCommerce.SiteBuilder.Core.Theme;
using VirtoCommerce.SiteBuilder.Data.Theme;
using VirtoCommerce.SiteBuilder.Data.Validation;
using VirtoCommerce.SiteBuilder.Web.Controllers.Api;
using VirtoCommerce.StoreModule.Core.Model;
using Xunit;

namespace VirtoCommerce.SiteBuilder.Tests;

/// <summary>
/// A theme's own designs, each kept as three JSON files of its folder, its title, its sources and its build, and a published CSS as one more,
/// by the CSS's hash.
/// </summary>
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
    private readonly Store _store = new() { Id = StoreId, DefaultLanguage = "en-US", Languages = ["en-US"], DynamicProperties = [], Settings = [] };
    private readonly FakeStoreService _stores;
    private readonly ThemeStorageFactory _storageFactory;

    public ThemeDesignStorageTests()
    {
        _stores = new FakeStoreService(_store);
        _storageFactory = new ThemeStorageFactory(_stores, _storage, _storage, _storage, TestServices.ThemeMigration());
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _cache.Dispose();

    [Fact]
    public async Task SaveSourcesAsync_NewDesign_IsItsMetaAndOneDraftOfTheFolderThatReadsBackWithTheSameHash()
    {
        await OpenThemeAsync();
        var service = CreateService();

        var saved = await service.SaveSourcesAsync(StoreId, SourcesRequest(), Ct);

        Assert.Equal([Theme("design/sb-acme/meta.json-draft"), Theme("design/sb-acme/sources.json-draft")], _storage.Written);
        Assert.False(string.IsNullOrEmpty(JObject.Parse(_storage.Files[Theme("design/sb-acme/meta.json-draft")]).Value<string>("created")));
        var draft = JObject.Parse(_storage.Files[Theme("design/sb-acme/sources.json-draft")]);
        Assert.Equal(Sources, ((JObject)draft["files"]!).Properties().ToDictionary(x => x.Name, x => (string)x.Value));

        var read = await service.GetSourcesAsync(StoreId, Ct);
        Assert.Equal(Name, read.Theme);
        Assert.Equal(Sources, read.Files);
        Assert.Equal(ThemeDesignFiles.ComputeSourcesHash(Sources), read.SourcesHash);
        Assert.Equal(read.SourcesHash, saved.SourcesHash);
        Assert.True(read.Stale);

        _storage.Written.Clear();
        await service.SaveSourcesAsync(StoreId, SourcesRequest(saved.SourcesHash, "$a: 1;"), Ct);
        Assert.Equal([Theme("design/sb-acme/sources.json-draft")], _storage.Written);
    }

    [Fact]
    public async Task GetDesignCssAsync_BuiltDesign_IsItsLastCssAndNoneForAnother()
    {
        var service = CreateService();
        var sources = await service.SaveSourcesAsync(StoreId, SourcesRequest(), Ct);
        Assert.Null(await service.GetDesignCssAsync(StoreId, "sb-acme", Ct));

        await service.SaveCssAsync(StoreId, CssRequest(sources.SourcesHash), Ct);

        Assert.Equal(Css, await service.GetDesignCssAsync(StoreId, "sb-acme", Ct));
        Assert.Equal(Css, await service.GetDesignCssAsync(StoreId, null, Ct));
        Assert.Null(await service.GetDesignCssAsync(StoreId, "sb-other", Ct));
    }

    [Fact]
    public async Task SaveCssAsync_Css_IsOneDraftWithWhatItWasBuiltFrom()
    {
        var service = CreateService();
        var sources = await service.SaveSourcesAsync(StoreId, SourcesRequest(), Ct);
        _storage.Written.Clear();

        var build = await service.SaveCssAsync(StoreId, CssRequest(sources.SourcesHash), Ct);

        Assert.Equal([Theme("design/sb-acme/build.json-draft")], _storage.Written);
        var draft = JObject.Parse(_storage.Files[Theme("design/sb-acme/build.json-draft")]);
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
    public async Task SaveSourcesAsync_NoFiles_MarksTheDesignDeletedAndKeepsItsFiles()
    {
        await PutLiveDesignAsync();
        var service = CreateService();

        var saved = await service.SaveSourcesAsync(StoreId, DeleteRequest(ThemeDesignFiles.ComputeSourcesHash(Sources)), Ct);

        Assert.Null(saved.Theme);
        Assert.Empty(saved.Files);
        Assert.Equal(Name, saved.Deleted.Theme);
        Assert.True(JObject.Parse(_storage.Files[Theme("design/sb-acme/meta.json-draft")]).Value<bool>("deleted"));
        // the only design shown is chosen, so another design made meanwhile does not take its place
        Assert.Equal(Name, JObject.Parse(_storage.Files[Theme("design/choice.json-draft")]).Value<string>("name"));
        Assert.False(_storage.Files.ContainsKey(Theme("design/sb-acme/sources.json-draft")));
        Assert.True(_storage.Files.ContainsKey(Theme("design/sb-acme/sources.json")));
    }

    [Fact]
    public async Task SaveSourcesAsync_NoFilesAndTheSecondWriteFails_PutsTheFirstDraftBack()
    {
        await PutLiveDesignAsync();
        var draft = ThemeDesignState.SerializeMeta("Acme spring", "soft", "2026-12-01T00:00:00.000Z");
        _storage.Files[Theme("design/sb-acme/meta.json-draft")] = draft;
        _storage.BeforeWrite = path =>
        {
            if (path == Theme("design/choice.json-draft"))
            {
                throw new IOException("The connection drops.");
            }
        };
        var service = CreateService();

        await Assert.ThrowsAsync<IOException>(() =>
            service.SaveSourcesAsync(StoreId, DeleteRequest(ThemeDesignFiles.ComputeSourcesHash(Sources)), Ct));

        Assert.Equal(draft, _storage.Files[Theme("design/sb-acme/meta.json-draft")]);
        Assert.False(_storage.Files.ContainsKey(Theme("design/choice.json-draft")));
    }

    [Fact]
    public async Task PublishAsync_Design_PublishesItsCssByHashAndTheEndpointServesIt()
    {
        var catalog = await SaveCatalogAsync();
        var service = CreateService();
        var sources = await service.SaveSourcesAsync(StoreId, SourcesRequest(), Ct);
        var build = await service.SaveCssAsync(StoreId, CssRequest(sources.SourcesHash), Ct);

        await CreatePublisher().PublishAsync(StoreId, catalog, null, Ct);

        Assert.True(_storage.Files.ContainsKey(Theme("design/sb-acme/meta.json")));
        Assert.True(_storage.Files.ContainsKey(Theme("design/sb-acme/sources.json")));
        Assert.True(_storage.Files.ContainsKey(Theme("design/sb-acme/build.json")));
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

    [Fact]
    public async Task GetPreview_LinkOfTheStore_IsTheDesignsDraftsWithTheThemesOwnColorsAndNotCached()
    {
        await PutLiveDesignAsync();
        var service = CreateService();
        var saved = await service.SaveSourcesAsync(StoreId, SourcesRequest(ThemeDesignFiles.ComputeSourcesHash(Sources), "$gap: 4px;"), Ct);
        const string draftCss = """@layer theme { html[data-design="sb-acme"] { color: blue; } }""";
        await service.SaveCssAsync(StoreId, CssRequest(saved.SourcesHash, css: draftCss), Ct);
        _storage.Files[Theme("config/palette.json")] = """{ "primary": "#111111" }""";
        _storage.Files[Theme("config/palette.json-draft")] = """{ "primary": "#222222" }""";
        _storage.Written.Clear();
        var controller = CreateController(service);

        var preview = await GetPreviewAsync(controller, Name);

        Assert.Equal(Name, preview.Design.Name);
        Assert.Equal(draftCss, preview.Design.Css);
        Assert.Null(preview.Design.CssUrl);
        Assert.Equal("#112233", preview.Design.Preset.Light["primary"]);
        Assert.Equal("#445566", preview.Design.Preset.Dark["primary"]);
        Assert.Equal("#222222", preview.Palette.Light["primary"]);
        Assert.Equal("no-store", controller.Response.Headers.CacheControl.ToString());
        Assert.Empty(_storage.Written);
    }

    [Fact]
    public async Task GetPreview_NoDesignNamed_IsTheDraftsChoiceNotTheLiveOne()
    {
        await PutLiveDesignAsync();
        await SaveCatalogAsync();
        var service = CreateService();
        await service.SaveChoiceAsync(StoreId, new ThemeDesignChoiceSaveRequest { Name = "soft" }, Ct);

        var preview = await GetPreviewAsync(CreateController(service), null);

        Assert.Equal("soft", preview.Design.Name);
        Assert.Null(preview.Design.Css);
    }

    [Fact]
    public async Task GetPreview_StoreWithNoTheme_IsTheStorefrontsDefaultDesign()
    {
        var preview = await GetPreviewAsync(CreateController(CreateService()), null);

        Assert.Null(preview.Design);
        Assert.Null(preview.Palette);
    }

    [Fact]
    public async Task GetPreview_NoBuildOrNoDesignOrForeignLink_IsNotFound()
    {
        await PutLiveDesignAsync();
        var service = CreateService();
        await service.SaveSourcesAsync(StoreId, SourcesRequest(ThemeDesignFiles.ComputeSourcesHash(Sources), "$gap: 4px;"), Ct);
        var controller = CreateController(service);
        var links = TestServices.PreviewAccess(storeRequestValidator: RequestValidators.Stores(StoreId));

        foreach (var link in new[] { await CreateThemeLinkAsync(links, Name), await CreateThemeLinkAsync(links, "sb-none"), "made-up", null })
        {
            Assert.IsType<NotFoundResult>((await controller.GetPreview(StoreId, link, links, Ct)).Result);
        }

        var valid = await CreateThemeLinkAsync(links, "soft");
        Assert.IsType<NotFoundResult>((await controller.GetPreview("other-store", valid, links, Ct)).Result);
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
        _storage.Files[Theme("design/sb-acme/build.json-draft")] = "{\"css\":\"@layer theme {";

        var read = await service.GetSourcesAsync(StoreId, Ct);

        Assert.Equal(Name, read.Theme);
        Assert.Null(read.Build);
        Assert.True(read.Stale);
    }

    [Fact]
    public async Task GetSourcesAsync_SourcesCutShort_ReadsAsNoDesignThatASaveReplaces()
    {
        _storage.Files[Theme("design/sb-acme/sources.json-draft")] = "{\"files\":{\"assets/pre";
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
        _storage.Files[Theme("design/sb-acme/meta.json-draft")] = ThemeDesignState.SerializeMeta("Acme", "soft", "2026-12-01T00:00:00.000Z");
        _storage.Files[Theme("design/sb-acme/sources.json-draft")] = "{\"files\":{\"assets/pre";

        var exception = await Assert.ThrowsAsync<ThemeValidationException>(() => CreatePublisher().PublishAsync(StoreId, catalog, null, Ct));

        Assert.Contains("design/sb-acme/sources.json: not valid JSON", exception.Errors);
        Assert.False(_storage.Files.ContainsKey(Theme("design/sb-acme/sources.json")));
    }

    [Fact]
    public async Task ABrokenDesign_IsListedAndDeletable_AndHoldsBackNoPublicationOfAnother()
    {
        const string brokenSources = "{\"files\":{\"assets/pre";
        var catalog = await SaveCatalogAsync();
        await PutLiveDesignAsync();
        var service = CreateService();
        await service.SaveChoiceAsync(StoreId, new ThemeDesignChoiceSaveRequest { Name = Name }, Ct);
        _storage.Files[Theme("design/sb-broken/meta.json-draft")] = ThemeDesignState.SerializeMeta("Broken", "soft", "2026-12-01T00:00:00.000Z");
        _storage.Files[Theme("design/sb-broken/sources.json-draft")] = brokenSources;

        var listed = Assert.Single((await service.ListAsync(StoreId, Ct)).Designs, x => x.Name == "sb-broken");
        Assert.Equal((ThemeDesignStatus.Broken, "Broken", (string)null), (listed.Status, listed.Title, listed.SourcesHash));

        await CreatePublisher().PublishAsync(StoreId, catalog, null, Ct);
        Assert.Equal(Name, JObject.Parse(_storage.Files[Theme("design/choice.json")]).Value<string>("name"));
        Assert.Equal(brokenSources, _storage.Files[Theme("design/sb-broken/sources.json-draft")]);

        await service.DeleteAsync(StoreId, "sb-broken", string.Empty, Ct);
        Assert.DoesNotContain((await service.ListAsync(StoreId, Ct)).Designs, x => x.Name == "sb-broken");
        await CreatePublisher().PublishAsync(StoreId, catalog, null, Ct);
        Assert.DoesNotContain(_storage.Files.Keys, x => x.Contains("/design/sb-broken/", StringComparison.Ordinal));
    }

    [Fact]
    public async Task PublishAsync_DesignChosenNotBuiltOrChangedSince_IsRefusedNamingIt()
    {
        var catalog = await SaveCatalogAsync();
        var service = CreateService();
        var request = SourcesRequest();
        request.Title = "Acme spring";
        var sources = await service.SaveSourcesAsync(StoreId, request, Ct);

        var unbuilt = await Assert.ThrowsAsync<ThemeValidationException>(() => CreatePublisher().PublishAsync(StoreId, catalog, null, Ct));
        Assert.Contains(unbuilt.Errors, x => x.StartsWith("design: the design \"Acme spring\" the store is to show is not built", StringComparison.Ordinal));

        await service.SaveCssAsync(StoreId, CssRequest(sources.SourcesHash), Ct);
        await service.SaveSourcesAsync(StoreId, SourcesRequest(sources.SourcesHash, "$a: 1;"), Ct);

        var stale = await Assert.ThrowsAsync<ThemeValidationException>(() => CreatePublisher().PublishAsync(StoreId, catalog, null, Ct));
        Assert.Contains(stale.Errors, x => x.StartsWith("design: the design \"Acme spring\" the store is to show changed since its CSS was built", StringComparison.Ordinal));
        Assert.False(_storage.Files.ContainsKey(Theme("design/sb-acme/sources.json")));
    }

    // a design's styles stand for the theme's while it is shown, so its fonts pass by the rule the theme's styles pass by
    [Theory]
    [InlineData("""{ "fonts": [ { "source": "google", "family": "Fraunces", "weights": [400, 800] }, { "source": "google", "family": "Manrope" } ] }""")]
    [InlineData("""{ "fonts": [ { "source": "file", "family": "Acme", "files": [ { "url": "https://cdn.example/assets/acme.woff2" } ] } ] }""")]
    [InlineData("""{ "fonts": [ { "source": "file", "family": "Acme", "files": [ { "url": "https://x.example/acme.woff2" } ] } ] }""")]
    [InlineData("""{ "fonts": [ { "source": "adobe", "family": "Acme" } ] }""")]
    public void ValidateSources_StylesFonts_PassOrFailAsTheThemesStyles(string styles)
    {
        var files = new Dictionary<string, string>(Sources) { ["designs/sb-acme/styles.json"] = styles };

        var design = CreateService().ValidateSources(Name, files).Select(x => x["designs/sb-acme/styles.json: ".Length..]);
        var theme = TestServices.ContentGuard.GuardThemeFile(ThemeStorage.StylesFile, JToken.Parse(styles), null).Errors
            .Select(x => x[$"{ThemeStorage.StylesFile}: ".Length..]);

        Assert.Equal(theme, design);
    }

    [Fact]
    public void Validate_DesignFileGoogleFonts_Pass()
    {
        var files = new Dictionary<string, string>(Sources)
        {
            ["designs/sb-acme/design.json"] =
                """{ "fonts": ["https://fonts.googleapis.com/css2?family=Fraunces:opsz,wght@9..144,400..800&family=Manrope:wght@400..800&display=swap"] }""",
        };

        Assert.Empty(ThemeDesignFiles.Validate(Name, files));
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

        var saved = await controller.SaveSources(StoreId, request, cancellationToken: Ct);
        var deleted = await controller.SaveSources(StoreId, DeleteRequest(baseHash), cancellationToken: Ct);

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
    [InlineData("designs/sb-acme/styles.json", "{\n\"shadow\": \"none\", // flat\n}", 2)]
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

        var result = await controller.SaveSources(StoreId, SourcesRequest(), cancellationToken: Ct);

        var errors = GetErrors(Assert.IsType<BadRequestObjectResult>(result.Result));
        Assert.Equal([ThemeFileExtensions.GetRefusedError("design/sb-acme/meta.json-draft"), ThemeFileExtensions.GetRefusedError("design/sb-acme/sources.json-draft")],
            errors);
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

        var result = await CreateController(service).SaveSources(StoreId, new ThemeDesignSourcesSaveRequest { Theme = Name, BaseHash = sources.SourcesHash }, cancellationToken: Ct);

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

        var result = await controller.SaveSources(StoreId, SourcesRequest(), cancellationToken: Ct);

        var error = Assert.Single(GetErrors(Assert.IsType<BadRequestObjectResult>(result.Result)));
        Assert.Equal("design/sb-acme/meta.json-draft: the platform did not store the file: File extension .json-draft is not allowed. Please contact administrator.", error);
        Assert.Empty(_storage.Written);
        Assert.DoesNotContain(_storage.Files.Keys, x => x.Contains("/design/", StringComparison.Ordinal));
    }

    [Fact]
    public async Task SaveCss_ExtensionTheWhitelistRefuses_AnswersBadRequestAndKeepsTheBuild()
    {
        var service = CreateService();
        var sources = await service.SaveSourcesAsync(StoreId, SourcesRequest(), Ct);
        var build = await service.SaveCssAsync(StoreId, CssRequest(sources.SourcesHash), Ct);
        var before = _storage.Files[Theme("design/sb-acme/build.json-draft")];
        _storage.Written.Clear();
        var controller = CreateController(CreateService(TestServices.FileExtensions(".json")));

        var result = await controller.SaveCss(StoreId, CssRequest(sources.SourcesHash, "2.41.0"), cancellationToken: Ct);

        Assert.Equal([ThemeFileExtensions.GetRefusedError("design/sb-acme/build.json-draft")], GetErrors(Assert.IsType<BadRequestObjectResult>(result.Result)));
        Assert.Empty(_storage.Written);
        Assert.Equal(before, _storage.Files[Theme("design/sb-acme/build.json-draft")]);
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

        string[] refused = ["design/sb-acme/meta.json", "design/sb-acme/sources.json", "design/sb-acme/build.json", $"design/published/{build.CssHash}.json"];
        Assert.Equal(refused.Select(ThemeFileExtensions.GetRefusedError).Order(StringComparer.Ordinal), exception.Errors.Order(StringComparer.Ordinal));
        Assert.Empty(_storage.Written);
        Assert.True(_storage.Files.ContainsKey(Theme("design/sb-acme/sources.json-draft")));
        Assert.True(_storage.Files.ContainsKey(Theme("design/sb-acme/build.json-draft")));
    }

    [Fact]
    public async Task CreateAsync_TwoDesigns_EachHasItsFolderAndTheLastIsChosen()
    {
        await SaveCatalogAsync();
        var service = CreateService();

        var first = await service.CreateAsync(StoreId, new ThemeDesignCreateRequest { Base = "soft", Title = "Acme spring" }, Ct);
        var second = await service.CreateAsync(StoreId, new ThemeDesignCreateRequest { Base = "soft", Title = "Acme spring" }, Ct);

        Assert.Equal("sb-acme-spring", first.Theme);
        Assert.Equal("sb-acme-spring-2", second.Theme);
        Assert.Equal("sb-acme-spring-2", second.Choice);
        Assert.Contains("designs/sb-acme-spring-2/index.scss", second.Files.Keys);
        Assert.Contains("html[data-design=\"sb-acme-spring-2\"]", second.Files["designs/sb-acme-spring-2/index.scss"]);
        var meta = JObject.Parse(_storage.Files[Theme("design/sb-acme-spring/meta.json-draft")]);
        Assert.Equal(("Acme spring", "soft"), (meta.Value<string>("title"), meta.Value<string>("base")));

        // with several designs a request that names none is of the one the store shows
        Assert.Equal("sb-acme-spring-2", (await service.GetSourcesAsync(StoreId, Ct)).Theme);
        var chosen = await service.SaveChoiceAsync(StoreId, new ThemeDesignChoiceSaveRequest { Name = "sb-acme-spring" }, Ct);
        Assert.Equal("sb-acme-spring", chosen.Theme);
        Assert.Equal("sb-acme-spring", (await service.GetSourcesAsync(StoreId, Ct)).Theme);
    }

    [Fact]
    public async Task CreateAsync_FromBuiltIn_TakesTheThemesColorsOverThePresetsAndItsStyles()
    {
        await SaveCatalogAsync();
        var storage = await OpenThemeAsync();
        await storage.WriteAsync(storage.GetDraftPath(ThemeStorage.PaletteFile), """{ "color_primary_500": "#aa0000" }""");
        await storage.WriteAsync(ThemeStorage.PaletteFile, """{ "color_primary_500": "#000000", "color_accent_500": "#00aa00" }""");
        await storage.WriteAsync(ThemeStorage.StylesFile, """{ "tokens": { "vc_radius": "4px" }, "shadow": "none" }""");
        var service = CreateService();

        var created = await service.CreateAsync(StoreId, new ThemeDesignCreateRequest { Base = "soft", Title = "Acme" }, Ct);

        // the draft is what the store shows: the live palette under it is not taken, and the dark preset without a dark palette stays
        var light = JObject.Parse(created.Files["assets/presets/sb-acme.json"]);
        Assert.Equal(("#112233", "#aa0000", (string)null), (light.Value<string>("primary"), light.Value<string>("color_primary_500"), light.Value<string>("color_accent_500")));
        Assert.Equal("""{ "primary": "#445566" }""", created.Files["assets/presets/sb-acme.dark.json"]);
        Assert.True(JToken.DeepEquals(JObject.Parse("""{ "tokens": { "vc_radius": "4px" }, "shadow": "none" }"""),
            JObject.Parse(created.Files["designs/sb-acme/styles.json"])));
    }

    [Fact]
    public void Validate_StylesFile_IsADesignFileOfTheThemesStylesShape()
    {
        var files = new Dictionary<string, string>(Sources) { ["designs/sb-acme/styles.json"] = """{ "tokens": { "vc_radius": "4px" }, "shadow": "none" }""" };
        Assert.Empty(ThemeDesignFiles.Validate(Name, files));

        files["designs/sb-acme/styles.json"] = """{ "shadow": "soft", "colors": {} }""";
        var errors = ThemeDesignFiles.Validate(Name, files);
        Assert.Equal(2, errors.Count);
        Assert.All(errors, x => Assert.StartsWith("designs/sb-acme/styles.json: ", x, StringComparison.Ordinal));

        files["designs/sb-acme/styles.json"] = "[]";
        Assert.Contains("designs/sb-acme/styles.json: not a JSON object", Assert.Single(ThemeDesignFiles.Validate(Name, files)), StringComparison.Ordinal);
        Assert.Null(ThemeDesignFiles.ReadStyles(files, Name));
    }

    [Fact]
    public async Task CreateAsync_AsManyDesignsAsTheStoreKeeps_IsRefused()
    {
        _store.Settings.Add(new ObjectSettingEntry(ModuleConstants.Settings.StoreLevelSettings.DesignLimit) { Value = 1 });
        await SaveCatalogAsync();
        var service = CreateService();
        var created = await service.CreateAsync(StoreId, new ThemeDesignCreateRequest { Base = "soft", Title = "Acme" }, Ct);
        await service.DeleteAsync(StoreId, created.SourcesHash, Ct);
        _storage.Written.Clear();

        var exception = await Assert.ThrowsAsync<ThemeValidationException>(() =>
            service.CreateAsync(StoreId, new ThemeDesignCreateRequest { Base = "soft", Title = "Other" }, Ct));

        Assert.Contains(ModuleConstants.Settings.StoreLevelSettings.DesignLimit.Name, Assert.Single(exception.Errors));
        Assert.Empty(_storage.Written);
    }

    [Fact]
    public async Task PublishAsync_DeletedDesign_RemovesItsFolderAndKeepsTheOthers()
    {
        var catalog = await SaveCatalogAsync();
        var service = CreateService();
        var kept = await service.CreateAsync(StoreId, new ThemeDesignCreateRequest { Base = "soft", Title = "Kept" }, Ct);
        await service.SaveCssAsync(StoreId, CssRequest(kept.SourcesHash, css: Css.Replace(Name, kept.Theme, StringComparison.Ordinal)), Ct);
        var gone = await service.CreateAsync(StoreId, new ThemeDesignCreateRequest { Base = "soft", Title = "Gone" }, Ct);
        await service.SaveChoiceAsync(StoreId, new ThemeDesignChoiceSaveRequest { Name = "sb-kept" }, Ct);
        await CreatePublisher().PublishAsync(StoreId, catalog, null, Ct);
        Assert.True(_storage.Files.ContainsKey(Theme("design/sb-gone/sources.json")));

        var deleted = await service.SaveSourcesAsync(StoreId, new ThemeDesignSourcesSaveRequest { Theme = "sb-gone", Files = new Dictionary<string, string>(), BaseHash = gone.SourcesHash }, Ct);
        Assert.Equal(("sb-kept", "sb-kept", "sb-gone"), (deleted.Theme, deleted.Choice, deleted.Deleted.Theme));
        await CreatePublisher().PublishAsync(StoreId, catalog, null, Ct);

        Assert.DoesNotContain(_storage.Files.Keys, x => x.Contains("/design/sb-gone/", StringComparison.Ordinal));
        Assert.True(_storage.Files.ContainsKey(Theme("design/sb-kept/sources.json")));
        Assert.Equal("sb-kept", JObject.Parse(_storage.Files[Theme("design/choice.json")]).Value<string>("name"));
        await Assert.ThrowsAsync<ThemeValidationException>(() => service.RestoreAsync(StoreId, Ct));
    }

    [Fact]
    public async Task PublishAsync_ChosenDesignDeleted_ShowsItsBase()
    {
        var catalog = await SaveCatalogAsync();
        var service = CreateService();
        var created = await service.CreateAsync(StoreId, new ThemeDesignCreateRequest { Base = "soft", Title = "Acme" }, Ct);

        var deleted = await service.DeleteAsync(StoreId, created.SourcesHash, Ct);
        Assert.Equal(("soft", "sb-acme"), (deleted.Choice, deleted.Deleted.Theme));
        await CreatePublisher().PublishAsync(StoreId, catalog, null, Ct);

        Assert.DoesNotContain(_storage.Files.Keys, x => x.Contains("/design/sb-acme/", StringComparison.Ordinal));
        Assert.Equal("soft", JObject.Parse(_storage.Files[Theme("design/choice.json")]).Value<string>("name"));
        Assert.Equal("soft", JObject.Parse((await CreateSnapshotService().GetPublishedAsync(StoreId, "en-US", Ct)).Content)["design"]!.Value<string>("name"));
    }

    [Fact]
    public async Task PublishAsync_ChosenDesignWithoutABaseDeleted_NeverShowsTheOnlyOneLeft()
    {
        await PutLiveDesignAsync();
        var catalog = await SaveCatalogAsync();
        var service = CreateService();
        await service.CreateAsync(StoreId, new ThemeDesignCreateRequest { CopyOf = Name }, Ct);
        await service.SaveChoiceAsync(StoreId, new ThemeDesignChoiceSaveRequest { Name = Name }, Ct);
        await service.DeleteAsync(StoreId, Name, ThemeDesignFiles.ComputeSourcesHash(Sources), Ct);

        // the copy is not built, which would refuse its publication were it shown
        await CreatePublisher().PublishAsync(StoreId, catalog, null, Ct);
        await service.CreateAsync(StoreId, new ThemeDesignCreateRequest { Base = "soft", Title = "Next", KeepChoice = true }, Ct);
        await CreatePublisher().PublishAsync(StoreId, catalog, null, Ct);

        Assert.Equal("""{"default":true}""", _storage.Files[Theme("design/choice.json")]);
        var list = await service.ListAsync(StoreId, Ct);
        Assert.Equal((null, null), (list.Choice.Draft, list.Choice.Live));
        Assert.Null(JObject.Parse((await CreateSnapshotService().GetPublishedAsync(StoreId, "en-US", Ct)).Content)["design"]?.Value<string>("name"));
    }

    [Fact]
    public async Task DeleteAsync_OneOfTwoWithNothingChosen_LeavesTheOtherNotShown()
    {
        await PutLiveDesignAsync();
        await SaveCatalogAsync();
        var service = CreateService();
        var copy = await service.CreateAsync(StoreId, new ThemeDesignCreateRequest { CopyOf = Name }, Ct);
        _storage.Files.Remove(Theme("design/choice.json-draft"));
        Assert.Null((await service.ListAsync(StoreId, Ct)).Choice.Draft);

        await service.DeleteAsync(StoreId, copy.Theme, copy.SourcesHash, Ct);

        Assert.Null((await service.ListAsync(StoreId, Ct)).Choice.Draft);
    }

    [Fact]
    public async Task CreateAsync_KeepChoiceOfTheFirstDesign_LeavesTheStorefrontsDefault()
    {
        await SaveCatalogAsync();
        var service = CreateService();
        var request = new ThemeDesignCreateRequest { Base = "soft", Title = "Acme", KeepChoice = true, DryRun = true };

        Assert.Null((await service.CreateAsync(StoreId, request, Ct)).Choice);
        request.DryRun = false;

        Assert.Null((await service.CreateAsync(StoreId, request, Ct)).Choice);
        Assert.Null((await service.ListAsync(StoreId, Ct)).Choice.Draft);
    }

    [Theory]
    [InlineData(null, Name)]
    [InlineData("""{"name":"soft"}""", "soft")]
    [InlineData("""{"default":true}""", null)]
    public async Task SaveSourcesAsync_NewDesign_LeavesWhatWasChosen(string choice, string expected)
    {
        if (choice != null)
        {
            _storage.Files[Theme("design/choice.json")] = choice;
        }

        var service = CreateService();
        var request = SourcesRequest(string.Empty);
        request.DryRun = true;
        var preview = await service.SaveSourcesAsync(StoreId, request, Ct);
        request.DryRun = false;
        var saved = await service.SaveSourcesAsync(StoreId, request, Ct);

        Assert.Equal((expected, expected), (preview.Choice, saved.Choice));
    }

    [Fact]
    public async Task RestoreAsync_DeletedDesign_ComesBackChosenAsItWas()
    {
        await PutLiveDesignAsync();
        var service = CreateService();
        await service.DeleteAsync(StoreId, ThemeDesignFiles.ComputeSourcesHash(Sources), Ct);

        var restored = await service.RestoreAsync(StoreId, Ct);

        Assert.Equal(Name, restored.Theme);
        Assert.Equal(Name, restored.Choice);
        Assert.Equal(Sources, restored.Files);
        Assert.Null(restored.Deleted);
        Assert.False(restored.Stale);
    }

    [Fact]
    public async Task GetSourcesAsync_LegacyDesign_ReadsAsItsFolderWithoutAWrite()
    {
        await PutLegacyDesignAsync();

        var read = await CreateService().GetSourcesAsync(StoreId, Ct);

        Assert.Equal((Name, "Acme", "soft"), (read.Theme, read.Title, read.Base));
        Assert.Equal(Sources, read.Files);
        Assert.False(read.Stale);
        Assert.Empty(_storage.Written);
    }

    [Fact]
    public async Task SaveCssAsync_LegacyDesign_MovesItToItsFolderFirst()
    {
        await PutLegacyDesignAsync();
        var service = CreateService();

        await service.SaveCssAsync(StoreId, CssRequest(ThemeDesignFiles.ComputeSourcesHash(Sources), "2.41.0"), Ct);

        Assert.False(_storage.Files.ContainsKey(Theme("design/sources.json")));
        Assert.False(_storage.Files.ContainsKey(Theme("design/build.json")));
        Assert.Equal("Acme", JObject.Parse(_storage.Files[Theme("design/sb-acme/meta.json")]).Value<string>("title"));
        Assert.True(_storage.Files.ContainsKey(Theme("design/sb-acme/sources.json")));
        Assert.Equal(FrontendVersion, JObject.Parse(_storage.Files[Theme("design/sb-acme/build.json")]).Value<string>("builtWith"));
        Assert.Equal("2.41.0", JObject.Parse(_storage.Files[Theme("design/sb-acme/build.json-draft")]).Value<string>("builtWith"));
        Assert.Equal("2.41.0", (await service.GetSourcesAsync(StoreId, Ct)).Build.BuiltWith);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("{\"files\":{\"assets/pre")]
    public async Task LegacyDesign_MoveInterrupted_IsReadWholeAndTheNextWriteFinishesTheMove(string sources)
    {
        await PutLegacyDesignAsync();
        _storage.Files[Theme("design/sb-acme/meta.json")] = ThemeDesignState.SerializeMeta("Acme", "soft", created: null);
        if (sources != null)
        {
            _storage.Files[Theme("design/sb-acme/sources.json")] = sources;
        }

        var service = CreateService();
        Assert.Equal(Sources, (await service.GetSourcesAsync(StoreId, Ct)).Files);

        await service.RenameAsync(StoreId, new ThemeDesignRenameRequest { Theme = Name, Title = "Acme spring" }, Ct);

        var read = await service.GetSourcesAsync(StoreId, Ct);
        Assert.Equal(("Acme spring", false), (read.Title, read.Stale));
        Assert.Equal(Sources, read.Files);
        Assert.Equal(ThemeDesignState.SerializeSources(Sources), _storage.Files[Theme("design/sb-acme/sources.json")]);
        Assert.False(_storage.Files.ContainsKey(Theme("design/sources.json")));
        Assert.False(_storage.Files.ContainsKey(Theme("design/build.json")));
    }

    [Fact]
    public async Task LegacyDesign_RemovalInterrupted_KeepsWhatTheFolderHas()
    {
        await PutLegacyDesignAsync();
        var service = CreateService();
        await service.RenameAsync(StoreId, new ThemeDesignRenameRequest { Theme = Name, Title = "Acme spring" }, Ct);
        var moved = _storage.Files[Theme("design/sb-acme/sources.json")];
        await PutLegacyDesignAsync();
        _storage.Files[Theme("design/sources.json")] = _storage.Files[Theme("design/sources.json")].Replace("#112233", "#000000", StringComparison.Ordinal);

        await service.RenameAsync(StoreId, new ThemeDesignRenameRequest { Theme = Name, Title = "Acme summer" }, Ct);

        Assert.Equal(moved, _storage.Files[Theme("design/sb-acme/sources.json")]);
        Assert.Equal("Acme summer", (await service.GetSourcesAsync(StoreId, Ct)).Title);
        Assert.False(_storage.Files.ContainsKey(Theme("design/sources.json")));
    }

    [Fact]
    public async Task ListAsync_LiveDesignAndANewOne_ListsTheBuiltInsAndEachDesignWithWhatTheStoreShows()
    {
        await PutLiveDesignAsync();
        await SaveCatalogAsync();
        var service = CreateService();
        await service.SaveSourcesAsync(StoreId, SourcesRequest(ThemeDesignFiles.ComputeSourcesHash(Sources), "$a: 1;"), Ct);
        await service.CreateAsync(StoreId, new ThemeDesignCreateRequest { Base = "soft", Title = "Acme spring" }, Ct);

        var list = await service.ListAsync(StoreId, Ct);

        Assert.Equal(("sb-acme-spring", Name), (list.Choice.Draft, list.Choice.Live));
        Assert.Equal(50, list.Limit);
        Assert.Equal(["classic", "soft"], list.BuiltIns.Select(x => x.Name));
        var live = Assert.Single(list.Designs, x => x.Name == Name);
        Assert.Equal((ThemeDesignStatus.Changed, true, true), (live.Status, live.IsLive, live.HasDraft));
        var created = Assert.Single(list.Designs, x => x.Name == "sb-acme-spring");
        Assert.Equal((ThemeDesignStatus.New, "Acme spring", "soft", false), (created.Status, created.Title, created.Base, created.IsLive));
    }

    [Fact]
    public async Task ListAsync_ChosenDesignDeleted_NamesItBesideItsBaseUntilItIsRestored()
    {
        await SaveCatalogAsync();
        var service = CreateService();
        var created = await service.CreateAsync(StoreId, new ThemeDesignCreateRequest { Base = "soft", Title = "Acme" }, Ct);

        await service.DeleteAsync(StoreId, Name, created.SourcesHash, Ct);
        var deleted = (await service.ListAsync(StoreId, Ct)).Choice;
        await service.RestoreAsync(StoreId, Name, dryRun: false, Ct);
        var restored = (await service.ListAsync(StoreId, Ct)).Choice;

        Assert.Equal(("soft", Name), (deleted.Draft, deleted.Deleted));
        Assert.Equal(Name, restored.Draft);
        Assert.Null(restored.Deleted);
    }

    [Fact]
    public async Task CreateAsync_KeepChoice_LeavesTheStoreShowingTheOnlyDesignItShowed()
    {
        await PutLiveDesignAsync();
        await SaveCatalogAsync();
        var service = CreateService();

        var created = await service.CreateAsync(StoreId, new ThemeDesignCreateRequest { Base = "soft", Title = "Acme spring", KeepChoice = true }, Ct);

        Assert.Equal(("sb-acme-spring", Name), (created.Theme, created.Choice));
        Assert.Equal(Name, (await service.ListAsync(StoreId, Ct)).Choice.Draft);
    }

    [Fact]
    public async Task CreateAsync_CopyOfTheOnlyDesignShownWithNoneChosen_KeepsTheStoreShowingIt()
    {
        await PutLiveDesignAsync();
        await SaveCatalogAsync();
        var service = CreateService();

        var copy = await service.CreateAsync(StoreId, new ThemeDesignCreateRequest { CopyOf = Name }, Ct);

        Assert.NotEqual(Name, copy.Theme);
        Assert.Equal(Name, copy.Choice);
    }

    [Fact]
    public async Task CreateAsync_CopyOf_IsANewFolderUnderItsOwnNameThatLeavesTheChoice()
    {
        await SaveCatalogAsync();
        var service = CreateService();
        await service.CreateAsync(StoreId, new ThemeDesignCreateRequest { Base = "soft", Title = "Acme" }, Ct);

        var copy = await service.CreateAsync(StoreId, new ThemeDesignCreateRequest { CopyOf = Name }, Ct);

        Assert.Equal(("sb-acme-copy", "Acme (copy)", "soft", Name), (copy.Theme, copy.Title, copy.Base, copy.Choice));
        Assert.Contains("html[data-design=\"sb-acme-copy\"]", copy.Files["designs/sb-acme-copy/index.scss"]);
        Assert.DoesNotContain(copy.Files.Keys, x => x.Contains("/sb-acme/", StringComparison.Ordinal));
        Assert.True(copy.Stale);
        Assert.Equal(Name, (await service.GetSourcesAsync(StoreId, Ct)).Theme);
    }

    [Fact]
    public async Task CreateAsync_CopyOfDeletedDesign_IsRefusedAndWritesNothing()
    {
        await SaveCatalogAsync();
        var service = CreateService();
        var created = await service.CreateAsync(StoreId, new ThemeDesignCreateRequest { Base = "soft", Title = "Acme" }, Ct);
        await service.DeleteAsync(StoreId, created.SourcesHash, Ct);
        _storage.Written.Clear();

        var exception = await Assert.ThrowsAsync<ThemeValidationException>(() =>
            service.CreateAsync(StoreId, new ThemeDesignCreateRequest { CopyOf = Name, Title = "Other" }, Ct));

        Assert.Contains("bring it back", Assert.Single(exception.Errors), StringComparison.Ordinal);
        Assert.Empty(_storage.Written);
    }

    [Fact]
    public async Task RenameAsync_Design_ChangesTheTitleInItsMetaDraftAndKeepsItsName()
    {
        await PutLiveDesignAsync();
        var service = CreateService();

        var renamed = await service.RenameAsync(StoreId, new ThemeDesignRenameRequest { Theme = Name, Title = "  Acme winter " }, Ct);

        Assert.Equal((Name, "Acme winter"), (renamed.Theme, renamed.Title));
        Assert.Equal([Theme("design/sb-acme/meta.json-draft")], _storage.Written);
        Assert.Equal(Sources, renamed.Files);
        Assert.False(renamed.Stale);
    }

    [Fact]
    public async Task SaveSourcesAsync_Title_RenamesTheDesignWithItsFiles()
    {
        await PutLiveDesignAsync();
        var service = CreateService();
        var request = SourcesRequest(ThemeDesignFiles.ComputeSourcesHash(Sources), "$a: 1;");
        request.Title = "Acme winter";

        var saved = await service.SaveSourcesAsync(StoreId, request, Ct);

        Assert.Equal((Name, "Acme winter"), (saved.Theme, saved.Title));
        Assert.Equal("Acme winter", JObject.Parse(_storage.Files[Theme("design/sb-acme/meta.json-draft")]).Value<string>("title"));
    }

    [Fact]
    public async Task NamedDesign_ReadDeletedAndRestored_LeavesTheOtherAsItWas()
    {
        await SaveCatalogAsync();
        var service = CreateService();
        var created = await service.CreateAsync(StoreId, new ThemeDesignCreateRequest { Base = "soft", Title = "Acme" }, Ct);
        var other = await service.CreateAsync(StoreId, new ThemeDesignCreateRequest { Base = "soft", Title = "Other" }, Ct);

        Assert.Equal(("Acme", "sb-other"), ((await service.GetSourcesAsync(StoreId, Name, Ct)).Title, other.Choice));
        Assert.Null((await service.GetSourcesAsync(StoreId, "sb-none", Ct)).Theme);

        var deleted = await service.DeleteAsync(StoreId, Name, created.SourcesHash, Ct);
        Assert.Equal(Name, deleted.Deleted.Theme);
        Assert.Equal("sb-other", deleted.Choice);
        await Assert.ThrowsAsync<ThemeValidationException>(() =>
            service.SaveCssAsync(StoreId, new ThemeDesignCssSaveRequest { Theme = Name, Css = Css, SourcesHash = deleted.SourcesHash, BuiltWith = FrontendVersion }, Ct));

        var restored = await service.RestoreAsync(StoreId, Name, dryRun: false, Ct);
        Assert.Equal((Name, "sb-other"), (restored.Theme, restored.Choice));
        Assert.Null(restored.Deleted);
        Assert.All((await service.ListAsync(StoreId, Ct)).Designs, x => Assert.False(x.Deleted));
    }

    [Fact]
    public async Task ResetLookAsync_LiveDesign_TakesBackEveryFileAndItsCssAndKeepsItsTitle()
    {
        await PutLiveDesignAsync();
        var service = CreateService();
        var edited = SourcesRequest(ThemeDesignFiles.ComputeSourcesHash(Sources), "$a: 1;");
        edited.Files["assets/presets/sb-acme.json"] = """{ "primary": "#ff0000" }""";
        edited.Files["designs/sb-acme/styles.json"] = """{ "shadow": "none" }""";
        edited.Title = "Acme spring";
        var saved = await service.SaveSourcesAsync(StoreId, edited, Ct);
        await service.SaveCssAsync(StoreId, CssRequest(saved.SourcesHash), Ct);

        await Assert.ThrowsAsync<SiteBuilderContentConflictException>(() => service.ResetLookAsync(StoreId, Name, "other", dryRun: false, Ct));
        var reset = await service.ResetLookAsync(StoreId, Name, saved.SourcesHash, dryRun: false, Ct);

        Assert.Equal(Sources, reset.Files);
        Assert.Equal(reset.SourcesHash, (await service.ResetLookAsync(StoreId, Name, saved.SourcesHash, dryRun: false, Ct)).SourcesHash);
        Assert.Equal(("Acme spring", false), (reset.Title, reset.Stale));
        Assert.False(_storage.Files.ContainsKey(Theme("design/sb-acme/sources.json-draft")));
        Assert.False(_storage.Files.ContainsKey(Theme("design/sb-acme/build.json-draft")));
    }

    [Fact]
    public async Task ResetLookAsync_DesignNeverPublished_IsRefused()
    {
        var service = CreateService();
        var saved = await service.SaveSourcesAsync(StoreId, SourcesRequest(), Ct);

        await Assert.ThrowsAsync<ThemeValidationException>(() => service.ResetLookAsync(StoreId, Name, saved.SourcesHash, dryRun: false, Ct));
    }

    [Fact]
    public async Task DryRuns_AnswerWhatTheCallWouldDo_AndWriteNothing()
    {
        await SaveCatalogAsync();
        await PutLiveDesignAsync();
        var service = CreateService();
        var edited = SourcesRequest(ThemeDesignFiles.ComputeSourcesHash(Sources));
        edited.Files["assets/presets/sb-acme.json"] = """{ "primary": "#ff0000" }""";
        var saved = await service.SaveSourcesAsync(StoreId, edited, Ct);
        _storage.Written.Clear();

        var created = await service.CreateAsync(StoreId, new ThemeDesignCreateRequest { Base = "soft", Title = "Acme", DryRun = true }, Ct);
        var copied = await service.CreateAsync(StoreId, new ThemeDesignCreateRequest { CopyOf = Name, DryRun = true }, Ct);
        var chosen = await service.SaveChoiceAsync(StoreId, new ThemeDesignChoiceSaveRequest { Name = "classic", DryRun = true }, Ct);
        var reset = await service.ResetLookAsync(StoreId, Name, saved.SourcesHash, dryRun: true, Ct);

        Assert.Equal(("sb-acme-2", "sb-acme-2", true), (created.Theme, created.Choice, created.Stale));
        Assert.NotEqual(Name, copied.Theme);
        Assert.Equal("classic", chosen.Choice);
        Assert.Equal(Sources["assets/presets/sb-acme.json"], reset.Files["assets/presets/sb-acme.json"]);
        Assert.Empty(_storage.Written);

        await service.DeleteAsync(StoreId, Name, saved.SourcesHash, Ct);
        _storage.Written.Clear();

        Assert.Equal(Name, (await service.RestoreAsync(StoreId, Name, dryRun: true, Ct)).Theme);
        Assert.Empty(_storage.Written);
        Assert.Equal(Name, (await service.GetSourcesAsync(StoreId, Name, Ct)).Deleted.Theme);
    }

    [Fact]
    public async Task DryRuns_OfASaveAndARenaming_RefuseWhatTheCallsWould_AndWriteNothing()
    {
        _store.Settings.Add(new ObjectSettingEntry(ModuleConstants.Settings.StoreLevelSettings.DesignLimit) { Value = 1 });
        await PutLiveDesignAsync();
        var service = CreateService();
        var other = new ThemeDesignSourcesSaveRequest { Theme = "sb-other", Files = ThemeDesignFiles.RenameDesign(Sources, Name, "sb-other"), BaseHash = string.Empty, DryRun = true };

        var pastLimit = await Assert.ThrowsAsync<ThemeValidationException>(() => service.SaveSourcesAsync(StoreId, other, Ct));
        Assert.Contains(ModuleConstants.Settings.StoreLevelSettings.DesignLimit.Name, Assert.Single(pastLimit.Errors));

        var edited = SourcesRequest(ThemeDesignFiles.ComputeSourcesHash(Sources), "$a: 1;");
        edited.DryRun = true;
        Assert.True((await service.SaveSourcesAsync(StoreId, edited, Ct)).Stale);
        Assert.Equal("Acme", (await service.RenameAsync(StoreId, new ThemeDesignRenameRequest { Theme = Name, Title = "Acme", DryRun = true }, Ct)).Title);
        Assert.Empty(_storage.Written);

        await service.DeleteAsync(StoreId, Name, ThemeDesignFiles.ComputeSourcesHash(Sources), Ct);
        _storage.Written.Clear();
        await Assert.ThrowsAsync<ThemeValidationException>(() => service.SaveSourcesAsync(StoreId, edited, Ct));
        await Assert.ThrowsAsync<ThemeValidationException>(() =>
            service.RenameAsync(StoreId, new ThemeDesignRenameRequest { Theme = Name, Title = "Acme", DryRun = true }, Ct));
        Assert.Empty(_storage.Written);
    }

    [Fact]
    public async Task SaveSources_QueryNamesAnotherDesignThanTheBody_AnswersBadRequestAndWritesNothing()
    {
        await OpenThemeAsync();
        var controller = CreateController(CreateService());

        var result = await controller.SaveSources(StoreId, SourcesRequest(), "sb-other", Ct);

        var error = JObject.FromObject(Assert.IsType<BadRequestObjectResult>(result.Result).Value!).Value<string>("error");
        Assert.StartsWith("theme:", error, StringComparison.Ordinal);
        Assert.Empty(_storage.Written);
    }

    [Theory]
    [InlineData(null, StatusCodes.Status428PreconditionRequired)]
    [InlineData("", StatusCodes.Status412PreconditionFailed)]
    [InlineData("0123", StatusCodes.Status412PreconditionFailed)]
    public async Task DeleteAndReset_WithoutTheVersionHeld_AreRefusedAndWriteNothing(string baseHash, int status)
    {
        await PutLiveDesignAsync();
        var service = CreateService();
        await service.SaveSourcesAsync(StoreId, SourcesRequest(ThemeDesignFiles.ComputeSourcesHash(Sources), "$a: 1;"), Ct);
        _storage.Written.Clear();
        var controller = CreateController(service);

        var deleted = await controller.DeleteDesign(StoreId, baseHash, Name, Ct);
        var reset = await controller.ResetDesignLook(StoreId, baseHash, Name, Ct);

        Assert.Equal(status, Assert.IsType<ObjectResult>(deleted.Result).StatusCode);
        Assert.Equal(status, Assert.IsType<ObjectResult>(reset.Result).StatusCode);
        Assert.Empty(_storage.Written);
    }

    [Fact]
    public async Task LegacyDesign_LockLostInTheMove_RemovesNothingAndTheNextWriteFinishesTheMove()
    {
        await PutLegacyDesignAsync();
        var service = CreateService();
        _storage.BeforeWrite = _ => _lock.LoseHeldLocks();

        await Assert.ThrowsAsync<DistributedLockLostException>(() =>
            service.RenameAsync(StoreId, new ThemeDesignRenameRequest { Theme = Name, Title = "Acme spring" }, Ct));

        _storage.BeforeWrite = null;
        Assert.Contains(_storage.Files.Keys, x => x.Contains("/design/sb-acme/", StringComparison.Ordinal));
        Assert.True(_storage.Files.ContainsKey(Theme("design/sources.json")));
        await service.RenameAsync(StoreId, new ThemeDesignRenameRequest { Theme = Name, Title = "Acme spring" }, Ct);
        Assert.Equal(Sources, (await service.GetSourcesAsync(StoreId, Ct)).Files);
        Assert.False(_storage.Files.ContainsKey(Theme("design/sources.json")));
    }

    [Fact]
    public async Task PublishAsync_DesignDeletedSinceTheStatusReviewed_IsRefusedUntilTheStatusIsReadAgain()
    {
        await PutLiveDesignAsync();
        var catalog = await SaveCatalogAsync();
        var service = CreateService();
        await service.RenameAsync(StoreId, new ThemeDesignRenameRequest { Theme = Name, Title = "Acme winter" }, Ct);
        var publisher = CreatePublisher();
        var reviewed = await publisher.GetStatusAsync(StoreId, Ct);

        await service.DeleteAsync(StoreId, Name, ThemeDesignFiles.ComputeSourcesHash(Sources), Ct);

        await Assert.ThrowsAsync<SiteBuilderContentConflictException>(() => publisher.PublishAsync(StoreId, catalog, reviewed.DraftVersions, null, Ct));
        Assert.True(_storage.Files.ContainsKey(Theme("design/sb-acme/sources.json")));
        Assert.Null((await publisher.GetStatusAsync(StoreId, Ct)).Publication);

        await publisher.PublishAsync(StoreId, catalog, (await publisher.GetStatusAsync(StoreId, Ct)).DraftVersions, null, Ct);
        Assert.False(_storage.Files.ContainsKey(Theme("design/sb-acme/sources.json")));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CreateAsync_CopyWhoseLongerNameTakesAFileOverItsLimit_IsRefusedAndWritesNothing(bool dryRun)
    {
        await SaveCatalogAsync();
        var service = CreateService();
        var rule = """html[data-design="sb-acme"] { color: red; }""";
        await service.SaveSourcesAsync(StoreId, SourcesRequest(tokens: rule + $"/*{new string('x', ThemeDesignFiles.MaxFileSize - rule.Length - 4)}*/"), Ct);
        _storage.Written.Clear();

        var exception = await Assert.ThrowsAsync<ThemeValidationException>(() =>
            service.CreateAsync(StoreId, new ThemeDesignCreateRequest { CopyOf = Name, DryRun = dryRun }, Ct));

        Assert.Contains("designs/sb-sb-acme-copy/_tokens.scss", Assert.Single(exception.Errors), StringComparison.Ordinal);
        Assert.Empty(_storage.Written);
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
            fileExtensions ?? TestServices.FileExtensions(), NullLogger<ThemeDesignService>.Instance, new SchemaCatalogService(_storageFactory));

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

    private static async Task<ThemePreview> GetPreviewAsync(ThemeDesignController controller, string theme)
    {
        var links = TestServices.PreviewAccess(storeRequestValidator: RequestValidators.Stores(StoreId));
        var response = await controller.GetPreview(StoreId, await CreateThemeLinkAsync(links, theme), links, Ct);

        return Assert.IsType<ThemePreview>(Assert.IsType<OkObjectResult>(response.Result).Value);
    }

    private static async Task<string> CreateThemeLinkAsync(ISiteBuilderPreviewAccessService links, string theme) =>
        (await links.CreateThemeLinkAsync(new PreviewThemeLinkOperationRequest { StoreId = StoreId, Theme = theme }, null, Ct)).Value.Link;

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
        await storage.WriteAsync(ThemeDesignFiles.GetSourcesFile(Name), ThemeDesignState.SerializeSources(Sources));
        await storage.WriteAsync(ThemeDesignFiles.GetBuildFile(Name), ThemeDesignState.SerializeBuild(Css, LiveBuild()));
        _storage.Written.Clear();
    }

    // a theme of before its several designs: the one design in two files of the design folder, its name in the sources
    private async Task PutLegacyDesignAsync()
    {
        var storage = await OpenThemeAsync();
        var sources = new JObject { ["name"] = Name, ["title"] = "Acme", ["base"] = "soft", ["files"] = JObject.FromObject(Sources) };
        await storage.WriteAsync(ThemeDesignFiles.LegacySourcesFile, sources.ToString(Newtonsoft.Json.Formatting.None));
        await storage.WriteAsync(ThemeDesignFiles.LegacyBuildFile, ThemeDesignState.SerializeBuild(Css, LiveBuild()));
        _storage.Written.Clear();
    }

    private static ThemeDesignBuild LiveBuild() =>
        new() { SourcesHash = ThemeDesignFiles.ComputeSourcesHash(Sources), CssHash = ThemeDesignFiles.ComputeHash(Css), BuiltWith = FrontendVersion };

    private Task<string> SaveCatalogAsync() =>
        new SchemaCatalogService(_storageFactory).SaveAsync(StoreId,
            $$"""{ "hash": "abc12345", "sections": {}, "blocks": {}, "shared": {}, "theme": { "frontendVersion": "{{FrontendVersion}}", "designs": ["classic", "soft"], "examples": { "soft": {{Example}} } } }""",
            Ct);

    private static string Example => JObject.FromObject(new Dictionary<string, string>
    {
        ["assets/presets/sb-example.json"] = """{ "primary": "#112233" }""",
        ["assets/presets/sb-example.dark.json"] = """{ "primary": "#445566" }""",
        ["designs/sb-example/index.scss"] = """html[data-design="sb-example"] { color: red; }""",
    }).ToString(Newtonsoft.Json.Formatting.None);

    private static ThemeDesignSourcesSaveRequest SourcesRequest(string baseHash = "", string tokens = null)
    {
        var files = new Dictionary<string, string>(Sources);
        if (tokens != null)
        {
            files["designs/sb-acme/_tokens.scss"] = tokens;
        }

        return new() { Theme = Name, Files = files, BaseHash = baseHash };
    }

    private static ThemeDesignSourcesSaveRequest DeleteRequest(string baseHash) =>
        new() { Files = new Dictionary<string, string>(), BaseHash = baseHash };

    private static ThemeDesignCssSaveRequest CssRequest(string sourcesHash, string builtWith = FrontendVersion, string css = Css) =>
        new() { Css = css, SourcesHash = sourcesHash, BuiltWith = builtWith };

    private static List<string> GetErrors(BadRequestObjectResult result) =>
        JObject.FromObject(result.Value!)["errors"]!.Values<string>().ToList();

    private static string Theme(string path) => $"sitebuilder/{StoreId}/default/{path}";
}
