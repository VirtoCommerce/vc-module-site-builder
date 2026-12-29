using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Newtonsoft.Json;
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
using VirtoCommerce.Platform.Core.DistributedLock;
using VirtoCommerce.Platform.Core.Events;
using Xunit;
using Permissions = VirtoCommerce.SiteBuilder.Core.ModuleConstants.Security.Permissions;

namespace VirtoCommerce.SiteBuilder.Tests;

public class SiteBuilderControllerThemeFilesTests
{
    private const string Path = "default/sections/header-group.json";

    private const string Catalog = "abc12345";
    private const string DataLink = "data:text/html,<p>x</p>";

    private readonly FakeBlobStorage _live = new();
    private readonly FakeGitContentOwnership _ownership = new("another-store");
    private readonly InProcessDistributedLock _lock = new();
    private readonly ThemeStorageFactory _themeStorageFactory;

    public SiteBuilderControllerThemeFilesTests()
    {
        _themeStorageFactory = new ThemeStorageFactory(_live.StoreService, _live, _live, _live, TestServices.ThemeMigration());
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Theme(string path) => $"sitebuilder/s1/{path}";

    private static string Page(string path) => $"pages/s1/{path}";

    [Fact]
    public async Task SaveTemplates_ThemeFileOfGitStore_DoesNotCallGitHub()
    {
        Assert.IsType<OkObjectResult>(await Builder().SaveTemplates("s1", "default", HeaderGroup(), draft: true));

        Assert.True(_live.Files.ContainsKey(Theme($"{Path}-draft")));
        Assert.Empty(_ownership.Asked);
    }

    [Fact]
    public async Task DiscardDraft_ThemeFileOfGitStore_DoesNotCallGitHub()
    {
        _live.Files[Theme(Path)] = "{}";
        _live.Files[Theme($"{Path}-draft")] = "{}";

        Assert.IsType<NoContentResult>(await Builder().DiscardDraft("s1", Path, "themes", "default"));

        Assert.False(_live.Files.ContainsKey(Theme($"{Path}-draft")));
        Assert.Empty(_ownership.Asked);
    }

    [Fact]
    public async Task SaveTemplates_ThemeFile_ReturnsAfterContentChangedEventIsHandled()
    {
        var publisher = new GatedEventPublisher();
        var save = Builder(eventPublisher: publisher).SaveTemplates("s1", "default", HeaderGroup(), draft: true);

        await publisher.Handling.Task.WaitAsync(TimeSpan.FromSeconds(5), Ct);
        Assert.False(save.IsCompleted);

        publisher.Handled.SetResult();
        Assert.IsType<OkObjectResult>(await save);
    }

    [Fact]
    public async Task DiscardDraft_StoreUserDoesNotWorkIn_ReturnsForbidAndKeepsDraft()
    {
        _live.Files[Theme(Path)] = "{}";
        _live.Files[Theme($"{Path}-draft")] = "{}";

        Assert.IsType<ForbidResult>(await Builder(new FakeAuthorizationService("s2", Permissions.Update, Permissions.Theme)).DiscardDraft("s1", Path, "themes", "default"));

        Assert.True(_live.Files.ContainsKey(Theme($"{Path}-draft")));
    }

    [Fact]
    public async Task DiscardDraft_StoreUserDoesNotWorkIn_IsRefusedBeforeThemePermissionIsAsked()
    {
        var authorization = new RecordingAuthorizationService(new FakeAuthorizationService("s2", Permissions.Update));

        Assert.IsType<ForbidResult>(await Builder(authorization).DiscardDraft("s1", Path, "themes", "default"));

        Assert.Empty(authorization.Policies);
    }

    [Theory]
    [InlineData("default/templates/product.json", Permissions.Templates, Permissions.Theme)]
    [InlineData("default/config/template_rules.json", Permissions.Templates, Permissions.Theme)]
    [InlineData("default/sections/header-group.json", Permissions.Theme, Permissions.Templates)]
    [InlineData("default/config/settings_data.json", Permissions.Theme, Permissions.Templates)]
    public async Task SaveTemplates_ThemeFileWithoutPermissionThatEditsIt_ReturnsForbidAndWritesNothing(string path, string required, string other)
    {
        var refused = await Builder(new FakeAuthorizationService("s1", Permissions.Update, other)).SaveTemplates("s1", "default", ThemeFile(path), draft: true);
        Assert.IsType<ForbidResult>(refused);
        Assert.Empty(_live.Files);

        var saved = await Builder(new FakeAuthorizationService("s1", Permissions.Update, required)).SaveTemplates("s1", "default", ThemeFile(path), draft: true);
        Assert.IsType<OkObjectResult>(saved);
        Assert.True(_live.Files.ContainsKey(Theme($"{path}-draft")));
    }

    [Fact]
    public async Task SaveTemplates_TemplateDraftLosingItsMainSection_ReturnsBadRequestWithErrorsAndWritesNothing()
    {
        const string template = "default/templates/category.json";
        _live.Files[Theme(template)] = """{ "content": [ { "id": "m", "type": "category-listing" } ] }""";
        var files = new SiteBuilderController.SaveFilesModel
        {
            Files = JsonConvert.SerializeObject(new[] { new { path = template, type = "themes", content = new { content = new[] { new { id = "t", type = "text" } } } } }),
        };

        var result = await Builder().SaveTemplates("s1", "default", files, draft: true);

        const string error = "templates/category.json: the template's main section 'category-listing' cannot be removed";
        Assert.Equal($$"""{"error":"The theme is not valid: {{error}}","errors":["{{error}}"]}""", PlatformJson.SerializeBody(Assert.IsType<BadRequestObjectResult>(result)));
        Assert.False(_live.Files.ContainsKey(Theme($"{template}-draft")));
    }

    [Fact]
    public async Task DiscardDraft_ThemeFileWithoutThemePermission_ReturnsForbidAndKeepsDraft()
    {
        _live.Files[Theme(Path)] = "{}";
        _live.Files[Theme($"{Path}-draft")] = "{}";

        var result = await Builder(new FakeAuthorizationService("s1", Permissions.Update, Permissions.Templates)).DiscardDraft("s1", Path, "themes", "default");

        Assert.IsType<ForbidResult>(result);
        Assert.True(_live.Files.ContainsKey(Theme($"{Path}-draft")));
    }

    [Fact]
    public async Task SaveTemplates_ThemeFileWithTypeTheCatalogLacks_ReturnsBadRequestWithErrorsAndWritesNothing()
    {
        var catalog = await SaveCatalogAsync();

        var result = await Builder().SaveTemplates("s1", "default", HeaderGroup("site-header", "carousel"), draft: true, catalogHash: catalog);

        var body = PlatformJson.ParseBody(Assert.IsType<BadRequestObjectResult>(result));
        Assert.Contains("'carousel'", (string)body["errors"]!.Single());
        Assert.Contains("'carousel'", (string)body["error"]);
        Assert.False(_live.Files.ContainsKey(Theme($"{Path}-draft")));
    }

    [Fact]
    public async Task SaveTemplates_LiveSectionOfATypeTheCatalogLacksWithHtmlTheGuardChanges_SavesIt()
    {
        var catalog = await SaveCatalogAsync();
        const string header = """
            { "content": [ { "id": "p", "type": "sample-plugin-bar", "text": { "markdown": "Sale", "html": "<p>Sale</p><img src=x onerror=alert(1)>" } } ] }
            """;
        _live.Files[Theme(Path)] = header;
        var files = new SiteBuilderController.SaveFilesModel { Files = $$"""[ { "path": "{{Path}}", "type": "themes", "content": {{header}} } ]""" };

        Assert.IsType<OkObjectResult>(await Builder().SaveTemplates("s1", "default", files, draft: true, catalogHash: catalog));

        Assert.Contains("""<p>Sale</p><img src=\"x\">""", _live.Files[Theme($"{Path}-draft")]);
    }

    [Fact]
    public async Task SaveTemplates_LiveSectionOfATypeTheCatalogLacksWithADateLikeString_SavesTheStringAsSent()
    {
        var catalog = await SaveCatalogAsync();
        const string header = """{ "content": [ { "id": "p", "type": "sample-plugin-bar", "ends": "2026-12-31T23:59:59+02:00" } ] }""";
        _live.Files[Theme(Path)] = header;
        var files = new SiteBuilderController.SaveFilesModel { Files = $$"""[ { "path": "{{Path}}", "type": "themes", "content": {{header}} } ]""" };

        Assert.IsType<OkObjectResult>(await Builder().SaveTemplates("s1", "default", files, draft: true, catalogHash: catalog));

        Assert.Contains("\"2026-12-31T23:59:59+02:00\"", _live.Files[Theme($"{Path}-draft")]);
    }

    [Fact]
    public async Task SaveTemplates_UnknownCatalogHash_ReturnsBadRequestAndWritesNothing()
    {
        await SaveCatalogAsync();

        var result = await Builder().SaveTemplates("s1", "default", HeaderGroup("site-header"), draft: true, catalogHash: "missing123");

        var body = PlatformJson.ParseBody(Assert.IsType<BadRequestObjectResult>(result));
        Assert.Contains("missing123", (string)body["errors"]!.Single());
        Assert.False(_live.Files.ContainsKey(Theme($"{Path}-draft")));
    }

    [Fact]
    public async Task SaveTemplates_ThemeFilesFitCatalog_SavesDrafts()
    {
        var catalog = await SaveCatalogAsync();
        var files = new SiteBuilderController.SaveFilesModel
        {
            Files = JsonConvert.SerializeObject(new object[]
            {
                new { path = Path, type = "themes", content = Group("site-header") },
                new { path = "default/templates/product.json", type = "themes", content = Group("product-info") },
                new { path = "default/config/template_rules.json", type = "themes", content = new { version = 1 } },
            }),
        };

        Assert.IsType<OkObjectResult>(await Builder().SaveTemplates("s1", "default", files, draft: true, catalogHash: catalog));

        Assert.True(_live.Files.ContainsKey(Theme($"{Path}-draft")));
        Assert.True(_live.Files.ContainsKey(Theme("default/templates/product.json-draft")));
        Assert.True(_live.Files.ContainsKey(Theme("default/config/template_rules.json-draft")));
    }

    [Fact]
    public async Task SaveTemplates_TemplatePlacingSharedComponent_ReturnsBadRequest()
    {
        var catalog = await SaveCatalogAsync();
        var files = new SiteBuilderController.SaveFilesModel
        {
            Files = JsonConvert.SerializeObject(new[]
            {
                new { path = "default/templates/product.json", type = "themes", content = Group("product-info", ModuleConstants.SharedComponents.ReferenceType) },
            }),
        };

        var result = await Builder().SaveTemplates("s1", "default", files, draft: true, catalogHash: catalog);

        Assert.Contains("shared component", (string)PlatformJson.ParseBody(Assert.IsType<BadRequestObjectResult>(result))["errors"]!.Single());
    }

    [Fact]
    public async Task SaveTemplates_CustomSectionTypeThatBreaksARule_ReturnsBadRequestWithErrorsAndWritesNothing()
    {
        const string path = "default/custom-sections/custom-hero.json";
        var files = new SiteBuilderController.SaveFilesModel
        {
            Files = JsonConvert.SerializeObject(new[]
            {
                new
                {
                    path,
                    type = "themes",
                    content = new { format = 1, name = "Hero", schema = new { settings = Array.Empty<object>() }, template = "<section onclick=\"go()\"></section>", css = "" },
                },
            }),
        };

        var result = await Builder().SaveTemplates("s1", "default", files, draft: true);

        var body = PlatformJson.ParseBody(Assert.IsType<BadRequestObjectResult>(result));
        Assert.Equal("custom-sections/custom-hero.json: <section> at line 1 has an attribute a custom section cannot use, 'onclick': it runs script",
            (string)body["errors"]!.Single());
        Assert.False(_live.Files.ContainsKey(Theme($"{path}-draft")));
    }

    [Fact]
    public async Task SaveTemplates_CustomSectionTypeWithADateLikeDefault_SavesTheStringAsSent()
    {
        const string path = "default/custom-sections/custom-sale.json";
        const string setting = """{ "id": "ends", "type": "string", "label": "Ends", "default": "2026-12-31T23:59:59+02:00" }""";
        var files = new SiteBuilderController.SaveFilesModel
        {
            Files = $$"""[ { "path": "{{path}}", "type": "themes", "content": { "format": 1, "name": "Sale", "schema": { "settings": [ {{setting}} ] }, "template": "<section></section>", "css": "" } } ]""",
        };

        Assert.IsType<OkObjectResult>(await Builder().SaveTemplates("s1", "default", files, draft: true));

        Assert.Contains("\"2026-12-31T23:59:59+02:00\"", _live.Files[Theme($"{path}-draft")]);
    }

    [Fact]
    public async Task SaveTemplates_NoCatalogHashInAStoreWithoutACatalog_ChecksTheFilesWithoutASchema()
    {
        Assert.IsType<OkObjectResult>(await Builder().SaveTemplates("s1", "default", HeaderGroup("carousel"), draft: true));

        Assert.True(_live.Files.ContainsKey(Theme($"{Path}-draft")));
    }

    [Fact]
    public async Task SaveTemplates_NoCatalogHash_ChecksTheFilesAgainstTheStoresCurrentCatalog()
    {
        await SaveCatalogAsync();
        var files = new SiteBuilderController.SaveFilesModel
        {
            Files = JsonConvert.SerializeObject(new[]
            {
                new { path = Path, type = "themes", content = new { content = new[] { new { id = "s0", type = "site-header", link = DataLink } } } },
            }),
        };

        var result = await Builder().SaveTemplates("s1", "default", files, draft: true);

        Assert.Contains("links to a data: URL", (string)PlatformJson.ParseBody(Assert.IsType<BadRequestObjectResult>(result))["error"]);
        Assert.False(_live.Files.ContainsKey(Theme($"{Path}-draft")));
    }

    [Fact]
    public async Task SaveTemplates_NoCatalogHash_ChecksThePagesAgainstTheStoresCurrentCatalog()
    {
        await SaveCatalogAsync();
        var files = new SiteBuilderController.SaveFilesModel
        {
            Files = JsonConvert.SerializeObject(new[]
            {
                new { path = "about.page", type = "pages", content = new { settings = new { type = "settings" }, content = new[] { new { id = "s0", type = "site-header", link = DataLink } } } },
            }),
        };

        var result = await Builder().SaveTemplates("s1", "default", files, draft: true);

        Assert.Contains("about.page: 'content[0].link' links to a data: URL", (string)PlatformJson.ParseBody(Assert.IsType<BadRequestObjectResult>(result))["error"]);
        Assert.DoesNotContain(_live.Files.Keys, x => x.StartsWith("pages/"));
    }

    [Fact]
    public async Task SaveTemplates_LiveThemeFile_ReturnsBadRequestAndWritesNothing()
    {
        var result = await Builder().SaveTemplates("s1", "default", HeaderGroup("site-header"), draft: false);

        Assert.Contains("theme/publish", (string)PlatformJson.ParseBody(Assert.IsType<BadRequestObjectResult>(result))["error"]);
        Assert.Empty(_live.Files);
    }

    [Fact]
    public async Task SaveTemplates_DraftThemeFile_SavesDraft()
    {
        Assert.IsType<OkObjectResult>(await Builder().SaveTemplates("s1", "default", HeaderGroup("site-header"), draft: true));

        Assert.True(_live.Files.ContainsKey(Theme($"{Path}-draft")));
        Assert.False(_live.Files.ContainsKey(Theme(Path)));
    }

    [Fact]
    public async Task SaveTemplates_LivePage_WritesLivePage()
    {
        var page = new SiteBuilderController.SaveFilesModel
        {
            Files = JsonConvert.SerializeObject(new[] { new { path = "home.page", type = "pages", content = Group("text") } }),
        };

        Assert.IsType<OkResult>(await Builder().SaveTemplates("s1", "default", page, draft: false));

        Assert.True(_live.Files.ContainsKey(Page("home.page")));
    }

    [Fact]
    public async Task SaveTemplates_ThemeTypeInOtherCase_ChecksThemePermission()
    {
        var files = new SiteBuilderController.SaveFilesModel
        {
            Files = JsonConvert.SerializeObject(new[] { new { path = Path, type = "Themes", content = Group("site-header") } }),
        };

        var result = await Builder(new FakeAuthorizationService("s1", Permissions.Update, Permissions.Templates)).SaveTemplates("s1", "default", files, draft: true);

        Assert.IsType<ForbidResult>(result);
        Assert.Empty(_live.Files);
    }

    [Fact]
    public async Task SaveTemplates_SeveralThemeFiles_RecordsThemAsOneVersion()
    {
        var history = new RecordingContentHistory();
        var files = new SiteBuilderController.SaveFilesModel
        {
            Files = JsonConvert.SerializeObject(new object[]
            {
                new { path = Path, type = "themes", content = Group("site-header") },
                new { path = "default/config/template_rules.json", type = "themes", content = new { version = 2 } },
            }),
        };

        await Builder(history: history).SaveTemplates("s1", "default", files, draft: true);

        var (_, record) = Assert.Single(history.Records);
        Assert.Equal(ModuleConstants.GitHistory.SavedSummary, record.Description);
        Assert.Equal([$"theme:{Path}", "theme:default/config/template_rules.json"], record.Entries.Select(x => x.Item.ToString()));
        // The history tells the published version by these bytes.
        Assert.Equal(_live.Files[Theme($"{Path}-draft")], record.Entries[0].Content);
        Assert.True(SiteBuilderContentPaths.IsSaveId(record.SaveId));
    }

    [Fact]
    public async Task SaveTemplates_ThemeFileNamedFromTheRoot_RecordsItAsTheHistoryNamesIt()
    {
        var history = new RecordingContentHistory();
        var files = new SiteBuilderController.SaveFilesModel
        {
            Files = JsonConvert.SerializeObject(new object[] { new { path = $"/{Path}", type = "themes", content = Group("site-header") } }),
        };

        await Builder(history: history).SaveTemplates("s1", "default", files, draft: true);

        var (_, record) = Assert.Single(history.Records);
        Assert.Equal([$"theme:{Path}"], record.Entries.Select(x => x.Item.ToString()));
    }

    [Fact]
    public async Task DiscardDraft_ThemeFile_RecordsThePublishedFile()
    {
        var history = new RecordingContentHistory();
        _live.Files[Theme(Path)] = "published";
        _live.Files[Theme($"{Path}-draft")] = "{}";

        await Builder(history: history).DiscardDraft("s1", Path, "themes", "default");

        var (_, record) = Assert.Single(history.Records);
        Assert.Equal(ModuleConstants.GitHistory.DiscardedSummary, record.Description);
        Assert.Equal([($"theme:{Path}", "published")], record.Entries.Select(x => (x.Item.ToString(), x.Content)));
        Assert.True(SiteBuilderContentPaths.IsSaveId(record.SaveId));
    }

    [Fact]
    public async Task DiscardDraft_ThemeFileNeverPublished_DeletesTheDraftAndRecordsNothing()
    {
        var history = new RecordingContentHistory();
        _live.Files[Theme($"{Path}-draft")] = "{}";

        var result = await Builder(history: history).DiscardDraft("s1", Path, "themes", "default");

        Assert.IsType<NoContentResult>(result);
        Assert.DoesNotContain(_live.Files.Keys, x => x.StartsWith(Theme(Path), System.StringComparison.Ordinal));
        Assert.Empty(history.Records);
    }

    [Fact]
    public async Task DiscardDraft_PageOfAStoreInGit_IsRefusedAsText()
    {
        var result = await Builder().DiscardDraft("s1", "/about-us.page", "pages");

        Assert.Equal("The store's pages are in git: their drafts are discarded with git/discard-draft.", Assert.IsType<BadRequestObjectResult>(result).Value);
    }

    [Fact]
    public async Task DiscardDraftOperation_DryRun_ThemeFile_AnswersWhatIsPublished_AndKeepsTheDraft()
    {
        var history = new RecordingContentHistory();
        _live.Files[Theme(Path)] = "published";
        _live.Files[Theme($"{Path}-draft")] = "draft";
        var authorization = new FakeAuthorizationService(true);
        var operations = TestServices.FilePageOperations(authorization, RequestValidators.Content("s1"), Options.Create(new GitContentOptions()), null,
            new FakeGitContentPolicy(enabled: false), null, themeDraftService: new ThemeDraftService(_themeStorageFactory, _lock, _live, NullLogger<ThemeDraftService>.Instance),
            contentHistory: history);
        var request = new FileDraftDiscardOperationRequest { StoreId = "s1", ContentType = "themes", Path = Path, Theme = "default", DryRun = true };

        var result = await operations.DiscardDraftAsync(request, new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, "alice")], "test")), Ct);

        Assert.True(result.Succeeded);
        Assert.False(result.AffectsPublished);
        var change = Assert.Single(result.Preview.Objects);
        Assert.Equal((ModuleConstants.ChangePreview.ThemeFile, Path), (change.ObjectType, change.ObjectId));
        Assert.Equal(("draft", "published"), (Assert.Single(change.Fields).From, change.Fields[0].To));
        Assert.Equal("draft", _live.Files[Theme($"{Path}-draft")]);
        Assert.Empty(history.Records);
        Assert.Empty(_live.Events.OfType<SiteBuilderContentChangedEvent>());
    }

    [Theory]
    [InlineData("themes", Path)]
    [InlineData("pages", "about.page")]
    public async Task DiscardDraftOperation_DryRun_TellsTheVersionOfTheDraft(string contentType, string path)
    {
        SeedDraft(contentType, path, "draft");

        var result = await DiscardOperations().DiscardDraftAsync(DiscardRequest(contentType, path, dryRun: true), Alice, Ct);

        var expected = contentType == "themes"
            ? SiteBuilderContentVersion.CreateForThemeFile("s1", path, "draft")
            : SiteBuilderContentVersion.CreateForFilePage("s1", contentType, path, "draft");
        Assert.Equal(expected, Assert.Single(result.Preview.Objects).ETag);
    }

    [Theory]
    [InlineData("themes", Path)]
    [InlineData("pages", "about.page")]
    public async Task DiscardDraftOperation_DraftChangedSinceTheReview_IsAConflictAndKeepsTheDraft(string contentType, string path)
    {
        var history = new RecordingContentHistory();
        SeedDraft(contentType, path, "draft");
        var request = await ReviewedDiscardAsync(contentType, path);
        _live.Files[DraftFile(contentType, path)] = "draft, edited";

        var result = await DiscardOperations(history).DiscardDraftAsync(request, Alice, Ct);

        Assert.Equal((SiteBuilderOperationStatus.Conflict, SiteBuilderContentConflictException.DraftChangedMessage), (result.Status, result.Error));
        Assert.Equal("draft, edited", _live.Files[DraftFile(contentType, path)]);
        Assert.Empty(history.Records);
    }

    [Theory]
    [InlineData("themes", Path)]
    [InlineData("pages", "about.page")]
    public async Task DiscardDraftOperation_TheReviewedDraft_IsDiscarded(string contentType, string path)
    {
        SeedDraft(contentType, path, "draft");
        var request = await ReviewedDiscardAsync(contentType, path);

        var result = await DiscardOperations().DiscardDraftAsync(request, Alice, Ct);

        Assert.Equal((true, DraftDiscardStatus.Discarded), (result.Succeeded, result.Value.Status));
        Assert.False(_live.Files.ContainsKey(DraftFile(contentType, path)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DiscardDraftOperation_ThemeFileNotInTheStoresTheme_IsInvalidAndKeepsTheDraft(bool dryRun)
    {
        const string draft = "default/custom-sections/custom-promo.json-draft";
        var history = new RecordingContentHistory();
        _live.Files[Theme(draft)] = "draft";

        var result = await DiscardOperations(history).DiscardDraftAsync(DiscardRequest("themes", "custom-sections/custom-promo.json", dryRun), Alice, Ct);

        Assert.Equal(SiteBuilderOperationStatus.Invalid, result.Status);
        Assert.Contains("custom-sections/custom-promo.json", result.Error);
        Assert.Equal("draft", _live.Files[Theme(draft)]);
        Assert.Empty(history.Records);
    }

    [Fact]
    public async Task DiscardDraft_ThemeFileNotInTheStoresTheme_ReturnsBadRequestAndKeepsTheDraft()
    {
        const string draft = "default/custom-sections/custom-promo.json-draft";
        _live.Files[Theme(draft)] = "draft";

        Assert.IsType<BadRequestObjectResult>(await Builder().DiscardDraft("s1", "custom-sections/custom-promo.json", "themes"));

        Assert.Equal("draft", _live.Files[Theme(draft)]);
    }

    private static ClaimsPrincipal Alice => new(new ClaimsIdentity([new Claim(ClaimTypes.Name, "alice")], "test"));

    private static string DraftFile(string contentType, string path) => contentType == "themes" ? Theme($"{path}-draft") : Page($"{path}-draft");

    private void SeedDraft(string contentType, string path, string draft)
    {
        _live.Files[contentType == "themes" ? Theme(path) : Page(path)] = "published";
        _live.Files[DraftFile(contentType, path)] = draft;
    }

    private static FileDraftDiscardOperationRequest DiscardRequest(string contentType, string path, bool dryRun = false) =>
        new() { StoreId = "s1", ContentType = contentType, Path = path, Theme = contentType == "themes" ? "default" : null, DryRun = dryRun };

    /// <summary>The discard of the draft a dry run lists, at the version it tells.</summary>
    private async Task<FileDraftDiscardOperationRequest> ReviewedDiscardAsync(string contentType, string path)
    {
        var dryRun = await DiscardOperations().DiscardDraftAsync(DiscardRequest(contentType, path, dryRun: true), Alice, Ct);
        var request = DiscardRequest(contentType, path);
        request.ExpectedDraftVersion = Assert.Single(dryRun.Preview.Objects).ETag;

        return request;
    }

    private FilePageOperationService DiscardOperations(RecordingContentHistory history = null, IThemeDraftService themeDrafts = null)
    {
        var options = Options.Create(new GitContentOptions());
        var policy = new FakeGitContentPolicy(enabled: false);

        return TestServices.FilePageOperations(new FakeAuthorizationService(true), RequestValidators.Content("s1"), options, null, policy, null,
            filePageDraftService: TestServices.FilePageDrafts(_live, options, null, policy),
            themeDraftService: themeDrafts ?? new ThemeDraftService(_themeStorageFactory, _lock, _live, NullLogger<ThemeDraftService>.Instance),
            contentHistory: history ?? new RecordingContentHistory());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DiscardDraftOperation_ThemeFileTheDraftServiceKeepsAsTheOnlyCopy_IsRefused_DryRunOrNot(bool dryRun)
    {
        _live.Files[Theme($"{Path}-draft")] = "draft";
        var operations = DiscardOperations(themeDrafts: new KeepsNeverPublishedDrafts(_themeStorageFactory, _lock, _live));

        var result = await operations.DiscardDraftAsync(DiscardRequest("themes", Path, dryRun), Alice, Ct);

        Assert.Equal((SiteBuilderOperationStatus.Invalid, DraftDiscardStatus.OnlyCopy), (result.Status, result.Value?.Status));
        Assert.Equal("draft", _live.Files[Theme($"{Path}-draft")]);
    }

    internal sealed class KeepsNeverPublishedDrafts(IThemeStorageFactory themeStorageFactory, IDistributedLock distributedLock, IEventPublisher eventPublisher)
        : ThemeDraftService(themeStorageFactory, distributedLock, eventPublisher, NullLogger<ThemeDraftService>.Instance)
    {
        protected override DraftDiscardStatus GetDiscardStatus(ThemeDraft draft, string publishedContent) =>
            draft.Content != null && publishedContent == null ? DraftDiscardStatus.OnlyCopy : base.GetDiscardStatus(draft, publishedContent);
    }

    [Fact]
    public async Task DiscardDraft_ThemeFileWithoutDraft_ReturnsNoContentAndRecordsNothing()
    {
        var history = new RecordingContentHistory();
        _live.Files[Theme(Path)] = "published";

        var result = await Builder(history: history).DiscardDraft("s1", Path, "themes", "default");

        Assert.IsType<NoContentResult>(result);
        Assert.Empty(history.Records);
        Assert.Empty(_live.Events.OfType<SiteBuilderContentChangedEvent>());
    }

    [Fact]
    public async Task SaveTemplates_ThemeFileNamedAgainFromTheRoot_ReturnsNamingErrorAndWritesNothing()
    {
        var catalog = await SaveCatalogAsync();
        var files = new SiteBuilderController.SaveFilesModel
        {
            Files = JsonConvert.SerializeObject(new[]
            {
                new { path = Path, type = "themes", content = Group("site-header") },
                new { path = $"/{Path}", type = "themes", content = Group("site-header") },
            }),
        };

        var result = await Builder().SaveTemplates("s1", "default", files, draft: true, catalogHash: catalog);

        var body = PlatformJson.ParseBody(Assert.IsType<BadRequestObjectResult>(result));
        Assert.Equal(DesignerThemeFiles.NamingError, (string)body["error"]);
        Assert.False(_live.Files.ContainsKey(Theme($"{Path}-draft")));
    }

    [Theory]
    [InlineData("default/snapshots/current.json")]
    [InlineData("default/catalogs/abc12345.json")]
    public async Task SaveTemplates_SnapshotOrCatalog_ReturnsBadRequestAndWritesNothing(string path)
    {
        var result = await Builder().SaveTemplates("s1", "default", ThemeFile(path), draft: false);

        Assert.IsType<BadRequestObjectResult>(result);
        Assert.Empty(_live.Files);
    }

    [Theory]
    [InlineData("default/agent-test.json")]
    [InlineData("default/x/bar.json")]
    [InlineData("default/sections/x.json")]
    public async Task SaveTemplates_JsonFileTheBuilderDoesNotRead_ReturnsBadRequestNamingItAndWritesNothing(string path)
    {
        var history = new RecordingContentHistory();

        var result = await Builder(history: history).SaveTemplates("s1", "default", ThemeFile(path), draft: true);

        Assert.Contains($"\"{path}\"", (string)PlatformJson.ParseBody(Assert.IsType<BadRequestObjectResult>(result))["error"]);
        Assert.Empty(_live.Files);
        Assert.Empty(history.Records);
    }

    [Fact]
    public async Task DiscardDraft_JsonFileTheBuilderDoesNotRead_ReturnsBadRequestAndKeepsTheDraft()
    {
        const string draft = "default/agent-test.json-draft";
        _live.Files[Theme(draft)] = "{}";

        Assert.IsType<BadRequestObjectResult>(await Builder().DiscardDraft("s1", "default/agent-test.json", "themes", "default"));

        Assert.Equal("{}", _live.Files[Theme(draft)]);
    }

    private Task<string> SaveCatalogAsync() =>
        new SchemaCatalogService(_themeStorageFactory).SaveAsync("s1",
            $$"""{ "hash": "{{Catalog}}", "sections": { "site-header": { "settings": [ { "id": "link", "type": "url" } ] }, "product-info": {}, "text": {} }, "blocks": {}, "shared": {} }""", Ct);

    private static object Group(params string[] types) => new
    {
        settings = new { type = "settings" },
        content = types.Select((type, i) => new { id = $"s{i}", type }).ToArray(),
    };

    private static SiteBuilderController.SaveFilesModel HeaderGroup(params string[] types) => new()
    {
        Files = JsonConvert.SerializeObject(new[] { new { path = Path, type = "themes", content = Group(types) } }),
    };

    private static SiteBuilderController.SaveFilesModel ThemeFile(string path) => new()
    {
        Files = JsonConvert.SerializeObject(new[] { new { path, type = "themes", content = new { content = Array.Empty<object>() } } }),
    };

    private SiteBuilderController Builder(IAuthorizationService authorization = null, IEventPublisher eventPublisher = null, IContentHistory history = null)
    {
        var options = Options.Create(new GitContentOptions { Enabled = true, Organization = "acme", Token = "t0ken", BaseBranch = "main" });
        var themePublisher = new ThemePublisher(_themeStorageFactory, TestServices.ThemeSnapshotBuilder(), new ThemeValidator(), _live.StoreService, new SchemaCatalogService(_themeStorageFactory),
            _lock, _live, new NoContentHistory(), Options.Create(new ThemeSnapshotOptions()), NullLogger<ThemePublisher>.Instance, new SiteBuilderContentGuard(), new ThemePaletteService(),
            TestServices.CustomSectionValidator(), new TestServices.NoTemplatePageReferences(), () => TestServices.CustomSectionUrlPolicy(),
            TestServices.FileExtensions(), TestServices.ThemeCssValidator());
        var filePageDrafts = TestServices.FilePageDrafts(_live, options, GitHubConnections.CreateService(options.Value), GitHubConnections.CreatePolicy(options, new FakeSettingsManager(true), _ownership), null, null, new FakeGitContentProvisioner());
        var controller = TestServices.CreateSiteBuilderController(
            storeService: _live.StoreService,
            pathResolver: _live,
            blobContentStorageProviderFactory: _live,
            publishingService: _live,
            eventPublisher: eventPublisher ?? _live,
            gitContentOptions: options,
            gitHubConnectionService: GitHubConnections.CreateService(options.Value),
            gitContentPolicy: GitHubConnections.CreatePolicy(options, new FakeSettingsManager(true), _ownership),
            gitContentRepository: null,
            gitContentHistory: null,
            gitContentPublisher: null,
            gitLivePageService: null,
            settingsManager: null,
            authorizationService: authorization ?? new FakeAuthorizationService(true),
            distributedLock: _lock,
            requestValidator: RequestValidators.Content("s1"),
            contentHistory: history ?? new NoContentHistory(),
            themeDraftService: new ThemeDraftService(_themeStorageFactory, _lock, eventPublisher ?? _live, NullLogger<ThemeDraftService>.Instance),
            designerOperationService: TestServices.DesignerOperations(
                authorizationService: authorization ?? new FakeAuthorizationService(true),
                contentPermissionService: TestServices.Permissions(authorization ?? new FakeAuthorizationService(true)),
                requestValidator: RequestValidators.Content("s1"),
                designerContentService: TestServices.Designer(history ?? new NoContentHistory(), filePageDrafts,
                    new ThemeDraftService(_themeStorageFactory, _lock, eventPublisher ?? _live, NullLogger<ThemeDraftService>.Instance), null, eventPublisher ?? _live, themePublisher,
                    new SchemaCatalogService(_themeStorageFactory), _themeStorageFactory),
                themeDraftService: new ThemeDraftService(_themeStorageFactory, _lock, eventPublisher ?? _live, NullLogger<ThemeDraftService>.Instance)),
            contentPermissionService: TestServices.Permissions(authorization ?? new FakeAuthorizationService(true)),
            filePageDraftService: filePageDrafts,
            contentGuard: TestServices.ContentGuard,
            themeStorageFactory: _themeStorageFactory,
            catalogs: new SchemaCatalogService(_themeStorageFactory));
        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, "alice")], "test")) },
        };
        return controller;
    }

    private sealed class RecordingAuthorizationService(IAuthorizationService inner) : IAuthorizationService
    {
        public List<string> Policies { get; } = [];

        public Task<AuthorizationResult> AuthorizeAsync(ClaimsPrincipal user, object resource, IEnumerable<IAuthorizationRequirement> requirements) =>
            inner.AuthorizeAsync(user, resource, requirements);

        public Task<AuthorizationResult> AuthorizeAsync(ClaimsPrincipal user, object resource, string policyName)
        {
            Policies.Add(policyName);
            return inner.AuthorizeAsync(user, resource, policyName);
        }
    }

    private sealed class GatedEventPublisher : IEventPublisher
    {
        public TaskCompletionSource Handling { get; } = new();

        public TaskCompletionSource Handled { get; } = new();

        public async Task Publish<T>(T @event, CancellationToken cancellationToken = default) where T : IEvent
        {
            Handling.TrySetResult();
            await Handled.Task;
        }
    }
}
