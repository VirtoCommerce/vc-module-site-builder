using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Newtonsoft.Json.Linq;
using VirtoCommerce.SiteBuilder.Core;
using VirtoCommerce.SiteBuilder.Core.Events;
using VirtoCommerce.SiteBuilder.Core.GitContent;
using VirtoCommerce.SiteBuilder.Core.History;
using VirtoCommerce.SiteBuilder.Core.Models;
using VirtoCommerce.SiteBuilder.Core.Theme;
using VirtoCommerce.SiteBuilder.Data.Services;
using VirtoCommerce.SiteBuilder.Data.Theme;
using VirtoCommerce.SiteBuilder.Data.Validation;
using VirtoCommerce.SiteBuilder.Web.Controllers.Api;
using VirtoCommerce.Platform.Core.Common;
using Xunit;
using static VirtoCommerce.SiteBuilder.Core.ModuleConstants.PageStatuses;
using Fakes = VirtoCommerce.SiteBuilder.Tests.PublishedRenameContentPreservationTests;
using Permissions = VirtoCommerce.SiteBuilder.Core.ModuleConstants.Security.Permissions;

namespace VirtoCommerce.SiteBuilder.Tests;

public class DesignerSaveTests
{
    private const string Catalog = "abc12345";
    private const string Header = "default/sections/header-group.json";
    private const string Rules = "default/config/template_rules.json";
    private const string Template = "default/templates/product.json";
    private const string Published = """{"settings":{},"content":[]}""";
    private const string Edited = """{"settings":{"name":"Home"},"content":[{"id":"a","type":"text"}]}""";
    private const string HeaderFile = "{\n  \"content\": [\n    { \"id\": \"h\", \"type\": \"site-header\", \"since\": \"2026-10-16T12:00:00Z\" }\n  ]\n}";
    private const string RulesFile = """{ "version": 2, "conditions": [] }""";

    private readonly FakeBlobStorage _live = new();
    private readonly Fakes.FakeGroupedPageService _pages = new();
    private readonly RecordingContentHistory _history = new();
    private readonly InProcessDistributedLock _lock = new();
    private readonly ThemeStorageFactory _themes;

    public DesignerSaveTests()
    {
        _themes = new ThemeStorageFactory(_live.StoreService, _live, _live, _live, TestServices.ThemeMigration());
        _pages.SeedGroup(new GroupedSiteBuilderPage { Id = "g1", StoreId = "s1", Pages = [new SiteBuilderPage { Id = "p1", StoreId = "s1", Status = ModuleConstants.PageStatuses.Published }] });
        _pages.SeedContent("p1", Published);
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task SaveDesignerChanges_PageAndThemeFiles_WritesThemAllAsOneCommit()
    {
        var catalog = await SaveCatalogAsync();
        // Saving over an existing draft: the content service raises no grouped event, so the writer announces the page.
        SeedPageDraft();
        _pages.SeedContent("p2", Published);
        var github = new GitHubScript(
            ("GET", "repos/acme/site-s1/git/ref/heads/main", (_, _) => GitHubScript.Json("""{ "object": { "sha": "1111111111111111111111111111111111111111" } }""")),
            ("GET", "repos/acme/site-s1/git/commits/1111111111111111111111111111111111111111", (_, _) => GitHubScript.Json("""{ "tree": { "sha": "t0" } }""")),
            ("POST", "repos/acme/site-s1/git/trees", (_, body) =>
            {
                Assert.Equal(
                    [("database-pages/g1.json", Edited), ($"theme/{Header}", HeaderFile), ($"theme/{Rules}", RulesFile)],
                    JObject.Parse(body!)["tree"]!.Select(x => (x["path"]!.Value<string>(), x["content"]!.Value<string>())));
                return GitHubScript.Json("""{ "sha": "t1" }""", HttpStatusCode.Created);
            }),
            ("POST", "repos/acme/site-s1/git/commits", (_, body) =>
            {
                Assert.EndsWith("VC-Save: save-0001", JObject.Parse(body!)["message"]?.Value<string>());
                return GitHubScript.Json("""{ "sha": "2222222222222222222222222222222222222222" }""", HttpStatusCode.Created);
            }),
            ("PATCH", "repos/acme/site-s1/git/refs/heads/main", (_, _) => GitHubScript.Json("{}")));
        var controller = Builder(history: SiteHistories.Create(github, _themes, _pages));
        controller.HttpContext.Request.Headers[ModuleConstants.Headers.SaveId] = "save-0001";

        var result = await controller.SaveDesignerChanges("s1", Save(DatabasePage(), (Header, HeaderFile), (Rules, RulesFile)), catalog);

        github.AssertDone();
        var body = PlatformJson.ParseBody(result.Result);
        Assert.Equal("save-0001", (string)body["saveId"]);
        Assert.Equal(SiteBuilderContentVersion.Create(await _pages.GetByIdAsync("g1"), Edited), (string)body["eTag"]);
        Assert.Equal(Edited, await DraftAsync());
        // The history tells the published version by its bytes, so the files stay as they were sent.
        Assert.Equal(HeaderFile, _live.Files[Theme($"{Header}-draft")]);
        Assert.Equal(RulesFile, _live.Files[Theme($"{Rules}-draft")]);
        Assert.Single(_live.Events.OfType<SiteBuilderPageChangedEvent>());
        Assert.Equal([Header, Rules], _live.Events.OfType<SiteBuilderContentChangedEvent>().Single().ChangedEntries.Select(x => x.NewEntry.Path));
    }

    [Fact]
    public async Task SaveDesignerChanges_OldPage_KeepsItsSettingsAsSent()
    {
        const string oldPage = """{"settings":{"type":"settings","name":"About","header":"About us","hideBreadcrumbs":true},"content":[{"id":"a","type":"text"}]}""";
        var page = DatabasePage();
        page.Content = oldPage;

        await Builder().SaveDesignerChanges("s1", Save(page));

        Assert.Equal(oldPage, await DraftAsync());
    }

    [Fact]
    public async Task SaveDesignerChanges_Saved_RecordsOneVersionWithEveryPart()
    {
        var catalog = await SaveCatalogAsync();
        await Builder().SaveDesignerChanges("s1", Save(DatabasePage(), (Header, HeaderFile)), catalog);

        var (storeId, record) = Assert.Single(_history.Records);
        Assert.Equal("s1", storeId);
        Assert.Equal(ModuleConstants.GitHistory.SavedSummary, record.Description);
        Assert.Equal("alice", record.UserName);
        Assert.Equal([("page:g1", Edited), ($"theme:{Header}", HeaderFile)], record.Entries.Select(x => (x.Item.ToString(), x.Content)));
    }

    [Fact]
    public async Task SaveDesignerChanges_PageSavedSinceRead_ReturnsPreconditionFailedAndWritesNothing()
    {
        var catalog = await SaveCatalogAsync();
        var stale = DatabasePage();
        stale.ETag = SiteBuilderContentVersion.Create(new GroupedSiteBuilderPage { Id = "other" }, Published);

        var result = await Builder().SaveDesignerChanges("s1", Save(stale, (Header, HeaderFile)), catalog);

        Assert.Equal(StatusCodes.Status412PreconditionFailed, Assert.IsType<ObjectResult>(result.Result).StatusCode);
        AssertNothingWritten();
    }

    [Fact]
    public async Task SaveDesignerChanges_ThemeFileSavedSinceRead_ReturnsPreconditionFailedAndWritesNothing()
    {
        var catalog = await SaveCatalogAsync();
        _live.Files[Theme(Rules)] = RulesFile;
        var request = Save(DatabasePage(), (Header, HeaderFile), (Rules, """{ "version": 2, "conditions": [ { "mine": true } ] }"""));
        _live.Files[Theme($"{Rules}-draft")] = """{ "version": 2, "conditions": [ { "theirs": true } ] }""";

        var result = await Builder().SaveDesignerChanges("s1", request, catalog);

        Assert.Equal(StatusCodes.Status412PreconditionFailed, Assert.IsType<ObjectResult>(result.Result).StatusCode);
        Assert.Equal("""{ "version": 2, "conditions": [ { "theirs": true } ] }""", _live.Files[Theme($"{Rules}-draft")]);
        Assert.False(_live.Files.ContainsKey(Theme($"{Header}-draft")));
        Assert.Equal(Published, await DraftAsync());
        Assert.Empty(_live.Events.OfType<SiteBuilderContentChangedEvent>());
        Assert.Empty(_history.Records);
    }

    [Fact]
    public async Task SaveDesignerChanges_ThemeFileWithoutVersion_ReturnsPreconditionRequiredAndWritesNothing()
    {
        var request = Save(DatabasePage(), (Header, HeaderFile), (Rules, RulesFile));
        request.ThemeFiles[1].ETag = null;

        var result = await Builder().SaveDesignerChanges("s1", request);

        Assert.Equal(StatusCodes.Status428PreconditionRequired, Assert.IsType<ObjectResult>(result.Result).StatusCode);
        AssertNothingWritten();
    }

    [Fact]
    public async Task SaveDesignerChanges_ThemeFileVersionNotOneTheServerGives_ReturnsBadRequest()
    {
        var catalog = await SaveCatalogAsync();
        var request = Save(null, (Header, HeaderFile));
        request.ThemeFiles[0].ETag = "\"v1\"";

        Assert.IsType<BadRequestObjectResult>((await Builder().SaveDesignerChanges("s1", request, catalog)).Result);
        AssertNothingWritten();
    }

    [Fact]
    public async Task SaveDesignerChanges_PageVersionNotOneTheServerGives_ReturnsBadRequest()
    {
        var catalog = await SaveCatalogAsync();
        var page = DatabasePage();
        page.ETag = "\"v1\"";

        var result = await Builder().SaveDesignerChanges("s1", Save(page, (Header, HeaderFile)), catalog);

        Assert.Equal(SiteBuilderContentRules.VersionError, (string)PlatformJson.ParseBody(Assert.IsType<BadRequestObjectResult>(result.Result))["error"]);
        AssertNothingWritten();
    }

    [Theory]
    [InlineData("default/config/other.json", false, "\"default/config/other.json\" is in the theme's config folder")]
    [InlineData("default/templates/product.json/", false, "has an empty or \".\" name")]
    [InlineData("default/config/other.json", true, "\"default/config/other.json\" is in the theme's config folder")]
    public async Task SaveDesignerChanges_PathRefusedWithAVersionNoReadReturns_AnswersThePathFirst(string path, bool onThePage, string error)
    {
        var catalog = await SaveCatalogAsync();
        var request = Save(DatabasePage(), (path, "{}"));
        if (onThePage)
        {
            request.Page.ETag = "\"v1\"";
        }
        else
        {
            request.ThemeFiles[0].ETag = "\"v1\"";
        }

        var result = await Builder().SaveDesignerChanges("s1", request, catalog);

        Assert.Contains(error, (string)PlatformJson.ParseBody(Assert.IsType<BadRequestObjectResult>(result.Result))["error"]);
        AssertNothingWritten();
    }

    [Fact]
    public async Task SaveDesignerChanges_ThemeFilesAtTheirVersions_SavesThemAndReturnsTheirNewVersions()
    {
        var catalog = await SaveCatalogAsync();
        _live.Files[Theme(Header)] = "live header";
        _live.Files[Theme($"{Rules}-draft")] = "rules draft";

        var result = await Builder().SaveDesignerChanges("s1", Save(null, (Header, HeaderFile), (Rules, RulesFile)), catalog);

        Assert.Equal(HeaderFile, _live.Files[Theme($"{Header}-draft")]);
        Assert.Equal(RulesFile, _live.Files[Theme($"{Rules}-draft")]);
        var versions = PlatformJson.ParseBody(result.Result)["themeFiles"]!.Select(x => (x.Value<string>("path"), x.Value<string>("eTag")));
        Assert.Equal([(Header, ETagOf(Header)), (Rules, ETagOf(Rules))], versions);

        var again = await Builder().SaveDesignerChanges("s1", new DesignerSaveRequest
        {
            ThemeFiles = [new DesignerSaveFile { Path = Header, Content = "{ \"content\": [] }", ETag = versions.First().Item2 }],
        }, catalog);

        Assert.IsType<OkObjectResult>(again.Result);
        Assert.Equal("{ \"content\": [] }", _live.Files[Theme($"{Header}-draft")]);
    }

    [Fact]
    public async Task SaveDesignerChanges_NewThemeFile_IsSavedAtTheVersionOfAFileThatDoesNotExist()
    {
        var catalog = await SaveCatalogAsync();
        const string template = """{ "settings": {}, "content": [] }""";
        var absent = (string)PlatformJson.ParseBody((await Builder().GetDesignerThemeFile("s1", Template)).Result)["eTag"];

        var created = await Builder().SaveDesignerChanges("s1", new DesignerSaveRequest
        {
            ThemeFiles = [new DesignerSaveFile { Path = Template, Content = template, ETag = absent }],
        }, catalog);

        Assert.IsType<OkObjectResult>(created.Result);
        Assert.Equal(template, _live.Files[Theme($"{Template}-draft")]);

        var second = await Builder().SaveDesignerChanges("s1", new DesignerSaveRequest
        {
            ThemeFiles = [new DesignerSaveFile { Path = Template, Content = """{ "settings": { "name": "Other" }, "content": [] }""", ETag = absent }],
        }, catalog);

        Assert.Equal(StatusCodes.Status412PreconditionFailed, Assert.IsType<ObjectResult>(second.Result).StatusCode);
        Assert.Equal(template, _live.Files[Theme($"{Template}-draft")]);
    }

    [Fact]
    public async Task SaveDesignerChanges_SameContentRetriedAfterItWasSaved_IsNotAConflict()
    {
        var catalog = await SaveCatalogAsync();
        var request = Save(null, (Header, HeaderFile));
        await Builder().SaveDesignerChanges("s1", request, catalog);

        var retried = await Builder().SaveDesignerChanges("s1", request, catalog);

        Assert.IsType<OkObjectResult>(retried.Result);
        Assert.Equal(HeaderFile, _live.Files[Theme($"{Header}-draft")]);
    }

    [Fact]
    public async Task RestoreVersion_WritesTheThemeFilesWhateverTheyHoldNow()
    {
        _live.Files[Theme($"{Header}-draft")] = "edited since";

        await TestServices.Designer(_history, themeDrafts: new ThemeDraftService(_themes, _lock, _live, NullLogger<ThemeDraftService>.Instance), pages: _pages)
            .RestoreAsync(new ContentRestoreCommand
            {
                StoreId = "s1",
                SaveId = "restore-0001",
                VersionId = "1234567",
                Contents = new Dictionary<HistoryItem, string> { [new HistoryItem(HistoryItemType.Theme, Header)] = HeaderFile },
            }, new ClaimsPrincipal(new ClaimsIdentity()), Ct);

        Assert.Equal(HeaderFile, _live.Files[Theme($"{Header}-draft")]);
    }

    [Fact]
    public async Task GetDesignerThemeFile_ReadsTheDraftElseWhatIsLiveWithTheVersionItsSaveSends()
    {
        _live.Files[Theme(Header)] = "live header";
        _live.Files[Theme(Rules)] = "live rules";
        _live.Files[Theme($"{Rules}-draft")] = RulesFile;

        var header = PlatformJson.ParseBody((await Builder().GetDesignerThemeFile("s1", Header)).Result);
        var rules = PlatformJson.ParseBody((await Builder().GetDesignerThemeFile("s1", Rules)).Result);
        var none = PlatformJson.ParseBody((await Builder().GetDesignerThemeFile("s1", Template)).Result);

        Assert.Equal(("live header", ETagOf(Header)), ((string)header["content"], (string)header["eTag"]));
        Assert.Equal((RulesFile, ETagOf(Rules)), ((string)rules["content"], (string)rules["eTag"]));
        Assert.Null(none["content"]);
        Assert.True(SiteBuilderContentVersion.IsWellFormed((string)none["eTag"]));
        Assert.NotEqual(SiteBuilderContentVersion.CreateForThemeFile("s1", Template, ""), (string)none["eTag"]);
    }

    [Fact]
    public async Task GetDesignerThemeFile_StoreUserDoesNotWorkIn_ReturnsForbidBeforeBadRequest()
    {
        var result = await Builder(new FakeAuthorizationService("s2", Permissions.Read)).GetDesignerThemeFile("s1", "default/../x.json");

        Assert.IsType<ForbidResult>(result.Result);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("default/../x.json")]
    [InlineData("default/snapshots/current.json")]
    public async Task GetDesignerThemeFile_PathTheBuilderDoesNotSave_ReturnsBadRequest(string path)
    {
        Assert.IsType<BadRequestObjectResult>((await Builder().GetDesignerThemeFile("s1", path)).Result);
    }

    [Theory]
    [InlineData("default/agent-test.json")]
    [InlineData("default/sections/x.json")]
    public async Task GetDesignerThemeFile_JsonFileTheBuilderDoesNotRead_ReturnsBadRequest(string path)
    {
        _live.Files[Theme($"{path}-draft")] = "{}";

        Assert.IsType<BadRequestObjectResult>((await Builder().GetDesignerThemeFile("s1", path)).Result);
    }

    [Theory]
    [InlineData("default/agent-test.json")]
    [InlineData("default/x/bar.json")]
    [InlineData("default/sections/x.json")]
    [InlineData("default/content/templates/product.json")]
    [InlineData("default/templates/x/product.json")]
    [InlineData("default/templates/Product.json")]
    [InlineData("default/Templates/product.json")]
    [InlineData("default/custom-sections/a/custom-x.json")]
    public async Task SaveDesignerChanges_JsonFileTheBuilderDoesNotRead_ReturnsBadRequestNamingItAndWritesNothing(string path)
    {
        var catalog = await SaveCatalogAsync();

        var result = await Builder().SaveDesignerChanges("s1", Save(null, (Header, HeaderFile), (path, "{}")), catalog);

        Assert.Contains($"\"{path}\"", (string)PlatformJson.ParseBody(Assert.IsType<BadRequestObjectResult>(result.Result))["error"]);
        AssertNothingWritten();
    }

    [Theory]
    [InlineData("default/agent-test.json")]
    [InlineData("default/sections/x.json")]
    public async Task DiscardDesignerChanges_JsonFileTheBuilderDoesNotRead_ReturnsBadRequestNamingItAndKeepsItsDraft(string path)
    {
        _live.Files[Theme($"{path}-draft")] = "{}";

        var result = await Builder().DiscardDesignerChanges("s1", Discard(null, path));

        Assert.Contains($"\"{path}\"", (string)PlatformJson.ParseBody(Assert.IsType<BadRequestObjectResult>(result.Result))["error"]);
        Assert.Equal("{}", _live.Files[Theme($"{path}-draft")]);
        Assert.Empty(_history.Records);
    }

    [Fact]
    public async Task SaveDesignerChanges_PageRefusedAfterTheThemeFiles_PutsTheirDraftsBack()
    {
        var catalog = await SaveCatalogAsync();
        _live.Files[Theme($"{Header}-draft")] = "saved before";
        _pages.SaveContentException = new SiteBuilderContentConflictException();

        var result = await Builder().SaveDesignerChanges("s1", Save(DatabasePage(), (Header, HeaderFile), (Rules, RulesFile)), catalog);

        Assert.Equal(StatusCodes.Status412PreconditionFailed, Assert.IsType<ObjectResult>(result.Result).StatusCode);
        Assert.Equal("saved before", _live.Files[Theme($"{Header}-draft")]);
        Assert.False(_live.Files.ContainsKey(Theme($"{Rules}-draft")));
        Assert.Empty(_live.Events.OfType<SiteBuilderContentChangedEvent>());
        Assert.Empty(_history.Records);
    }

    [Fact]
    public async Task SaveDesignerChanges_ThemeFileDoesNotFitTheCatalog_ReturnsBadRequestAndWritesNothing()
    {
        var catalog = await SaveCatalogAsync();
        const string carousel = """{ "content": [ { "id": "c", "type": "carousel" } ] }""";

        var result = await Builder().SaveDesignerChanges("s1", Save(DatabasePage(), (Header, carousel), (Rules, RulesFile)), catalog);

        var body = PlatformJson.ParseBody(Assert.IsType<BadRequestObjectResult>(result.Result));
        Assert.Contains("'carousel'", (string)body["errors"]!.Single());
        AssertNothingWritten();
    }

    [Fact]
    public async Task SaveDesignerChanges_SameFileInTwoThemes_ChecksEachAgainstTheCatalog()
    {
        var catalog = await SaveCatalogAsync();
        const string carousel = """{ "content": [ { "id": "c", "type": "carousel" } ] }""";

        var result = await Builder().SaveDesignerChanges("s1",
            Save(DatabasePage(), (Header, HeaderFile), ("other/sections/header-group.json", carousel)), catalog);

        Assert.IsType<BadRequestObjectResult>(result.Result);
        AssertNothingWritten();
    }

    [Theory]
    [InlineData(" x")]
    [InlineData(" {}")]
    public async Task SaveDesignerChanges_ThemeFileWithTextAfterTheDocument_ReturnsBadRequestAndWritesNothing(string tail)
    {
        var catalog = await SaveCatalogAsync();

        var result = await Builder().SaveDesignerChanges("s1", Save(DatabasePage(), (Header, HeaderFile + tail)), catalog);

        Assert.IsType<BadRequestObjectResult>(result.Result);
        AssertNothingWritten();
    }

    [Fact]
    public async Task SaveDesignerChanges_ThemeFilesWithoutCatalogHash_ReturnsBadRequestAndWritesNothing()
    {
        await SaveCatalogAsync();

        var result = await Builder().SaveDesignerChanges("s1", Save(DatabasePage(), (Header, HeaderFile), (Rules, RulesFile)));

        var body = PlatformJson.ParseBody(Assert.IsType<BadRequestObjectResult>(result.Result));
        Assert.Contains("catalogHash", (string)body["error"]);
        AssertNothingWritten();
    }

    [Fact]
    public async Task SaveDesignerChanges_ThemeFileWithoutCatalogHashAndPermission_IsForbidden()
    {
        var others = new[] { Permissions.Read, Permissions.Update, Permissions.Templates };

        var result = await Builder(new FakeAuthorizationService("s1", others)).SaveDesignerChanges("s1", Save(null, (Header, HeaderFile)));

        Assert.IsType<ForbidResult>(result.Result);
    }

    [Theory]
    [InlineData("""{ "id": "a", "type": "announcement-bar", "background": "#ff0000" }""", "'a' has a value in 'background' the storefront does not have, '#ff0000'")]
    [InlineData("""{ "id": "a", "type": "announcement-bar", "height": "huge" }""", "'a' has a value in 'height' the storefront does not have, 'huge'")]
    [InlineData("""{ "id": "a", "type": "announcement-bar", "height": "" }""", "'a' has no value in 'height', which the storefront requires")]
    [InlineData("""{ "id": "a", "type": "announcement-bar", "slides": [ { "color": "color_primary_500" }, { "color": "red" } ] }""", "'a' has a value in 'slides[1].color' the storefront does not have, 'red'")]
    [InlineData("""{ "id": "a", "type": "announcement-bar", "blocks": [ { "id": "b", "type": "badge", "tone": { "color": "red" } } ] }""", "'b' has a value in 'tone.color' the storefront does not have, 'red'")]
    public async Task SaveDesignerChanges_ValueTheCatalogDoesNotHave_ReturnsBadRequestNamingTheFieldAndWritesNothing(string section, string error)
    {
        var catalog = await SaveValueCatalogAsync();

        var result = await Builder().SaveDesignerChanges("s1", Save(DatabasePage(), (Header, $$"""{ "content": [ {{section}} ] }""")), catalog);

        var body = PlatformJson.ParseBody(Assert.IsType<BadRequestObjectResult>(result.Result));
        Assert.Equal($"sections/header-group.json: {error}", (string)body["errors"]!.Single());
        AssertNothingWritten();
    }

    [Fact]
    public async Task SaveDesignerChanges_OptionThatLooksLikeADate_IsTheValueBothSidesHold()
    {
        const string ends = "2026-12-31T23:59:59+02:00";
        var catalogs = new SchemaCatalogService(_themes);
        var catalog = await catalogs.SaveAsync("s1", $$"""
            { "hash": "{{Catalog}}", "sections": { "announcement-bar": { "settings": [ { "id": "ends", "type": "select", "options": [ { "value": "{{ends}}" } ] } ] } }, "blocks": {}, "shared": {} }
            """, Ct);

        var result = await Builder().SaveDesignerChanges("s1", Save(DatabasePage(), (Header, $$"""{ "content": [ { "id": "a", "type": "announcement-bar", "ends": "{{ends}}" } ] }""")), catalog);

        Assert.IsType<OkObjectResult>(result.Result);
        Assert.Contains(ends, await catalogs.GetAsync("s1", catalog, Ct));
    }

    [Fact]
    public async Task SaveDesignerChanges_ValuesTheCatalogHas_SavesThem()
    {
        var catalog = await SaveValueCatalogAsync();
        const string header = """
            { "content": [
              { "id": "a", "type": "announcement-bar", "background": "color_primary_500", "height": "small",
                "slides": [ { "color": "color_neutral_900" }, { "color": null } ],
                "blocks": [ { "id": "b", "type": "badge", "tone": { "color": "color_primary_500" } } ] },
              { "id": "e", "type": "announcement-bar", "background": "", "height": "auto" }
            ] }
            """;

        var result = await Builder().SaveDesignerChanges("s1", Save(null, (Header, header)), catalog);

        Assert.IsType<OkObjectResult>(result.Result);
        Assert.Equal(header, _live.Files[Theme($"{Header}-draft")]);
    }

    [Fact]
    public async Task SaveDesignerChanges_ThemeFilesFitTheCatalog_SavesThem()
    {
        var catalog = await SaveCatalogAsync();

        var result = await Builder().SaveDesignerChanges("s1", Save(null, (Header, HeaderFile), (Rules, RulesFile)), catalog);

        Assert.IsType<OkObjectResult>(result.Result);
        Assert.Equal(HeaderFile, _live.Files[Theme($"{Header}-draft")]);
    }

    [Theory]
    [InlineData("default/config/other.json")]
    [InlineData("default/../x.json")]
    [InlineData("header-group.json")]
    public async Task SaveDesignerChanges_PathTheBuilderDoesNotSave_ReturnsBadRequestAndWritesNothing(string path)
    {
        var catalog = await SaveCatalogAsync();

        var result = await Builder().SaveDesignerChanges("s1", Save(DatabasePage(), (Header, HeaderFile), (path, "{}")), catalog);

        Assert.IsType<BadRequestObjectResult>(result.Result);
        AssertNothingWritten();
    }

    [Theory]
    [InlineData(Template, Permissions.Templates)]
    [InlineData(Rules, Permissions.Templates)]
    [InlineData(Header, Permissions.Theme)]
    public async Task SaveDesignerChanges_ThemeFile_RequiresThePermissionThatEditsIt(string part, string permission)
    {
        var catalog = await SaveCatalogAsync();
        var request = Save(null, (part, """{ "content": [] }"""));
        var others = new[] { Permissions.Read, Permissions.Update, Permissions.Templates, Permissions.Theme }.Where(x => x != permission).ToArray();

        var refused = await Builder(new FakeAuthorizationService("s1", others)).SaveDesignerChanges("s1", request, catalog);

        Assert.IsType<ForbidResult>(refused.Result);
        AssertNothingWritten();

        var saved = await Builder(new FakeAuthorizationService("s1", Permissions.Read, permission)).SaveDesignerChanges("s1", request, catalog);

        Assert.IsType<OkObjectResult>(saved.Result);
    }

    [Fact]
    public async Task SaveDesignerChanges_StoreUserDoesNotWorkIn_ReturnsForbidBeforeBadRequest()
    {
        var result = await Builder(new FakeAuthorizationService("s2", Permissions.Read, Permissions.Update)).SaveDesignerChanges("s1", new DesignerSaveRequest());

        Assert.IsType<ForbidResult>(result.Result);
    }

    [Fact]
    public async Task SaveDesignerChanges_PageOfAnotherStore_ReturnsForbidBeforeBadRequest()
    {
        _pages.SeedGroup(new GroupedSiteBuilderPage { Id = "other", StoreId = "s2", Pages = [] });
        var page = new DesignerSavePage { GroupId = "other", ETag = DatabasePage().ETag, Content = Edited };

        var result = await Builder().SaveDesignerChanges("s1", Save(page, ("default/../x.json", "{}")));

        Assert.IsType<ForbidResult>(result.Result);
        AssertNothingWritten();
    }

    [Fact]
    public async Task SaveDesignerChanges_UnknownPage_ReturnsNotFound()
    {
        var page = new DesignerSavePage { GroupId = "gone", ETag = DatabasePage().ETag, Content = Edited };

        Assert.IsType<NotFoundResult>((await Builder().SaveDesignerChanges("s1", Save(page, (Header, HeaderFile)))).Result);
        AssertNothingWritten();
    }

    [Fact]
    public async Task SaveDesignerChanges_SnapshotOrCatalog_ReturnsBadRequestAndWritesNothing()
    {
        var catalog = await SaveCatalogAsync();

        var result = await Builder().SaveDesignerChanges("s1", Save(null, ("default/snapshots/current.json", "{}"), ("default/catalogs/x.json", "{}")), catalog);

        Assert.IsType<BadRequestObjectResult>(result.Result);
        AssertNothingWritten();
    }

    [Fact]
    public async Task DiscardDesignerChanges_PageOfAnotherStore_ReturnsForbidBeforeBadRequest()
    {
        _pages.SeedGroup(new GroupedSiteBuilderPage { Id = "other", StoreId = "s2", Pages = [] });

        var result = await Builder().DiscardDesignerChanges("s1", Discard(new DesignerSavePage { GroupId = "other" }, "default/../x.json"));

        Assert.IsType<ForbidResult>(result.Result);
    }

    [Fact]
    public async Task DiscardDesignerChanges_Discarded_AnswersTheSaveIdOnly()
    {
        _live.Files[Theme(Header)] = "live header";
        _live.Files[Theme($"{Header}-draft")] = HeaderFile;

        var result = await Builder().DiscardDesignerChanges("s1", Discard(null, Header));

        Assert.Equal(["saveId"], PlatformJson.ParseBody(result.Result).Properties().Select(x => x.Name));
    }

    [Fact]
    public async Task SaveDesignerChanges_PageWithoutVersion_ReturnsPreconditionRequired()
    {
        var page = DatabasePage();
        page.ETag = null;

        var result = await Builder().SaveDesignerChanges("s1", Save(page, (Header, HeaderFile)));

        Assert.Equal(StatusCodes.Status428PreconditionRequired, Assert.IsType<ObjectResult>(result.Result).StatusCode);
        AssertNothingWritten();
    }

    [Theory]
    [InlineData("""{"content":[]}""")]
    [InlineData("not json")]
    public async Task SaveDesignerChanges_PageOutsideItsEnvelope_ReturnsBadRequest(string content)
    {
        var catalog = await SaveCatalogAsync();
        var page = DatabasePage();
        page.Content = content;

        Assert.IsType<BadRequestObjectResult>((await Builder().SaveDesignerChanges("s1", Save(page, (Header, HeaderFile)), catalog)).Result);
        AssertNothingWritten();
    }

    [Fact]
    public async Task SaveDesignerChanges_Nothing_ReturnsBadRequest()
    {
        Assert.IsType<BadRequestObjectResult>((await Builder().SaveDesignerChanges("s1", new DesignerSaveRequest())).Result);
    }

    [Fact]
    public async Task SaveDesignerChanges_FilePageOfAStoreWithoutGit_WritesItsDraftWithTheThemeFiles()
    {
        var catalog = await SaveCatalogAsync();
        const string about = """{"settings":{"type":"settings","name":"About"},"content":[{"id":"a","type":"text"}]}""";
        var page = new DesignerSavePage { Path = "about.page", Type = "pages", Content = about };

        var result = await Builder().SaveDesignerChanges("s1", Save(page, (Header, HeaderFile)), catalog);

        Assert.IsType<OkObjectResult>(result.Result);
        Assert.Equal(JToken.Parse(about).ToString(), JToken.Parse(_live.Files[Page("about.page-draft")]).ToString());
        Assert.Equal(HeaderFile, _live.Files[Theme($"{Header}-draft")]);
        // The git flow keeps the page's history, so the record holds only the theme file.
        Assert.Equal([$"theme:{Header}"], Assert.Single(_history.Records).Record.Entries.Select(x => x.Item.ToString()));
    }

    [Fact]
    public async Task SaveDesignerChanges_TemplateNamedAsThePage_ReturnsBadRequest()
    {
        var catalog = await SaveCatalogAsync();
        var page = new DesignerSavePage { Path = Template, Type = "themes", Content = """{ "content": [] }""" };

        Assert.IsType<BadRequestObjectResult>((await Builder().SaveDesignerChanges("s1", Save(page), catalog)).Result);
    }

    [Fact]
    public async Task SaveDesignerChanges_BrandPaletteAndGroups_ArePublishedInTheSnapshot()
    {
        var catalog = await new SchemaCatalogService(_themes).SaveAsync("s1", $$"""
            {
              "hash": "{{Catalog}}",
              "sections": {
                "site-header": { "settings": [ { "id": "catalog_menu", "type": "menu" }, { "id": "icons_menu", "type": "menu" } ] },
                "announcement-bar": { "settings": [ { "id": "background", "type": "color-token" } ] },
                "site-footer": { "blocks": [ "footer-menu" ] }
              },
              "blocks": { "footer-menu": { "settings": [ { "id": "menu", "type": "menu" } ] } },
              "shared": {}
            }
            """, Ct);
        const string brand = """{ "logoUrl": "/logo.svg", "secondaryLogoUrl": "/logo-dark.svg", "faviconUrl": "/favicon.ico" }""";
        const string header = """
            { "content": [
              { "id": "h", "type": "site-header", "catalog_menu": "Main menu", "icons_menu": "icons" },
              { "id": "a", "type": "announcement-bar", "background": "color_primary_500" }
            ] }
            """;
        const string footer = """{ "content": [ { "id": "f", "type": "site-footer", "blocks": [ { "id": "m", "type": "footer-menu", "menu": "footer-links" } ] } ] }""";

        var saved = await Builder().SaveDesignerChanges("s1", Save(null,
            ("default/config/brand.json", brand),
            ("default/config/palette.json", """{ "color_primary_500": "#f99e24" }"""),
            ("default/config/palette.dark.json", """{ "color_primary_500": "#ffbb5b" }"""),
            (Header, header),
            ("default/sections/footer-group.json", footer)), catalog);
        var publication = await ThemePublisher().PublishAsync("s1", catalog, null, Ct);

        Assert.IsType<OkObjectResult>(saved.Result);
        var snapshot = JObject.Parse(_live.Files[Assert.Single(_live.Files.Keys, x => x.StartsWith(Theme($"default/snapshots/{publication}/")) && !x.EndsWith("/publication.json"))]);
        Assert.Equal(JObject.Parse(brand), snapshot["brand"], JToken.EqualityComparer);
        Assert.Equal(JObject.Parse("""{ "light": { "color_primary_500": "#f99e24" }, "dark": { "color_primary_500": "#ffbb5b" } }"""), snapshot["palette"], JToken.EqualityComparer);
        Assert.Equal(["h", "a"], snapshot["header"]!["content"]!.Select(x => x.Value<string>("id")));
        Assert.Equal("color_primary_500", snapshot["header"]!["content"]![1]!.Value<string>("background"));
        Assert.Equal("m", snapshot["footer"]!["content"]![0]!["blocks"]![0]!.Value<string>("id"));
        Assert.Equal(["footer-links", "icons", "Main menu"], snapshot["menus"]!.Values<string>());
        Assert.DoesNotContain(_live.Files.Keys, x => x.EndsWith("-draft"));
    }

    [Fact]
    public async Task DiscardDesignerChanges_PageAndThemeFiles_DiscardsThemAsOneVersion()
    {
        SeedPageDraft();
        _live.Files[Theme(Header)] = "live header";
        _live.Files[Theme($"{Header}-draft")] = HeaderFile;
        _live.Files[Theme(Rules)] = "live rules";
        _live.Files[Theme($"{Rules}-draft")] = RulesFile;
        var controller = Builder();
        controller.HttpContext.Request.Headers[ModuleConstants.Headers.SaveId] = "discard-0001";

        var result = await controller.DiscardDesignerChanges("s1", Discard(new DesignerSavePage { GroupId = "g1" }, Header, Rules));

        Assert.Equal("discard-0001", (string)PlatformJson.ParseBody(result.Result)["saveId"]);
        Assert.Equal(["p1"], (await _pages.GetByIdAsync("g1")).Pages.Select(x => x.Id));
        Assert.DoesNotContain(_live.Files.Keys, x => x.EndsWith("-draft"));
        Assert.Equal([Header, Rules], _live.Events.OfType<SiteBuilderContentChangedEvent>().Single().ChangedEntries.Select(x => x.NewEntry.Path));
        var (storeId, record) = Assert.Single(_history.Records);
        Assert.Equal("s1", storeId);
        Assert.Equal(ModuleConstants.GitHistory.DiscardedSummary, record.Description);
        Assert.Equal("discard-0001", record.SaveId);
        Assert.Equal([("page:g1", Published), ($"theme:{Header}", "live header"), ($"theme:{Rules}", "live rules")],
            record.Entries.Select(x => (x.Item.ToString(), x.Content)));
    }

    [Fact]
    public async Task DiscardDesignerChanges_PageOnly_RecordsItsPublishedContent()
    {
        SeedPageDraft();

        var result = await Builder().DiscardDesignerChanges("s1", Discard(new DesignerSavePage { GroupId = "g1" }));

        Assert.IsType<OkObjectResult>(result.Result);
        Assert.Equal([("page:g1", Published)], Assert.Single(_history.Records).Record.Entries.Select(x => (x.Item.ToString(), x.Content)));
    }

    [Fact]
    public async Task DiscardDesignerChanges_ThemeFileNeverPublished_DeletesItsDraftAndRecordsNothingForIt()
    {
        _live.Files[Theme(Header)] = "live header";
        _live.Files[Theme($"{Header}-draft")] = HeaderFile;
        _live.Files[Theme($"{Rules}-draft")] = RulesFile;

        var result = await Builder().DiscardDesignerChanges("s1", Discard(null, Header, Rules));

        Assert.IsType<OkObjectResult>(result.Result);
        Assert.DoesNotContain(_live.Files.Keys, x => x.EndsWith("-draft"));
        Assert.Equal("live header", _live.Files[Theme(Header)]);
        Assert.False(_live.Files.ContainsKey(Theme(Rules)));
        Assert.Equal([($"theme:{Header}", "live header")],
            Assert.Single(_history.Records).Record.Entries.Select(x => (x.Item.ToString(), x.Content)));
    }

    [Fact]
    public async Task DiscardDesignerChanges_StylesNeverPublished_RemovesTheirDraft_AsTheDesignerHasNoFieldsToEmpty()
    {
        const string styles = "default/config/styles.json";
        _live.Files[Theme($"{styles}-draft")] = """{ "shadow": "none" }""";

        var result = await Builder().DiscardDesignerChanges("s1", Discard(null, styles));

        Assert.IsType<OkObjectResult>(result.Result);
        Assert.False(_live.Files.ContainsKey(Theme($"{styles}-draft")));
    }

    [Fact]
    public async Task DiscardDesignerChanges_NoDraft_RecordsNothing()
    {
        _live.Files[Theme(Header)] = "live header";

        var result = await Builder().DiscardDesignerChanges("s1", Discard(new DesignerSavePage { GroupId = "g1" }, Header));

        Assert.IsType<OkObjectResult>(result.Result);
        Assert.Empty(_history.Records);
        Assert.Empty(_live.Events.OfType<SiteBuilderContentChangedEvent>());
    }

    [Fact]
    public async Task DiscardDesignerChanges_PageNeverPublished_ReturnsBadRequestAndPutsTheThemeDraftsBack()
    {
        _pages.SeedGroup(new GroupedSiteBuilderPage { Id = "new", StoreId = "s1", Pages = [new SiteBuilderPage { Id = "d1", StoreId = "s1", Status = Draft }] });
        _live.Files[Theme(Header)] = "live header";
        _live.Files[Theme($"{Header}-draft")] = HeaderFile;

        var result = await Builder().DiscardDesignerChanges("s1", Discard(new DesignerSavePage { GroupId = "new" }, Header));

        Assert.IsType<BadRequestObjectResult>(result.Result);
        Assert.Equal(HeaderFile, _live.Files[Theme($"{Header}-draft")]);
        Assert.Single((await _pages.GetByIdAsync("new")).Pages);
        Assert.Empty(_live.Events.OfType<SiteBuilderContentChangedEvent>());
        Assert.Empty(_history.Records);
    }

    [Fact]
    public async Task DiscardDesignerChanges_PageNeverPublished_PutsTheDraftOfAThemeFileNeverPublishedBack()
    {
        _pages.SeedGroup(new GroupedSiteBuilderPage { Id = "new", StoreId = "s1", Pages = [new SiteBuilderPage { Id = "d1", StoreId = "s1", Status = Draft }] });
        _live.Files[Theme($"{Rules}-draft")] = RulesFile;

        var result = await Builder().DiscardDesignerChanges("s1", Discard(new DesignerSavePage { GroupId = "new" }, Rules));

        Assert.IsType<BadRequestObjectResult>(result.Result);
        Assert.Equal(RulesFile, _live.Files[Theme($"{Rules}-draft")]);
        Assert.False(_live.Files.ContainsKey(Theme(Rules)));
        Assert.Empty(_history.Records);
    }

    [Theory]
    [InlineData(Rules, Permissions.Templates)]
    [InlineData(Header, Permissions.Theme)]
    public async Task DiscardDesignerChanges_ThemeFile_RequiresThePermissionThatEditsIt(string part, string permission)
    {
        _live.Files[Theme(part)] = "live";
        _live.Files[Theme($"{part}-draft")] = "draft";
        var request = Discard(null, part);
        var others = new[] { Permissions.Read, Permissions.Update, Permissions.Templates, Permissions.Theme }.Where(x => x != permission).ToArray();

        var refused = await Builder(new FakeAuthorizationService("s1", others)).DiscardDesignerChanges("s1", request);

        Assert.IsType<ForbidResult>(refused.Result);
        Assert.Contains(_live.Files.Keys, x => x.EndsWith("-draft"));

        var discarded = await Builder(new FakeAuthorizationService("s1", Permissions.Read, permission)).DiscardDesignerChanges("s1", request);

        Assert.IsType<OkObjectResult>(discarded.Result);
    }

    [Fact]
    public async Task DiscardDesignerChanges_StoreUserDoesNotWorkIn_ReturnsForbidBeforeBadRequest()
    {
        var result = await Builder(new FakeAuthorizationService("s2", Permissions.Read, Permissions.Update)).DiscardDesignerChanges("s1", new DesignerDiscardRequest());

        Assert.IsType<ForbidResult>(result.Result);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("default/../x.json")]
    [InlineData("default/config/other.json")]
    public async Task DiscardDesignerChanges_NothingOrAPathTheBuilderDoesNotSave_ReturnsBadRequest(string path)
    {
        var request = path == null ? new DesignerDiscardRequest() : Discard(null, Header, path);

        Assert.IsType<BadRequestObjectResult>((await Builder().DiscardDesignerChanges("s1", request)).Result);
    }

    [Fact]
    public async Task DiscardDesignerChanges_FilePageOfAStoreWithoutGit_RemovesItsDraftWithTheThemeFiles()
    {
        _live.Files[Page("about.page")] = "live about";
        _live.Files[Page("about.page-draft")] = "draft about";
        _live.Files[Theme(Header)] = "live header";
        _live.Files[Theme($"{Header}-draft")] = HeaderFile;

        var result = await Builder().DiscardDesignerChanges("s1", Discard(new DesignerSavePage { Path = "about.page", Type = "pages" }, Header));

        Assert.IsType<OkObjectResult>(result.Result);
        Assert.DoesNotContain(_live.Files.Keys, x => x.EndsWith("-draft"));
        // The git flow keeps the page's history, so the record holds only the theme file.
        Assert.Equal([$"theme:{Header}"], Assert.Single(_history.Records).Record.Entries.Select(x => x.Item.ToString()));
    }

    [Fact]
    public async Task DiscardDesignerChanges_FilePageNeverPublished_ReturnsBadRequestAndPutsTheThemeDraftsBack()
    {
        _live.Files[Page("about.page-draft")] = "draft about";
        _live.Files[Theme(Header)] = "live header";
        _live.Files[Theme($"{Header}-draft")] = HeaderFile;

        var result = await Builder().DiscardDesignerChanges("s1", Discard(new DesignerSavePage { Path = "about.page", Type = "pages" }, Header));

        Assert.IsType<BadRequestObjectResult>(result.Result);
        Assert.Equal("draft about", _live.Files[Page("about.page-draft")]);
        Assert.Equal(HeaderFile, _live.Files[Theme($"{Header}-draft")]);
        Assert.Empty(_history.Records);
    }

    [Fact]
    public async Task SaveDesignerChanges_SecondThemeFileWriteFails_PutsTheFirstBack()
    {
        var catalog = await SaveCatalogAsync();
        _live.BeforeWrite = file =>
        {
            if (file == Theme($"{Rules}-draft"))
            {
                throw new IOException($"{file} cannot be changed");
            }
        };

        await Assert.ThrowsAsync<IOException>(() => Builder().SaveDesignerChanges("s1", Save(DatabasePage(), (Header, HeaderFile), (Rules, RulesFile)), catalog));

        _live.BeforeWrite = null;
        AssertNothingWritten();
    }

    [Fact]
    public async Task SaveDesignerChanges_PageWithScriptUrl_ReturnsBadRequestNamingThePathAndWritesNothing()
    {
        var catalog = await SaveCatalogAsync();
        var page = DatabasePage();
        page.Content = """{"settings":{},"content":[{"id":"a","type":"text","buttons":[{"url":"\tJava\nScript:alert(1)"}]}]}""";

        var result = await Builder().SaveDesignerChanges("s1", Save(page, (Header, HeaderFile)), catalog);

        var body = PlatformJson.ParseBody(Assert.IsType<BadRequestObjectResult>(result.Result));
        Assert.Contains("page: 'content[0].buttons[0].url' holds a javascript: URL", (string)body["error"]);
        AssertNothingWritten();
    }

    [Fact]
    public async Task SaveDesignerChanges_HtmlTheCatalogNames_IsSavedSanitizedAtTheVersionReturned()
    {
        var catalog = await SaveContentCatalogAsync();
        var page = DatabasePage();
        page.Content = """{"settings":{},"content":[{"id":"a","type":"notice","body":"<p>Hi</p><script>alert(1)</script>","plain":"<b>as typed</b>"}]}""";
        const string header = """{ "content": [ { "id": "h", "type": "notice", "note": { "en-US": "<a href=\"javascript:alert(1)\" target=\"_blank\">x</a>", "de-DE": "<p>ok</p>" } } ] }""";

        var result = await Builder().SaveDesignerChanges("s1", Save(page, (Header, header)), catalog);

        var body = PlatformJson.ParseBody(Assert.IsType<OkObjectResult>(result.Result));
        const string savedPage = """{"settings":{},"content":[{"id":"a","type":"notice","body":"<p>Hi</p>","plain":"<b>as typed</b>"}]}""";
        Assert.Equal(savedPage, await DraftAsync());
        Assert.Equal(SiteBuilderContentVersion.Create(await _pages.GetByIdAsync("g1"), savedPage), (string)body["eTag"]);
        var savedHeader = _live.Files[Theme($"{Header}-draft")];
        Assert.Equal("<a target=\"_blank\" rel=\"noopener noreferrer\">x</a>", JObject.Parse(savedHeader)["content"]![0]!["note"]!.Value<string>("en-US"));
        Assert.Equal(ETagOf(Header), (string)body["themeFiles"]![0]!["eTag"]);
        Assert.Equal([savedPage, savedHeader], Assert.Single(_history.Records).Record.Entries.Select(x => x.Content));
    }

    [Fact]
    public async Task SaveDesignerChanges_DataUrlInALink_ReturnsBadRequestButKeepsInlineImages()
    {
        var catalog = await SaveContentCatalogAsync();
        const string link = """{ "content": [ { "id": "h", "type": "notice", "link": "data:text/html;base64,PHNjcmlwdD4=" } ] }""";
        const string image = """{ "content": [ { "id": "h", "type": "notice", "image": "data:image/png;base64,iVBORw0KGgo=" } ] }""";

        var refused = await Builder().SaveDesignerChanges("s1", Save(null, (Header, link)), catalog);
        var saved = await Builder().SaveDesignerChanges("s1", Save(null, (Header, image)), catalog);

        var body = PlatformJson.ParseBody(Assert.IsType<BadRequestObjectResult>(refused.Result));
        Assert.Equal("sections/header-group.json: 'content[0].link' links to a data: URL", (string)body["errors"]!.Single());
        Assert.IsType<OkObjectResult>(saved.Result);
        Assert.Equal(image, _live.Files[Theme($"{Header}-draft")]);
    }

    [Theory]
    [InlineData("""{ "color_primary_500": "red;}</style>" }""", "'color_primary_500' is not a CSS color")]
    [InlineData("""{ "color_primary_500": "url(javascript:alert(1))" }""", "'color_primary_500' is not a CSS color")]
    [InlineData("""{ "color_primary_500": "expression(alert(1))" }""", "'color_primary_500' is not a CSS color")]
    [InlineData("""{ "color_primary_500": 5 }""", "'color_primary_500' is not a CSS color")]
    [InlineData("""{ "color_secret": "#fff" }""", "'color_secret' is not a palette token the storefront has")]
    [InlineData("""[ "#fff" ]""", "not an object of token colors")]
    public async Task SaveDesignerChanges_PaletteThatIsNotColorsOfKnownTokens_ReturnsBadRequestAndWritesNothing(string palette, string error)
    {
        var catalog = await SaveContentCatalogAsync();

        var result = await Builder().SaveDesignerChanges("s1", Save(null, ("default/config/palette.json", palette)), catalog);

        var body = PlatformJson.ParseBody(Assert.IsType<BadRequestObjectResult>(result.Result));
        Assert.Equal($"config/palette.json: {error}", (string)body["errors"]!.Single());
        AssertNothingWritten();
    }

    [Fact]
    public async Task SaveDesignerChanges_PaletteOfColors_SavesIt()
    {
        var catalog = await SaveContentCatalogAsync();
        const string palette = """{ "color_primary_500": "#f99e24", "color_neutral_900": "hsl(210deg 10% 12% / 0.9)" }""";

        var result = await Builder().SaveDesignerChanges("s1", Save(null, ("default/config/palette.json", palette)), catalog);

        Assert.IsType<OkObjectResult>(result.Result);
        Assert.Equal(palette, _live.Files[Theme("default/config/palette.json-draft")]);
    }

    [Fact]
    public async Task SaveDesignerChanges_FilePage_IsSavedSanitized()
    {
        var catalog = await SaveContentCatalogAsync();
        const string about = """{"settings":{"type":"settings"},"content":[{"id":"a","type":"notice","body":"<p onclick=\"alert(1)\">About</p>"}]}""";

        var result = await Builder().SaveDesignerChanges("s1", Save(new DesignerSavePage { Path = "about.page", Type = "pages", Content = about }), catalog);

        Assert.IsType<OkObjectResult>(result.Result);
        Assert.Equal("<p>About</p>", JObject.Parse(_live.Files[Page("about.page-draft")])["content"]![0]!.Value<string>("body"));
    }

    [Fact]
    public async Task RestoreVersion_HtmlThatRuns_RestoresItSanitized()
    {
        await SaveContentCatalogAsync();
        const string header = """{ "content": [ { "id": "h", "type": "notice", "text": { "markdown": "x", "html": "<p>x</p><svg onload=alert(1)>" } } ] }""";

        await TestServices.Designer(_history, themeDrafts: new ThemeDraftService(_themes, _lock, _live, NullLogger<ThemeDraftService>.Instance), pages: _pages,
                catalogs: new SchemaCatalogService(_themes), themes: _themes)
            .RestoreAsync(new ContentRestoreCommand
            {
                StoreId = "s1",
                SaveId = "restore-0001",
                VersionId = "1234567",
                Contents = new Dictionary<HistoryItem, string> { [new HistoryItem(HistoryItemType.Theme, Header)] = header },
            }, new ClaimsPrincipal(new ClaimsIdentity()), Ct);

        Assert.Equal("<p>x</p>", JObject.Parse(_live.Files[Theme($"{Header}-draft")])["content"]![0]!["text"]!.Value<string>("html"));
    }

    [Fact]
    public async Task RestoreVersion_ScriptUrl_IsRefusedAndWritesNothing()
    {
        var restore = TestServices.Designer(_history, themeDrafts: new ThemeDraftService(_themes, _lock, _live, NullLogger<ThemeDraftService>.Instance), pages: _pages)
            .RestoreAsync(new ContentRestoreCommand
            {
                StoreId = "s1",
                SaveId = "restore-0001",
                VersionId = "1234567",
                Contents = new Dictionary<HistoryItem, string> { [new HistoryItem(HistoryItemType.Theme, Header)] = """{ "content": [ { "id": "h", "type": "notice", "link": "vbscript:x" } ] }""" },
            }, new ClaimsPrincipal(new ClaimsIdentity()), Ct);

        Assert.Contains("'content[0].link' holds a vbscript: URL", (await Assert.ThrowsAsync<InvalidDataException>(() => restore)).Message);
        AssertNothingWritten();
    }

    [Fact]
    public async Task SaveTemplates_FilePageWithScriptUrl_ReturnsBadRequestAndWritesNothing()
    {
        var files = new JArray(new JObject
        {
            ["type"] = "pages",
            ["path"] = "about.page",
            ["content"] = JObject.Parse("""{"settings":{"type":"settings"},"content":[{"id":"a","type":"notice","link":"&#106;avascript&colon;alert(1)"}]}"""),
        });

        var result = await Builder().SaveTemplates("s1", null, new SiteBuilderController.SaveFilesModel { Files = files.ToString() }, draft: true);

        var body = PlatformJson.ParseBody(Assert.IsType<BadRequestObjectResult>(result));
        Assert.Equal("about.page: 'content[0].link' holds a javascript: URL, which runs script", (string)body["errors"]!.Single());
        Assert.DoesNotContain(_live.Files.Keys, x => x.StartsWith("pages/", StringComparison.Ordinal));
    }

    [Fact]
    public async Task SaveTemplates_MarkdownHtml_IsSavedSanitized()
    {
        var files = new JArray(new JObject
        {
            ["type"] = "pages",
            ["path"] = "about.page",
            ["content"] = JObject.Parse("""{"settings":{"type":"settings"},"content":[{"id":"a","type":"text","text":{"markdown":"[x](javascript:alert(1))","html":"<p><a href=\"javascript:alert(1)\">x</a></p>"}}]}"""),
        });

        var result = await Builder().SaveTemplates("s1", null, new SiteBuilderController.SaveFilesModel { Files = files.ToString() }, draft: true);

        Assert.IsType<OkResult>(result);
        Assert.Equal("<p><a>x</a></p>", JObject.Parse(_live.Files[Page("about.page-draft")])["content"]![0]!["text"]!.Value<string>("html"));
    }

    private Task<string> SaveContentCatalogAsync() =>
        new SchemaCatalogService(_themes).SaveAsync("s1",
            $$"""
            {
              "hash": "{{Catalog}}",
              "sections": {
                "site-header": {},
                "text": {},
                "notice": {
                  "settings": [
                    { "id": "body", "type": "text" },
                    { "id": "note", "type": "markdown", "resultType": "html", "translatable": true },
                    { "id": "text", "type": "markdown" },
                    { "id": "plain", "type": "string" },
                    { "id": "link", "type": "string", "format": "url" },
                    { "id": "image", "type": "images" }
                  ]
                }
              },
              "blocks": {},
              "shared": {},
              "paletteTokens": { "light": [ "color_primary_500", "color_neutral_900" ], "dark": [ "color_primary_500" ] }
            }
            """, Ct);

    [Theory]
    [InlineData("product", "product-info", true)]
    [InlineData("product.with-video", "product-info", true)]
    [InlineData("category", "category-listing", true)]
    [InlineData("page", "page-content", true)]
    [InlineData("product", "product-info", false)]
    [InlineData("category", "category-listing", false)]
    [InlineData("page", "page-content", false)]
    public async Task SaveDesignerChanges_TemplateLosingItsMainSection_ReturnsBadRequestNamingTheTemplateAndWritesNothing(string key, string main, bool removed)
    {
        var catalog = await SaveMainSectionCatalogAsync();
        var path = $"default/templates/{key}.json";
        _live.Files[Theme(path)] = TemplateOf((main, false), ("text", false));
        var edited = removed ? TemplateOf(("text", false)) : TemplateOf((main, true), ("text", false));

        var result = await Builder().SaveDesignerChanges("s1", Save(null, (path, edited)), catalog);

        var error = $"templates/{key}.json: the template's main section '{main}' cannot be {(removed ? "removed" : "hidden")}";
        Assert.Equal($$"""{"error":"The theme is not valid: {{error}}","errors":["{{error}}"]}""", PlatformJson.SerializeBody(Assert.IsType<BadRequestObjectResult>(result.Result)));
        AssertNothingWritten();
    }

    [Fact]
    public async Task SaveDesignerChanges_TemplateDraftLosingTheMainSectionItShows_ReturnsBadRequest()
    {
        var catalog = await SaveMainSectionCatalogAsync();
        _live.Files[Theme(Template)] = TemplateOf(("text", false));
        _live.Files[Theme($"{Template}-draft")] = TemplateOf(("product-info", false), ("text", false));

        var result = await Builder().SaveDesignerChanges("s1", Save(null, (Template, TemplateOf(("product-info", true), ("text", false)))), catalog);

        Assert.IsType<BadRequestObjectResult>(result.Result);
        Assert.Equal(TemplateOf(("product-info", false), ("text", false)), _live.Files[Theme($"{Template}-draft")]);
    }

    [Fact]
    public async Task SaveDesignerChanges_TemplateKeepingItsMainSection_SavesIt()
    {
        var catalog = await SaveMainSectionCatalogAsync();
        _live.Files[Theme(Template)] = TemplateOf(("product-info", false), ("text", false));
        // one of two main sections hidden still shows the page's product
        var edited = TemplateOf(("text", true), ("product-info", true), ("product-info", false));

        var result = await Builder().SaveDesignerChanges("s1", Save(null, (Template, edited)), catalog);

        Assert.IsType<OkObjectResult>(result.Result);
        Assert.Equal(edited, _live.Files[Theme($"{Template}-draft")]);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("""{ "settings": {}, "content": [] }""")]
    public async Task SaveDesignerChanges_TemplateThatNeverHadItsMainSection_SavesItWithout(string live)
    {
        var catalog = await SaveMainSectionCatalogAsync();
        if (live != null)
        {
            _live.Files[Theme(Template)] = live;
        }

        var result = await Builder().SaveDesignerChanges("s1", Save(null, (Template, TemplateOf(("text", false)))), catalog);

        Assert.IsType<OkObjectResult>(result.Result);
    }

    [Fact]
    public async Task SaveDesignerChanges_TemplateWithItsMainSectionHiddenAlready_SavesIt()
    {
        var catalog = await SaveMainSectionCatalogAsync();
        _live.Files[Theme(Template)] = TemplateOf(("product-info", true));

        var result = await Builder().SaveDesignerChanges("s1", Save(null, (Template, TemplateOf(("product-info", true), ("text", false)))), catalog);

        Assert.IsType<OkObjectResult>(result.Result);
    }

    [Fact]
    public async Task SaveDesignerChanges_NewTemplateWithItsMainSectionHidden_ReturnsBadRequest()
    {
        var catalog = await SaveMainSectionCatalogAsync();

        var result = await Builder().SaveDesignerChanges("s1", Save(null, (Template, TemplateOf(("product-info", true)))), catalog);

        Assert.IsType<BadRequestObjectResult>(result.Result);
        AssertNothingWritten();
    }

    [Theory]
    [InlineData("product", "product-info", "features")]
    [InlineData("product.with-video", "product-info", "features")]
    [InlineData("category", "category-listing", "product-info")]
    public async Task SaveDesignerChanges_TemplateGainingASectionTheDesignerDoesNotOfferIt_ReturnsBadRequestAndWritesNothing(string key, string main, string section)
    {
        var catalog = await SaveSectionRuleCatalogAsync();
        var path = $"default/templates/{key}.json";
        _live.Files[Theme(path)] = TemplateOf((main, false));

        var result = await Builder().SaveDesignerChanges("s1", Save(null, (path, TemplateOf((main, false), (section, false)))), catalog);

        var error = $"templates/{key}.json: a {key.Split('.')[0]} template cannot hold the section 's1' of type '{section}'";
        Assert.Equal($$"""{"error":"The theme is not valid: {{error}}","errors":["{{error}}"]}""", PlatformJson.SerializeBody(Assert.IsType<BadRequestObjectResult>(result.Result)));
        AssertNothingWritten();
    }

    [Fact]
    public async Task SaveDesignerChanges_TemplateKeepingASectionItHeldAlready_SavesIt()
    {
        var catalog = await SaveSectionRuleCatalogAsync();
        _live.Files[Theme(Template)] = TemplateOf(("product-info", false), ("features", false));
        var edited = TemplateOf(("product-info", false), ("features", false), ("text", false));

        var result = await Builder().SaveDesignerChanges("s1", Save(null, (Template, edited)), catalog);

        Assert.IsType<OkObjectResult>(result.Result);
        Assert.Equal(edited, _live.Files[Theme($"{Template}-draft")]);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("default")]
    public async Task SaveTemplates_DraftRemovingTheMainSectionOfTheTemplate_ReturnsBadRequestAndWritesNothing(string theme)
    {
        _live.Files[Theme(Template)] = TemplateOf(("product-info", false), ("text", false));

        var result = await Builder().SaveTemplates("s1", theme, ThemeFiles((Template, TemplateOf(("text", false)))), draft: true);

        const string error = "templates/product.json: the template's main section 'product-info' cannot be removed";
        Assert.Equal($$"""{"error":"The theme is not valid: {{error}}","errors":["{{error}}"]}""", PlatformJson.SerializeBody(Assert.IsType<BadRequestObjectResult>(result)));
        Assert.False(_live.Files.ContainsKey(Theme($"{Template}-draft")));
        Assert.Empty(_history.Records);
    }

    [Fact]
    public async Task SaveTemplates_DeletionMarkerInAnAlternateTemplate_ReturnsBadRequestAndWritesNothing()
    {
        const string alternate = "default/templates/product.with-video.json";

        var result = await Builder().SaveTemplates("s1", null, ThemeFiles((alternate, ThemeTemplateDeletion.Tombstone)), draft: true);

        const string error = "templates/product.with-video.json: a save cannot delete the template; delete it with DELETE theme/template";
        Assert.Equal($$"""{"error":"The theme is not valid: {{error}}","errors":["{{error}}"]}""", PlatformJson.SerializeBody(Assert.IsType<BadRequestObjectResult>(result)));
        Assert.False(_live.Files.ContainsKey(Theme($"{alternate}-draft")));
    }

    [Fact]
    public async Task SaveTemplates_DraftKeepingTheMainSectionTheDraftHidesAlready_SavesIt()
    {
        _live.Files[Theme(Template)] = TemplateOf(("product-info", false));
        _live.Files[Theme($"{Template}-draft")] = TemplateOf(("product-info", true));
        var edited = TemplateOf(("product-info", true), ("text", false));

        var result = await Builder().SaveTemplates("s1", null, ThemeFiles((Template, edited)), draft: true);

        Assert.IsType<OkResult>(result);
        Assert.True(JToken.DeepEquals(JObject.Parse(edited), JObject.Parse(_live.Files[Theme($"{Template}-draft")])));
    }

    [Fact]
    public async Task SaveDesignerChanges_PaletteThatFailsTheContrast_IsSavedAsADraft()
    {
        var catalog = await SaveCatalogAsync();
        const string palette = """{ "color_neutral_950": "#777777", "color_neutral_50": "#ffffff" }""";

        var result = await Builder().SaveDesignerChanges("s1", Save(null, ("default/config/palette.json", palette)), catalog);

        Assert.IsType<OkObjectResult>(result.Result);
        Assert.Equal(palette, _live.Files[Theme("default/config/palette.json-draft")]);
    }

    private void AssertNothingWritten()
    {
        Assert.DoesNotContain(_live.Files.Keys, x => x.EndsWith("-draft"));
        Assert.Equal(Published, DraftAsync().GetAwaiter().GetResult());
        Assert.Empty(_history.Records);
    }

    private async Task<string> DraftAsync() => (await _pages.LoadGroupContentAsync(await _pages.GetByIdAsync("g1"), cancellationToken: Ct)).Content;

    [Fact]
    public async Task DiscardDesignerChanges_PublishedContentUnreadable_KeepsThePageDrafts()
    {
        SeedPageDraft();
        _pages.LoadContentException = new OperationCanceledException();

        await Assert.ThrowsAsync<OperationCanceledException>(() => Builder().DiscardDesignerChanges("s1", Discard(new DesignerSavePage { GroupId = "g1" })));

        Assert.Equal(2, (await _pages.GetByIdAsync("g1")).Pages.Count);
    }

    private void SeedPageDraft()
    {
        _pages.SeedGroup(new GroupedSiteBuilderPage
        {
            Id = "g1",
            StoreId = "s1",
            Pages =
            [
                new SiteBuilderPage { Id = "p1", StoreId = "s1", Status = ModuleConstants.PageStatuses.Published },
                new SiteBuilderPage { Id = "p2", StoreId = "s1", Status = Draft },
            ],
        });
        _pages.SeedContent("p2", Edited);
    }

    private static SiteBuilderController.SaveFilesModel ThemeFiles(params (string Path, string Content)[] files) => new()
    {
        Files = new JArray(files.Select(x => new JObject { ["type"] = "themes", ["path"] = x.Path, ["content"] = JObject.Parse(x.Content) })).ToString(),
    };

    private static DesignerDiscardRequest Discard(DesignerSavePage page, params string[] themeFiles) => new()
    {
        Page = page,
        ThemeFiles = themeFiles,
    };

    private DesignerSavePage DatabasePage() => new()
    {
        GroupId = "g1",
        ETag = SiteBuilderContentVersion.Create(_pages.GetByIdAsync("g1").GetAwaiter().GetResult(), Published),
        Content = Edited,
    };

    private DesignerSaveRequest Save(DesignerSavePage page, params (string Path, string Content)[] themeFiles) => new()
    {
        Page = page,
        ThemeFiles = themeFiles.Select(x => new DesignerSaveFile { Path = x.Path, Content = x.Content, ETag = ETagOf(x.Path) }).ToList(),
    };

    private static string Theme(string path) => $"sitebuilder/s1/{path}";

    private static string Page(string path) => $"pages/s1/{path}";

    private string ETagOf(string path) =>
        SiteBuilderContentVersion.CreateForThemeFile("s1", path, _live.Files.GetValueOrDefault(Theme($"{path}-draft")) ?? _live.Files.GetValueOrDefault(Theme(path)));

    private Task<string> SaveCatalogAsync() =>
        new SchemaCatalogService(_themes).SaveAsync("s1",
            $$"""{ "hash": "{{Catalog}}", "sections": { "site-header": {}, "product-info": {}, "text": {} }, "blocks": {}, "shared": {} }""", Ct);

    private Task<string> SaveMainSectionCatalogAsync() =>
        new SchemaCatalogService(_themes).SaveAsync("s1",
            $$"""{ "hash": "{{Catalog}}", "sections": { "product-info": {}, "category-listing": {}, "text": {} }, "blocks": {}, "shared": {} }""", Ct);

    private Task<string> SaveSectionRuleCatalogAsync() =>
        new SchemaCatalogService(_themes).SaveAsync("s1",
            $$"""
            {
              "hash": "{{Catalog}}",
              "templates": {
                "product": { "type": "themes", "previewMessage": { "templateKey": "product" }, "sections": [ "product-info", "text" ] },
                "category": { "type": "themes", "previewMessage": { "templateKey": "category" } }
              },
              "sections": {
                "product-info": { "targetTemplates": [ "product" ] },
                "category-listing": { "targetTemplates": [ "category" ] },
                "text": {},
                "features": {}
              },
              "blocks": {},
              "shared": {}
            }
            """, Ct);

    private static string TemplateOf(params (string Type, bool Hidden)[] sections) =>
        new JObject
        {
            ["settings"] = new JObject(),
            ["content"] = new JArray(sections.Select((x, i) => x.Hidden
                ? new JObject { ["id"] = $"s{i}", ["type"] = x.Type, ["hidden"] = true }
                : new JObject { ["id"] = $"s{i}", ["type"] = x.Type })),
        }.ToString(Newtonsoft.Json.Formatting.None);

    private Task<string> SaveValueCatalogAsync() =>
        new SchemaCatalogService(_themes).SaveAsync("s1",
            $$"""
            {
              "hash": "{{Catalog}}",
              "sections": {
                "announcement-bar": {
                  "blocks": [ "badge" ],
                  "settings": [
                    { "id": "background", "type": "color-token" },
                    { "id": "height", "type": "select", "required": true, "default": "auto", "options": [ { "value": "auto" }, { "value": "small" } ] },
                    { "id": "slides", "type": "list", "element": [ { "id": "color", "type": "color-token" } ] }
                  ]
                }
              },
              "blocks": { "badge": { "settings": [ { "id": "tone", "type": "object", "element": [ { "id": "color", "type": "color-token" } ] } ] } },
              "shared": {},
              "paletteTokens": { "light": [ "color_primary_500", "color_neutral_900" ], "dark": [ "color_primary_500" ] }
            }
            """, Ct);

    private ThemePublisher ThemePublisher() =>
        new(_themes, TestServices.ThemeSnapshotBuilder(), new ThemeValidator(), _live.StoreService, new SchemaCatalogService(_themes),
            _lock, _live, new NoContentHistory(), Options.Create(new ThemeSnapshotOptions()), NullLogger<ThemePublisher>.Instance, new SiteBuilderContentGuard(), new ThemePaletteService(),
            TestServices.CustomSectionValidator(), new TestServices.NoTemplatePageReferences(), () => TestServices.CustomSectionUrlPolicy(),
            TestServices.FileExtensions(), TestServices.ThemeCssValidator());

    private SiteBuilderController Builder(IAuthorizationService authorization = null, IContentHistory history = null)
    {
        authorization ??= new FakeAuthorizationService(true);
        var options = Options.Create(new GitContentOptions());
        var filePageDrafts = TestServices.FilePageDrafts(_live, options, GitHubConnections.CreateService(options.Value), GitHubConnections.CreatePolicy(options, new FakeSettingsManager(false), new FakeGitContentOwnership()), null, null, new FakeGitContentProvisioner());
        var controller = TestServices.CreateSiteBuilderController(
            storeService: _live.StoreService,
            pathResolver: _live,
            blobContentStorageProviderFactory: _live,
            publishingService: _live,
            eventPublisher: _live,
            gitContentOptions: options,
            gitHubConnectionService: GitHubConnections.CreateService(options.Value),
            gitContentPolicy: GitHubConnections.CreatePolicy(options, new FakeSettingsManager(false), new FakeGitContentOwnership()),
            gitContentRepository: null,
            gitContentHistory: null,
            gitContentPublisher: null,
            gitLivePageService: null,
            settingsManager: null,
            authorizationService: authorization,
            distributedLock: _lock,
            requestValidator: RequestValidators.Content("s1"),
            contentHistory: history ?? _history,
            themeDraftService: new ThemeDraftService(_themes, _lock, _live, NullLogger<ThemeDraftService>.Instance),
            designerOperationService: TestServices.DesignerOperations(
                authorizationService: authorization,
                contentPermissionService: TestServices.Permissions(authorization),
                requestValidator: RequestValidators.Content("s1"),
                designerContentService: TestServices.Designer(history ?? _history, filePageDrafts, new ThemeDraftService(_themes, _lock, _live, NullLogger<ThemeDraftService>.Instance), _pages, _live, ThemePublisher(),
                    new SchemaCatalogService(_themes), _themes),
                themeDraftService: new ThemeDraftService(_themes, _lock, _live, NullLogger<ThemeDraftService>.Instance),
                groupedPageService: _pages,
                sharedComponentPlacementValidator: new SiteBuilderSharedComponentPlacementValidator(new NoopSharedComponentReferenceIndexService(), authorization)),
            contentPermissionService: TestServices.Permissions(authorization),
            filePageDraftService: filePageDrafts,
            contentGuard: TestServices.ContentGuard,
            themeStorageFactory: _themes);
        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, "alice"), new Claim(ClaimTypes.Email, "alice@acme.test")], "test")),
            },
        };
        return controller;
    }
}
