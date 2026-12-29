using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Newtonsoft.Json.Linq;
using VirtoCommerce.SiteBuilder.Core.Events;
using VirtoCommerce.SiteBuilder.Core.Models;
using VirtoCommerce.SiteBuilder.Core.Theme;
using VirtoCommerce.SiteBuilder.Data.Services;
using VirtoCommerce.SiteBuilder.Data.Theme;
using VirtoCommerce.SiteBuilder.Data.Validation;
using VirtoCommerce.SiteBuilder.Web.Controllers.Api;
using VirtoCommerce.Platform.Core.Common;
using VirtoCommerce.StoreModule.Core.Model;
using Xunit;
using Permissions = VirtoCommerce.SiteBuilder.Core.ModuleConstants.Security.Permissions;

namespace VirtoCommerce.SiteBuilder.Tests;

public class ThemeTemplateDeleteTests
{
    // The snapshot cache region is static and keyed by store id, and other classes publish in parallel.
    private const string StoreId = "template-delete";
    private const string Key = "product.with-video";
    private const string File = "default/templates/product.with-video.json";
    private const string Rules = "default/config/template_rules.json";
    private const string Pointer = "default/snapshots/current.json";

    private readonly FakeBlobStorage _storage = new();
    private readonly InProcessDistributedLock _lock = new();
    private readonly FakeStoreService _stores = new(new Store { Id = StoreId, DefaultLanguage = "en-US", Languages = ["en-US"], DynamicProperties = [] });
    private readonly FakePageReferences _pages = new();
    private readonly ThemeStorageFactory _themes;
    private string _catalog;

    public ThemeTemplateDeleteTests()
    {
        _themes = new ThemeStorageFactory(_stores, _storage, _storage, _storage, TestServices.ThemeMigration());
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static ClaimsPrincipal User { get; } = new(new ClaimsIdentity([new Claim(ClaimTypes.Name, "alice")], "test"));

    [Fact]
    public async Task DeleteAsync_PublishedTemplate_WritesADraftThatDeletesItAndKeepsTheLiveFile()
    {
        _storage.Files[Theme(File)] = Template("product-info");

        var result = await DeleteAsync();

        Assert.Equal((Key, File, true), (result.Key, result.Path, result.Published));
        Assert.Empty(result.References);
        Assert.Equal(ThemeTemplateDeletion.Tombstone, _storage.Files[Theme(File + "-draft")]);
        Assert.Equal(Template("product-info"), _storage.Files[Theme(File)]);
        Assert.Equal(EntryState.Modified, ChangedEntryState());
    }

    [Fact]
    public async Task DeleteAsync_TemplateNeverPublished_RemovesItsDraft()
    {
        _storage.Files[Theme(File + "-draft")] = Template("product-info");

        var result = await DeleteAsync();

        Assert.False(result.Published);
        Assert.False(_storage.Files.ContainsKey(Theme(File + "-draft")));
        Assert.False(_storage.Files.ContainsKey(Theme(File)));
        Assert.Equal(EntryState.Deleted, ChangedEntryState());
    }

    [Theory]
    [InlineData("product")]
    [InlineData("category")]
    [InlineData("page")]
    [InlineData("not a key")]
    [InlineData(null)]
    public async Task DeleteAsync_DefaultTemplateOrNoKey_IsRefused(string key)
    {
        var eTag = await VersionOfAsync(File);

        await Assert.ThrowsAsync<ArgumentException>(() => Templates().DeleteAsync(StoreId, key, eTag, Ct));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(" ")]
    public async Task DeleteAsync_WithoutAVersion_IsRefused(string eTag)
    {
        _storage.Files[Theme(File)] = Template("product-info");

        await Assert.ThrowsAnyAsync<ArgumentException>(() => Templates().DeleteAsync(StoreId, Key, eTag, Ct));
        Assert.False(_storage.Files.ContainsKey(Theme(File + "-draft")));
    }

    [Theory]
    [InlineData("product")]
    [InlineData("category")]
    [InlineData("page")]
    public async Task DeleteTemplateAsync_DefaultTemplate_IsInvalidAndWritesNothing(string key)
    {
        _storage.Files[Theme($"default/templates/{key}.json")] = Template();

        var result = await Service().DeleteTemplateAsync(Request(key), User, Ct);

        Assert.Equal((SiteBuilderOperationStatus.Invalid, ThemeTemplateService.NotDeletableMessage), (result.Status, result.Error));
        Assert.Empty(_storage.Written);
    }

    [Theory]
    [InlineData("not a key")]
    [InlineData(null)]
    public async Task DeleteTemplateAsync_NotATemplateKey_IsInvalid(string key)
    {
        var result = await Service().DeleteTemplateAsync(Request(key, await VersionOfAsync(File)), User, Ct);

        Assert.Equal(SiteBuilderOperationStatus.Invalid, result.Status);
        Assert.StartsWith("key must be a template key", result.Error, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null, SiteBuilderOperationStatus.VersionRequired)]
    [InlineData(" ", SiteBuilderOperationStatus.VersionRequired)]
    [InlineData("\"v1\"", SiteBuilderOperationStatus.Invalid)]
    public async Task DeleteTemplateAsync_NoOrMalformedVersion_IsRefusedAndWritesNothing(string eTag, SiteBuilderOperationStatus expected)
    {
        _storage.Files[Theme(File)] = Template("product-info");
        _storage.Written.Clear();

        var result = await Service().DeleteTemplateAsync(Request(Key, eTag), User, Ct);

        Assert.Equal(expected, result.Status);
        Assert.Empty(_storage.Written);
    }

    [Fact]
    public async Task DeleteTemplateAsync_RuleOfTheDraftPicksIt_IsRefusedWithTheRuleAndWritesNothing()
    {
        _storage.Files[Theme(File)] = Template("product-info");
        _storage.Files[Theme(Rules)] = """{ "product": [] }""";
        _storage.Files[Theme(Rules + "-draft")] =
            $$"""{ "product": [ { "id": "video", "template": "product.other" }, { "id": "bikes", "template": "{{Key}}", "when": { "category": ["bikes"] } } ] }""";
        var request = await RequestAsync();
        _storage.Written.Clear();

        var result = await Service().DeleteTemplateAsync(request, User, Ct);

        Assert.Equal(SiteBuilderOperationStatus.Invalid, result.Status);
        var rule = Assert.Single(result.Value.References);
        Assert.Equal((ThemeTemplateReference.RuleKind, "bikes", "product", 2), (rule.Kind, rule.Id, rule.PageType, rule.Position));
        Assert.Null(rule.Name);
        Assert.Equal(["product rule 'bikes' (number 2)"], result.Errors);
        Assert.Empty(_storage.Written);
        Assert.Empty(_storage.Events);
    }

    [Fact]
    public async Task DeleteTemplateAsync_TemplateTheStorefrontHasBuiltIn_IsDeletedThoughTheDefaultRulesPickIt()
    {
        // without a rules file the storefront gives B2C stores product.b2c
        _storage.Files[Theme("default/templates/product.b2c.json")] = Template("product-info");

        var result = await Service().DeleteTemplateAsync(await RequestAsync("product.b2c"), User, Ct);

        Assert.True(result.Succeeded);
        Assert.Empty(result.Value.References);
        Assert.Equal(ThemeTemplateDeletion.Tombstone, _storage.Files[Theme("default/templates/product.b2c.json-draft")]);
    }

    [Fact]
    public async Task DeleteTemplateAsync_RuleNamingItWithSpaces_DoesNotKeepIt_AsTheStorefrontMatchesTheNameExactly()
    {
        _storage.Files[Theme(File)] = Template("product-info");
        _storage.Files[Theme(Rules)] = $$"""{ "product": [ { "id": "video", "template": " {{Key}} " } ] }""";

        var result = await Service().DeleteTemplateAsync(await RequestAsync(), User, Ct);

        Assert.True(result.Succeeded);
        Assert.Empty(result.Value.References);
    }

    [Fact]
    public async Task FindReferencesAsync_TemplateTheStorefrontHasBuiltIn_ListsTheRulesThatNameIt()
    {
        _storage.Files[Theme(Rules)] = """{ "product": [ { "id": "b2c", "template": "product.b2c" } ] }""";

        var references = await Templates().FindReferencesAsync(StoreId, "product.b2c", Ct);

        Assert.Equal(["product rule 'b2c' (number 1)"], references.Select(ThemeTemplateDeletion.Describe));
    }

    [Fact]
    public async Task DeleteTemplateAsync_PageNamesIt_IsRefusedWithThePage()
    {
        _storage.Files[Theme("default/templates/page.landing.json")] = Template("page-content");
        _pages.References["page.landing"] =
            [new ThemeTemplateReference { Kind = ThemeTemplateReference.PageKind, Id = "g1", Name = "Spring sale", Permalink = "/spring", CultureName = "en-US" }];

        var result = await Service().DeleteTemplateAsync(await RequestAsync("page.landing"), User, Ct);

        Assert.Equal(SiteBuilderOperationStatus.Invalid, result.Status);
        Assert.Equal(["page 'Spring sale' (/spring, en-US, draft)"], result.Errors);
        Assert.False(_storage.Files.ContainsKey(Theme("default/templates/page.landing.json-draft")));
    }

    [Fact]
    public async Task DeleteTemplateAsync_ManyPagesNameIt_ListsTenAndCountsTheOthers()
    {
        _storage.Files[Theme("default/templates/page.landing.json")] = Template("page-content");
        _pages.References["page.landing"] = Enumerable.Range(1, 100)
            .Select(i => new ThemeTemplateReference { Kind = ThemeTemplateReference.PageKind, Id = $"g{i}", Name = $"P{i}", Permalink = $"/p{i}", Published = true })
            .ToList();

        var result = await Service().DeleteTemplateAsync(await RequestAsync("page.landing"), User, Ct);

        Assert.Equal(SiteBuilderOperationStatus.Invalid, result.Status);
        Assert.Equal(11, result.Errors.Count);
        Assert.Equal("and 90 more", result.Errors[^1]);
        Assert.Equal(100, result.Value.References.Count);
    }

    [Fact]
    public async Task DeleteTemplateAsync_TemplateChangedSinceItWasRead_IsAConflict()
    {
        _storage.Files[Theme(File)] = Template("product-info");
        var eTag = await VersionOfAsync(File);
        _storage.Files[Theme(File + "-draft")] = Template("product-info", "text");

        var result = await Service().DeleteTemplateAsync(Request(Key, eTag), User, Ct);

        Assert.Equal(SiteBuilderOperationStatus.Conflict, result.Status);
        Assert.Equal(Template("product-info", "text"), _storage.Files[Theme(File + "-draft")]);
    }

    [Fact]
    public async Task DeleteTemplateAsync_AtTheVersionRead_Succeeds()
    {
        _storage.Files[Theme(File)] = Template("product-info");

        var result = await Service().DeleteTemplateAsync(Request(Key, await VersionOfAsync(File)), User, Ct);

        Assert.True(result.Succeeded);
        Assert.True(result.Value.Published);
    }

    [Fact]
    public async Task DeleteTemplateAsync_NoSuchTemplateOrDeletedAlready_IsNotFound()
    {
        Assert.Equal(SiteBuilderOperationStatus.NotFound, (await Service().DeleteTemplateAsync(await RequestAsync(), User, Ct)).Status);

        _storage.Files[Theme(File)] = Template("product-info");
        _storage.Files[Theme(File + "-draft")] = ThemeTemplateDeletion.Tombstone;

        Assert.Equal(SiteBuilderOperationStatus.NotFound, (await Service().DeleteTemplateAsync(await RequestAsync(), User, Ct)).Status);
    }

    [Theory]
    [InlineData(StoreId, Permissions.Update)]
    [InlineData(StoreId, Permissions.Templates)]
    [InlineData("other", Permissions.Update, Permissions.Templates)]
    public async Task DeleteTemplateAsync_WithoutBothPermissionsForTheStore_IsForbidden(string storeId, params string[] permissions)
    {
        _storage.Files[Theme(File)] = Template("product-info");

        var result = await Service(new FakeAuthorizationService(storeId, permissions)).DeleteTemplateAsync(await RequestAsync(), User, Ct);

        Assert.Equal(SiteBuilderOperationStatus.Forbidden, result.Status);
        Assert.False(_storage.Files.ContainsKey(Theme(File + "-draft")));
    }

    [Fact]
    public async Task DeleteTemplateAsync_ReadOnlyInAnotherStore_IsForbiddenWhateverTheGlobalPermissions()
    {
        _storage.Files[Theme(File)] = Template("product-info");

        var result = await Service(FakeAuthorizationService.ReadScopedTo("other", Permissions.Update, Permissions.Templates))
            .DeleteTemplateAsync(await RequestAsync(), User, Ct);

        Assert.Equal(SiteBuilderOperationStatus.Forbidden, result.Status);
        Assert.False(_storage.Files.ContainsKey(Theme(File + "-draft")));
    }

    [Fact]
    public async Task DeleteTemplateAsync_WithBothPermissionsForTheStore_Succeeds()
    {
        _storage.Files[Theme(File)] = Template("product-info");

        var result = await Service(new FakeAuthorizationService(StoreId, Permissions.Update, Permissions.Templates)).DeleteTemplateAsync(await RequestAsync(), User, Ct);

        Assert.True(result.Succeeded);
    }

    [Fact]
    public async Task DeletedTemplate_ReadsAsNoFileAndIsListedAsDeleted()
    {
        _storage.Files[Theme(File)] = Template("product-info");
        await DeleteAsync();

        var read = await Drafts().ReadAsync(StoreId, File, Ct);
        var status = await Publisher().GetStatusAsync(StoreId, Ct);

        Assert.Null(read.Content);
        Assert.Equal(["templates/product.with-video.json"], status.DeletedDrafts);
        Assert.Equal(["templates/product.with-video.json"], status.Drafts);
        Assert.Empty(status.NewDrafts);
    }

    [Fact]
    public async Task DiscardOfTheDraft_BringsTheTemplateBack()
    {
        _storage.Files[Theme(File)] = Template("product-info");
        await DeleteAsync();
        var dryRun = await TestServices.Designer(new NoContentHistory(), themeDrafts: Drafts(), themes: _themes)
            .PreviewDiscardAsync(new DesignerDiscardCommand { StoreId = StoreId, ThemeFiles = [File] }, User, Ct);

        var discarded = await Drafts().DiscardDraftsAsync(StoreId, [File], new Dictionary<string, string> { [File] = Assert.Single(dryRun.Objects).ETag },
            _ => Task.CompletedTask, Ct);

        Assert.Equal(DraftDiscardStatus.Discarded, Assert.Single(discarded).Status);
        Assert.False(_storage.Files.ContainsKey(Theme(File + "-draft")));
        Assert.Equal(Template("product-info"), (await Drafts().ReadAsync(StoreId, File, Ct)).Content);
    }

    [Fact]
    public async Task SaveOverTheDeletion_WritesTheTemplateAgain()
    {
        _storage.Files[Theme(File)] = Template("product-info");
        await DeleteAsync();
        var eTag = await VersionOfAsync(File);

        await Drafts().SaveDraftsAsync(StoreId, new Dictionary<string, string> { [File] = Template("product-info", "text") },
            new Dictionary<string, string> { [File] = eTag }, _ => Task.FromResult(0), Ct);

        Assert.Equal(Template("product-info", "text"), (await Drafts().ReadAsync(StoreId, File, Ct)).Content);
        Assert.Empty((await Publisher().GetStatusAsync(StoreId, Ct)).DeletedDrafts);
    }

    [Fact]
    public async Task Publish_DeletedTemplate_RemovesTheLiveFileAndLeavesItOutOfTheSnapshot()
    {
        await SeedCatalogAsync();
        _storage.Files[Theme(File)] = Template("product-info");
        _storage.Files[Theme("default/templates/product.json")] = Template("product-info");
        await DeleteAsync();

        var publication = await Publisher().PublishAsync(StoreId, _catalog, User, Ct);

        Assert.False(_storage.Files.ContainsKey(Theme(File)));
        Assert.False(_storage.Files.ContainsKey(Theme(File + "-draft")));
        var snapshot = JObject.Parse(_storage.Files[Theme($"default/snapshots/{publication}/en-US.json")]);
        Assert.Equal(["product"], ((JObject)snapshot["templates"]).Properties().Select(x => x.Name));
        Assert.Empty((await Publisher().GetStatusAsync(StoreId, Ct)).Drafts);
    }

    [Fact]
    public async Task Publish_DeletedTemplateARuleStillPicks_IsRefusedAndKeepsTheTemplate()
    {
        await SeedCatalogAsync();
        _storage.Files[Theme(File)] = Template("product-info");
        await DeleteAsync();
        // a rule added after the delete, as a rules save does not look at the templates
        _storage.Files[Theme(Rules + "-draft")] = $$"""{ "product": [ { "id": "video", "template": "{{Key}}" } ] }""";

        var error = await Assert.ThrowsAsync<ThemeValidationException>(() => Publisher().PublishAsync(StoreId, _catalog, User, Ct));

        Assert.Contains("templates/product.with-video.json: the draft deletes the template, but these still name it: product rule 'video' (number 1)", error.Errors);
        Assert.True(_storage.Files.ContainsKey(Theme(File)));
        Assert.False(_storage.Files.ContainsKey(Theme(Pointer)));
    }

    [Fact]
    public async Task PublishDryRun_DeletedTemplateAPageStillNames_IsRefused()
    {
        await SeedCatalogAsync();
        _storage.Files[Theme("default/templates/page.landing.json")] = Template("page-content");
        await DeleteAsync("page.landing");
        _pages.References["page.landing"] =
            [new ThemeTemplateReference { Kind = ThemeTemplateReference.PageKind, Id = "g1", Name = "Spring sale", Permalink = "/spring", Published = true }];

        var error = await Assert.ThrowsAsync<ThemeValidationException>(() => Publisher().PreviewPublishAsync(StoreId, _catalog, Ct));

        Assert.Contains("templates/page.landing.json: the draft deletes the template, but these still name it: page 'Spring sale' (/spring, published)", error.Errors);
    }

    [Fact]
    public async Task PublishDryRun_ShowsTheDeletedTemplateAsRemovedAndWarnsOfIt()
    {
        await SeedCatalogAsync();
        _storage.Files[Theme(File)] = Template("product-info");
        await DeleteAsync();

        var result = await Service().PublishAsync(new ThemePublishOperationRequest { StoreId = StoreId, CatalogHash = _catalog, DryRun = true }, User, Ct);

        var change = Assert.Single(result.Preview.Objects);
        Assert.Equal((File, "status", "Published", "Removed"), (change.ObjectId, change.Fields.Single().Name, change.Fields[0].From, change.Fields[0].To));
        Assert.Contains($"{File}: the publication removes the template from the live site.", result.Preview.Warnings);
    }

    [Fact]
    public async Task PublishDryRun_DeletedTemplateTheStorefrontHasBuiltIn_WarnsThatItsOwnTakesItsPlace()
    {
        await SeedCatalogAsync();
        _storage.Files[Theme("default/templates/product.b2c.json")] = Template("product-info");
        await DeleteAsync("product.b2c");

        var result = await Service().PublishAsync(new ThemePublishOperationRequest { StoreId = StoreId, CatalogHash = _catalog, DryRun = true }, User, Ct);

        Assert.Contains("default/templates/product.b2c.json: the publication removes the theme's own template; the storefront's built-in one takes its place.",
            result.Preview.Warnings);
    }

    [Fact]
    public async Task Publish_DeletedTemplateTheStorefrontHasBuiltIn_IsPutLiveThoughARuleNamesIt()
    {
        await SeedCatalogAsync();
        _storage.Files[Theme("default/templates/product.b2c.json")] = Template("product-info");
        await DeleteAsync("product.b2c");
        _storage.Files[Theme(Rules + "-draft")] = """{ "product": [ { "id": "b2c", "template": "product.b2c" } ] }""";

        await Publisher().PublishAsync(StoreId, _catalog, User, Ct);

        Assert.False(_storage.Files.ContainsKey(Theme("default/templates/product.b2c.json")));
        Assert.True(_storage.Files.ContainsKey(Theme(Pointer)));
    }

    [Fact]
    public async Task Publish_AbortedAfterTheDeletedTemplatesLiveFileIsRemoved_PutsItBack()
    {
        await SeedCatalogAsync();
        _storage.Files[Theme(File)] = Template("product-info");
        await DeleteAsync();
        using var request = new CancellationTokenSource();
        _storage.BeforeRemove = file =>
        {
            if (file == Theme(File))
            {
                request.Cancel();
            }
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Publisher().PublishAsync(StoreId, _catalog, null, request.Token));

        Assert.Equal(Template("product-info"), _storage.Files[Theme(File)]);
        Assert.Equal(ThemeTemplateDeletion.Tombstone, _storage.Files[Theme(File + "-draft")]);
    }

    [Fact]
    public async Task Publish_DeletionMarkerInADefaultTemplate_IsContentAndRemovesNoFile()
    {
        await SeedCatalogAsync();
        _storage.Files[Theme("default/templates/product.json")] = Template("product-info");
        _storage.Files[Theme("default/templates/product.json-draft")] = ThemeTemplateDeletion.Tombstone;

        Assert.Empty((await Publisher().GetStatusAsync(StoreId, Ct)).DeletedDrafts);
        Assert.Equal(ThemeTemplateDeletion.Tombstone, (await Drafts().ReadAsync(StoreId, "default/templates/product.json", Ct)).Content);

        await Publisher().PublishAsync(StoreId, _catalog, User, Ct);

        Assert.Equal(ThemeTemplateDeletion.Tombstone, _storage.Files[Theme("default/templates/product.json")]);
    }

    [Fact]
    public async Task DeleteTemplateEndpoint_TemplateInUse_AnswersConflictWithTheReferences()
    {
        _storage.Files[Theme(File)] = Template("product-info");
        _storage.Files[Theme(Rules)] = $$"""{ "product": [ { "id": "video", "template": "{{Key}}" } ] }""";

        var response = await Controller().DeleteTemplate(StoreId, Key, await VersionOfAsync(File), Ct);

        var conflict = Assert.IsType<ConflictObjectResult>(response.Result);
        Assert.Contains("\"references\":[{\"kind\":\"rule\",\"id\":\"video\"", PlatformJson.Serialize(conflict.Value));
    }

    [Fact]
    public async Task DeleteTemplateEndpoint_WithoutAVersion_AnswersPreconditionRequiredAndDeletesNothing()
    {
        _storage.Files[Theme(File)] = Template("product-info");

        var response = await Controller().DeleteTemplate(StoreId, Key, eTag: null, Ct);

        Assert.Equal(StatusCodes.Status428PreconditionRequired, Assert.IsType<ObjectResult>(response.Result).StatusCode);
        Assert.False(_storage.Files.ContainsKey(Theme(File + "-draft")));
    }

    [Fact]
    public async Task DeleteTemplateEndpoint_TemplateNotInUse_AnswersTheDeletion()
    {
        _storage.Files[Theme(File)] = Template("product-info");

        var response = await Controller().DeleteTemplate(StoreId, Key, await VersionOfAsync(File), Ct);

        var ok = Assert.IsType<OkObjectResult>(response.Result);
        Assert.True(((ThemeTemplateDeleteResult)ok.Value).Published);
    }

    [Theory]
    [InlineData("""{"$deleted":true}""", true)]
    [InlineData("""{ "$deleted": true }""", true)]
    [InlineData("""{"$deleted":false}""", false)]
    [InlineData("""{"$deleted":true,"content":[]}""", false)]
    [InlineData("""{"settings":{},"content":[]}""", false)]
    [InlineData("not json $deleted", false)]
    [InlineData(null, false)]
    public void IsTombstone_TellsTheDraftOfADeletedTemplate(string content, bool expected)
    {
        Assert.Equal(expected, ThemeTemplateDeletion.IsTombstone(content));
    }

    private ThemeTemplateService Templates() => new(_themes, _pages, _lock, _storage);

    private ThemeDraftService Drafts() => new(_themes, _lock, _storage, NullLogger<ThemeDraftService>.Instance);

    private ThemeOperationService Service(FakeAuthorizationService authorization = null) =>
        TestServices.ThemeOperations(authorization ?? new FakeAuthorizationService(true), Publisher(), storeId: StoreId, themeTemplateService: Templates());

    private ThemeController Controller() =>
        new(Service(), new SchemaCatalogService(_themes), new ThemePaletteService(), new FakeAuthorizationService(true), RequestValidators.Stores(StoreId),
            new ThemePaletteGenerationRequestValidator(new ThemePaletteTokensValidator()), new ThemePaletteCheckRequestValidator(new ThemePaletteTokensValidator()))
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = User } },
        };

    private ThemePublisher Publisher() =>
        new(_themes, TestServices.ThemeSnapshotBuilder(), new ThemeValidator(), _stores, new SchemaCatalogService(_themes), _lock, _storage, new NoContentHistory(),
            Options.Create(new ThemeSnapshotOptions()), NullLogger<ThemePublisher>.Instance, new SiteBuilderContentGuard(), new ThemePaletteService(),
            TestServices.CustomSectionValidator(), _pages, () => TestServices.CustomSectionUrlPolicy(),
            TestServices.FileExtensions(), TestServices.ThemeCssValidator());

    private static ThemeTemplateDeleteRequest Request(string key, string eTag = null) => new() { StoreId = StoreId, Key = key, ETag = eTag };

    private async Task<ThemeTemplateDeleteRequest> RequestAsync(string key = Key) => Request(key, await VersionOfAsync(TemplateFile(key)));

    private async Task<ThemeTemplateDeleteResult> DeleteAsync(string key = Key) =>
        await Templates().DeleteAsync(StoreId, key, await VersionOfAsync(TemplateFile(key)), Ct);

    private async Task<string> VersionOfAsync(string path) => (await Drafts().ReadAsync(StoreId, path, Ct)).ETag;

    private static string TemplateFile(string key) => $"default/{ThemeStorage.GetTemplateFile(key)}";

    private EntryState ChangedEntryState() =>
        Assert.Single(Assert.Single(_storage.Events.OfType<SiteBuilderContentChangedEvent>()).ChangedEntries).EntryState;

    private async Task SeedCatalogAsync()
    {
        var catalog = new JObject { ["hash"] = "catalog", ["sections"] = new JObject { ["product-info"] = new JObject(), ["text"] = new JObject() } };
        _catalog = await new SchemaCatalogService(_themes).SaveAsync(StoreId, catalog.ToString(), Ct);
    }

    private static string Theme(string path) => $"sitebuilder/{StoreId}/{path}";

    private static string Template(params string[] sections) =>
        new JObject
        {
            ["settings"] = new JObject(),
            ["content"] = new JArray(sections.Select((type, i) => new JObject { ["id"] = $"s{i}", ["type"] = type })),
        }.ToString();

    private sealed class FakePageReferences : IThemeTemplatePageReferenceService
    {
        public Dictionary<string, IList<ThemeTemplateReference>> References { get; } = [];

        public Task<IList<ThemeTemplateReference>> FindAsync(string storeId, string key, CancellationToken cancellationToken = default) =>
            Task.FromResult(References.TryGetValue(key, out var references) ? references : (IList<ThemeTemplateReference>)[]);
    }
}
