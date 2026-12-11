using System;
using System.IO;
using System.Linq;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using VirtoCommerce.SiteBuilder.Core;
using VirtoCommerce.SiteBuilder.Core.GitContent;
using VirtoCommerce.SiteBuilder.Core.Models;
using VirtoCommerce.SiteBuilder.Data.Services;
using VirtoCommerce.SiteBuilder.Data.Theme;
using VirtoCommerce.SiteBuilder.Web.Controllers.Api;
using VirtoCommerce.StoreModule.Core.Model;
using Xunit;
using Fakes = VirtoCommerce.SiteBuilder.Tests.PublishedRenameContentPreservationTests;
using Permissions = VirtoCommerce.SiteBuilder.Core.ModuleConstants.Security.Permissions;

namespace VirtoCommerce.SiteBuilder.Tests;

public class SiteBuilderQueryServicesTests
{
    private const string Schemas = "themes/s1/default/config/schemas";

    private readonly FakeBlobStorage _live = new();
    private readonly Fakes.FakeGroupedPageService _pages = new();
    private readonly FakeStoreService _stores = new(new Store { Id = "s1", SecureUrl = "https://shop.example/", DynamicProperties = [] },
        new Store { Id = "s2", DynamicProperties = [] });

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static ClaimsPrincipal User { get; } = new(new ClaimsIdentity([new Claim(ClaimTypes.Name, "alice")], "test"));

    [Fact]
    public async Task ListTemplatesAsync_DefaultAndAlternateTemplates_TellsWhichArePublishedAndWhichHaveDrafts()
    {
        _live.Files["sitebuilder/s1/default/templates/product.json"] = "{}";
        _live.Files["sitebuilder/s1/default/templates/product.json-draft"] = "{}";
        _live.Files["sitebuilder/s1/default/templates/product.with-video.json-draft"] = "{}";
        _live.Files["sitebuilder/s1/default/templates/category.json"] = "{}";
        _live.Files["sitebuilder/s1/default/templates/notes.txt"] = "";
        _live.Files["sitebuilder/s1/default/templates/old/page.json"] = "{}";

        var result = await ContentQueries().ListTemplatesAsync(new SiteBuilderThemeQueryRequest { StoreId = "s1" }, User, Ct);

        Assert.Equal(
            """[{"key":"category","type":"category","isDefault":true,"published":true,"hasDraft":false,"deleted":false},{"key":"product","type":"product","isDefault":true,"published":true,"hasDraft":true,"deleted":false},{"key":"product.with-video","type":"product","isDefault":false,"published":false,"hasDraft":true,"deleted":false}]""",
            PlatformJson.Serialize(result.Value));
    }

    [Fact]
    public async Task ListTemplatesAsync_TemplateWhoseDraftDeletesIt_IsMarkedDeleted()
    {
        _live.Files["sitebuilder/s1/default/templates/product.with-video.json"] = "{}";
        _live.Files["sitebuilder/s1/default/templates/product.with-video.json-draft"] = ThemeTemplateDeletion.Tombstone;
        _live.Files["sitebuilder/s1/default/templates/product.other.json-draft"] = "{}";

        var result = await ContentQueries().ListTemplatesAsync(new SiteBuilderThemeQueryRequest { StoreId = "s1" }, User, Ct);

        Assert.Equal([("product.other", false, true, false), ("product.with-video", true, true, true)],
            result.Value.Select(x => (x.Key, x.Published, x.HasDraft, x.Deleted)));
    }

    [Fact]
    public async Task ListCustomSectionTypesAsync_PublishedAndDraftOnlyTypes_ListsEachTypeOnce()
    {
        _live.Files["sitebuilder/s1/default/custom-sections/custom-promo.json"] = "{}";
        _live.Files["sitebuilder/s1/default/custom-sections/custom-promo.json-draft"] = "{}";
        _live.Files["sitebuilder/s1/default/custom-sections/custom-hero.json-draft"] = "{}";
        _live.Files["sitebuilder/s1/default/custom-sections/notes.txt"] = "";

        var result = await ContentQueries().ListCustomSectionTypesAsync(new SiteBuilderThemeQueryRequest { StoreId = "s1" }, User, Ct);

        Assert.Equal(["custom-hero", "custom-promo"], result.Value.Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task ReadFileAsync_SettingsInTheThemeFolder_AreCopiedOnceAndADeployDoesNotRevertThem()
    {
        _live.Files["themes/s1/default/config/settings_data.json"] = "published before the upgrade";
        var request = new SiteBuilderFileReadRequest { StoreId = "s1", ContentType = "themes", Path = "default/config/settings_data.json", Draft = true };

        Assert.Equal("published before the upgrade", await ReadAsync(request));

        _live.Files["themes/s1/default/config/settings_data.json"] = "deployed since";
        Assert.Equal("published before the upgrade", await ReadAsync(request));

        _live.Files["sitebuilder/s1/default/config/settings_data.json-draft"] = "draft";
        Assert.Equal("draft", await ReadAsync(request));
    }

    [Fact]
    public async Task ReadFileAsync_LiquidTemplateOfThePackage_IsReadFromTheThemeFolderAsADeployLeavesIt()
    {
        _live.Files["themes/s1/default/templates/index.liquid"] = "first";
        var request = new SiteBuilderFileReadRequest { StoreId = "s1", ContentType = "themes", Path = "default/templates/index.liquid" };
        Assert.Equal("first", await ReadAsync(request));

        _live.Files["themes/s1/default/templates/index.liquid"] = "deployed since";

        Assert.Equal("deployed since", await ReadAsync(request));
        Assert.DoesNotContain(_live.Files.Keys, x => x.StartsWith("sitebuilder/s1/default/templates/", StringComparison.Ordinal));
    }

    [Fact]
    public async Task SearchFilesAsync_KeywordOverTheThemeFolder_LeavesOutTheCopiesOfTheBuildersFiles()
    {
        const string page = """{ "settings": { "name": "Product", "permalink": "/product" } }""";
        _live.Files["themes/s1/default/templates/product.json"] = page;
        _live.Files["themes/s1/default/content/pages/product.json"] = page;

        var result = await ContentQueries().SearchFilesAsync(
            new SiteBuilderFileSearchRequest { StoreId = "s1", ContentType = "themes", Folder = "default", Keyword = "product" }, User, Ct);

        Assert.Equal(["default/content/pages/product.json"], result.Value.Select(x => x.Path));
    }

    [Fact]
    public async Task SearchFilesAsync_FolderTheBuilderKeeps_IsSearchedInTheBuildersRootThatADeployDoesNotRevert()
    {
        _live.Files["themes/s1/default/templates/product.json"] = """{ "settings": { "name": "Before", "permalink": "/product" } }""";
        var request = new SiteBuilderFileSearchRequest { StoreId = "s1", ContentType = "themes", Folder = "default/templates" };

        Assert.Equal([("default/templates/product.json", "Before")], (await ContentQueries().SearchFilesAsync(request, User, Ct)).Value.Select(x => (x.Path, x.Name)));

        _live.Files["themes/s1/default/templates/product.json"] = """{ "settings": { "name": "Deployed since", "permalink": "/product" } }""";

        Assert.Equal([("default/templates/product.json", "Before")], (await ContentQueries().SearchFilesAsync(request, User, Ct)).Value.Select(x => (x.Path, x.Name)));
    }

    [Fact]
    public async Task GetTemplates_TemplatesOfTheThemeFolder_AnswersThemFromTheBuildersRoot()
    {
        _live.Files["themes/s1/default/templates/product.with-video.json"] = "{}";

        var result = await Controller().GetTemplates("s1", null);

        Assert.Equal("""[{"key":"product.with-video","type":"product","isDefault":false,"published":true,"hasDraft":false,"deleted":false}]""",
            PlatformJson.Serialize(Assert.IsType<OkObjectResult>(result.Result).Value));
        Assert.Contains("sitebuilder/s1/default/templates/product.with-video.json", _live.Files.Keys);
    }

    [Fact]
    public async Task GetCustomSectionTypes_TypesOfTheThemeFolder_AnswersThemFromTheBuildersRoot()
    {
        _live.Files["themes/s1/default/custom-sections/custom-promo.json"] = "{}";

        var result = await Controller().GetCustomSectionTypes("s1", null);

        Assert.Equal("""["custom-promo"]""", PlatformJson.Serialize(Assert.IsType<OkObjectResult>(result.Result).Value));
        Assert.Contains("sitebuilder/s1/default/custom-sections/custom-promo.json", _live.Files.Keys);
    }

    private async Task<string> ReadAsync(SiteBuilderFileReadRequest request)
    {
        var result = await ContentQueries().ReadFileAsync(request, User, Ct);
        using var reader = new StreamReader(result.Value.Stream);

        return await reader.ReadToEndAsync(Ct);
    }

    [Fact]
    public async Task ListTemplatesAsync_UserOfAnotherStoreAskingForAnUnknownOne_IsForbiddenBeforeTheRequestIsChecked()
    {
        var request = new SiteBuilderThemeQueryRequest { StoreId = "unknown", BindingErrors = ["The value is not valid."] };

        var result = await ContentQueries(new FakeAuthorizationService("s2", Permissions.Read)).ListTemplatesAsync(request, User, Ct);

        Assert.Equal(SiteBuilderOperationStatus.Forbidden, result.Status);
    }

    [Fact]
    public async Task ListTemplatesAsync_ValueThatDidNotBind_IsInvalid()
    {
        var request = new SiteBuilderThemeQueryRequest { StoreId = "s1", BindingErrors = ["The value is not valid."] };

        var result = await ContentQueries().ListTemplatesAsync(request, User, Ct);

        Assert.Equal((SiteBuilderOperationStatus.Invalid, "The value is not valid."), (result.Status, result.Error));
    }

    [Fact]
    public async Task GetSchemasCatalog_Schemas_AnswersTheCatalogWithoutInternalAndStaticEntries()
    {
        _live.Files[$"{Schemas}/sections/banner.json"] = """{ "name": "Banner", "description": "A banner. Use when: always.", "icon": "x" }""";
        _live.Files[$"{Schemas}/sections/page-settings.json"] = """{ "name": "Page settings", "static": true, "settings": [] }""";
        _live.Files[$"{Schemas}/sections/_internal.json"] = """{ "name": "Internal" }""";
        _live.Files[$"{Schemas}/templates/product.json"] = """{ "name": "Product", "previewUrl": "/p" }""";
        _live.Files[$"{Schemas}/shared/_sections.json"] = """{ "name": "Shared", "description": "Not listed." }""";

        var result = await Controller().GetSchemasCatalog("s1", null);

        var content = Assert.IsType<ContentResult>(result);
        Assert.Equal("application/json", content.ContentType);
        Assert.Equal(
            """{"sections":[{"key":"banner","name":"Banner","description":"A banner."}],"templates":[{"key":"product","name":"Product"}],"blocks":[],"objects":[],"shared":[{"key":"_sections","name":"Shared"}]}""",
            content.Content);
    }

    [Fact]
    public async Task GetObjects_Schemas_AnswersThemAsTheEndpointAlwaysHas()
    {
        _live.Files[$"{Schemas}/objects/menu.json"] = """{ "name": "Menu" }""";

        var objects = await Controller().GetObjects("s1", null);

        Assert.Equal("""{"menu": { "name": "Menu" }}""", Assert.IsType<OkObjectResult>(objects).Value);
    }

    [Theory]
    [InlineData("sections", "_internal")]
    [InlineData("sections", "missing")]
    public async Task GetSchemaByKey_InternalOrMissingSchema_IsNotFoundNamingIt(string kind, string key)
    {
        _live.Files[$"{Schemas}/sections/_internal.json"] = "{}";

        var result = await Controller().GetSchemaByKey("s1", null, kind, key);

        Assert.Equal($$"""{"kind":"{{kind}}","key":"{{key}}"}""", PlatformJson.SerializeBody(Assert.IsType<NotFoundObjectResult>(result)));
    }

    [Fact]
    public async Task GetSchemaAsync_SharedInternalSchema_IsServed()
    {
        _live.Files[$"{Schemas}/shared/_sections.json"] = """{ "settings": [] }""";

        var result = await ContentQueries().GetSchemaAsync(new SiteBuilderSchemaQueryRequest { StoreId = "s1", Kind = "shared", Key = "_sections" }, User, Ct);

        Assert.Equal("""{ "settings": [] }""", result.Value);
    }

    [Fact]
    public async Task GetSchemaByKey_Template_CarriesTheFieldsOfTheStaticSections()
    {
        _live.Files[$"{Schemas}/templates/product.json"] = """{ "name": "Product", "settings": [] }""";
        _live.Files[$"{Schemas}/sections/seo.json"] = """{ "static": "top", "settings": [ { "id": "title", "type": "string" } ] }""";

        var result = await Controller().GetSchemaByKey("s1", null, "templates", "product");

        Assert.Equal("""{"name":"Product","settings":[{"id":"title","type":"string"}]}""", Assert.IsType<ContentResult>(result).Content);
    }

    [Fact]
    public async Task GetSettings_NoBuilderSettings_AnswersAnEmptyObject()
    {
        var result = await Controller().GetSettings("s1", null);

        Assert.Equal(("{}", "application/json"), (Assert.IsType<ContentResult>(result).Content, ((ContentResult)result).ContentType));
    }

    [Fact]
    public async Task GetSettings_BuilderSettingsOfAStoreWithoutGit_AnswersTheFileAsStored()
    {
        _live.Files["themes/s1/default/config/builder_settings.json"] = """{ "a": 1 }""";

        var result = await Controller().GetSettings("s1", null);

        var file = Assert.IsType<FileStreamResult>(result);
        Assert.Equal("application/json", file.ContentType);
        Assert.Equal("""{ "a": 1 }""", await new StreamReader(file.FileStream).ReadToEndAsync(Ct));
    }

    [Fact]
    public async Task GetSettings_BuilderSettingsOfAStoreOnGit_AnswersThemWithTheGitDescriptors()
    {
        _live.Files["themes/s1/default/config/builder_settings.json"] = """{ "a": 1, "publish": { "status": "old" } }""";

        var result = await Controller(git: true).GetSettings("s1", null);

        var settings = Newtonsoft.Json.Linq.JObject.Parse(Assert.IsType<ContentResult>(result).Content);
        Assert.Equal(1, (int)settings["a"]!);
        Assert.Equal("/api/site-builder/git/publish-status?storeId={{location.params.storeId}}&path={{path}}&type={{type}}", (string)settings["publish"]!["status"]);
    }

    [Fact]
    public async Task GetTemplate_FileBlobStorageDoesNotHold_IsNotFoundNamingWhereItLooked()
    {
        var result = await Controller().GetTemplate("s1", null, "about-us.page", "pages", draft: true);

        Assert.Equal("""{"basePath":"pages/s1","templatePath":"about-us.page"}""", PlatformJson.SerializeBody(Assert.IsType<NotFoundObjectResult>(result)));
    }

    [Fact]
    public async Task GetTemplate_DraftOfAFileInBlobStorage_AnswersItElseWhatIsLive()
    {
        _live.Files["pages/s1/about-us.page"] = """{ "live": true }""";

        var result = await Controller().GetTemplate("s1", null, "about-us.page", "pages", draft: true);

        Assert.Equal("""{ "live": true }""", await new StreamReader(Assert.IsType<FileStreamResult>(result).FileStream).ReadToEndAsync(Ct));
    }

    [Fact]
    public async Task GetDesignerStorefront_StoreUserWorksIn_AnswersTheStoresUrl()
    {
        var result = await Controller().GetDesignerStorefront("s1");

        Assert.Equal("""{"url":"https://shop.example/","previewPath":"/designer-preview","assetsBaseUrl":"https://cdn.example/assets/"}""", PlatformJson.SerializeBody(result));
    }

    [Fact]
    public async Task GitPreview_StoreWithoutGit_IsNotFound()
    {
        var result = await Controller().GitPreview("s1", "about-us.page", "pages");

        Assert.IsType<NotFoundResult>(result);
    }

    [Fact]
    public async Task GetGroupedPagePreviewAsync_Page_AnswersTheStorefrontsPreviewOfIt()
    {
        _pages.SeedGroup(new GroupedSiteBuilderPage { Id = "g1", StoreId = "s1", Pages = [] });

        var result = await Previews().GetGroupedPagePreviewAsync(new GroupedPageQueryRequest { GroupId = "g1" }, User, Ct);

        // a preview link, which shows the draft to whoever opens it; the group id alone shows only what is published
        var url = new Uri(result.Value.Url);
        Assert.Equal("https://shop.example/designer-preview", url.GetLeftPart(UriPartial.Path));
        var pageId = Uri.UnescapeDataString(url.Query["?pageId=".Length..]);
        Assert.StartsWith(ModuleConstants.Security.PreviewAuth.PageLinkPrefix, pageId);
        Assert.Equal("g1", TestServices.PreviewAccess().ReadPageLink("s1", pageId));
        Assert.Null(TestServices.PreviewAccess().ReadPageLink("s2", pageId));
    }

    [Fact]
    public async Task GetGroupedPagePreviewAsync_PageOfAnotherStoreOrNone_IsForbiddenOrNotFound()
    {
        _pages.SeedGroup(new GroupedSiteBuilderPage { Id = "g1", StoreId = "s1", Pages = [] });
        var previews = Previews(new FakeAuthorizationService("s2", Permissions.Read));

        Assert.Equal(SiteBuilderOperationStatus.Forbidden, (await previews.GetGroupedPagePreviewAsync(new GroupedPageQueryRequest { GroupId = "g1" }, User, Ct)).Status);
        Assert.Equal(SiteBuilderOperationStatus.NotFound, (await previews.GetGroupedPagePreviewAsync(new GroupedPageQueryRequest { GroupId = "g2" }, User, Ct)).Status);
    }

    [Fact]
    public async Task GetGroupedPagePreviewAsync_StoreWithoutAStorefrontUrl_IsInvalid()
    {
        _pages.SeedGroup(new GroupedSiteBuilderPage { Id = "g1", StoreId = "s2", Pages = [] });

        var result = await Previews().GetGroupedPagePreviewAsync(new GroupedPageQueryRequest { GroupId = "g1" }, User, Ct);

        Assert.Equal(SiteBuilderOperationStatus.Invalid, result.Status);
        Assert.Contains("has no storefront url", result.Error);
    }

    [Theory]
    [InlineData("product", "https://shop.example/printers/epson")]
    [InlineData("product.with-video", "https://shop.example/printers/epson")]
    [InlineData("page", "https://shop.example/about")]
    public async Task GetTemplatePreviewAsync_TemplateOfAType_AnswersTheSamplePageItsSchemaNames(string key, string url)
    {
        _live.Files[$"{Schemas}/templates/product.json"] = """{ "previewUrl": "/printers/epson", "previewMessage": { "templateKey": "product" } }""";
        _live.Files[$"{Schemas}/templates/page.json"] = """{ "type": "pages", "previewUrl": "about" }""";

        var result = await Previews().GetTemplatePreviewAsync(new SiteBuilderTemplatePreviewRequest { StoreId = "s1", TemplateKey = key }, User, Ct);

        Assert.Equal(url, result.Value.Url);
    }

    [Theory]
    [InlineData("category", SiteBuilderOperationStatus.NotFound)]
    [InlineData("blog", SiteBuilderOperationStatus.Invalid)]
    public async Task GetTemplatePreviewAsync_TemplateWithoutASamplePageOrNotATemplate_IsRefused(string key, SiteBuilderOperationStatus status)
    {
        _live.Files[$"{Schemas}/templates/product.json"] = """{ "previewUrl": "/printers/epson" }""";

        var result = await Previews().GetTemplatePreviewAsync(new SiteBuilderTemplatePreviewRequest { StoreId = "s1", TemplateKey = key }, User, Ct);

        Assert.Equal(status, result.Status);
    }

    [Fact]
    public async Task GetTemplatePreviewAsync_UserOfAnotherStoreSendingABadKey_IsForbiddenFirst()
    {
        var request = new SiteBuilderTemplatePreviewRequest { StoreId = "s1", TemplateKey = "blog" };

        var result = await Previews(new FakeAuthorizationService("s2", Permissions.Read)).GetTemplatePreviewAsync(request, User, Ct);

        Assert.Equal(SiteBuilderOperationStatus.Forbidden, result.Status);
    }

    [Fact]
    public async Task GroupedPublishStatus_Page_WritesWhetherItIsPublishedAndHasChanges()
    {
        _pages.SeedGroup(new GroupedSiteBuilderPage
        {
            Id = "g1",
            StoreId = "s1",
            Pages = [new SiteBuilderPage { Id = "p1", StoreId = "s1", Status = ModuleConstants.PageStatuses.Published }, new SiteBuilderPage { Id = "p2", StoreId = "s1", Status = ModuleConstants.PageStatuses.Draft }],
        });

        var result = await PageController(new FakeAuthorizationService(true)).PublishStatus("g1");

        Assert.Equal("""{"published":true,"hasChanges":true}""", PlatformJson.SerializeBody(result));
    }

    [Fact]
    public async Task GroupedPublishStatus_PageOfAnotherStore_IsForbiddenWithAnEmptyBody()
    {
        _pages.SeedGroup(new GroupedSiteBuilderPage { Id = "g1", StoreId = "s1", Pages = [] });

        var result = await PageController(new FakeAuthorizationService("s2", Permissions.Read)).PublishStatus("g1");

        var forbidden = Assert.IsType<ObjectResult>(result.Result);
        Assert.Equal((StatusCodes.Status403Forbidden, "{}"), (forbidden.StatusCode, PlatformJson.Serialize(forbidden.Value)));
    }

    [Fact]
    public async Task GetFilePageStatusAsync_UserOfAnotherStoreAskingForAnUnknownOne_IsForbiddenBeforeTheRequestIsChecked()
    {
        var request = new SiteBuilderFilePageQueryRequest { StoreId = "unknown", Path = "/README.md" };

        var result = await PublishStatuses(new FakeAuthorizationService("s2", Permissions.Read)).GetFilePageStatusAsync(request, User, Ct);

        Assert.Equal(SiteBuilderOperationStatus.Forbidden, result.Status);
    }

    [Fact]
    public async Task GetFilePageStatusAsync_NoPath_TellsTheFlowOnly()
    {
        var result = await PublishStatuses().GetFilePageStatusAsync(new SiteBuilderFilePageQueryRequest { StoreId = "s1" }, User, Ct);

        Assert.Equal("""{"published":false,"hasChanges":false,"pending":false,"awaitingMerge":false,"flow":"blob","liveBehind":false}""", PlatformJson.Serialize(result.Value));
    }

    [Fact]
    public async Task Search_PagesInAFolder_AnswersEachReadablePageByTypeAndPathWithItsNameAndPermalink()
    {
        _live.Files["pages/s1/landing/about-us.page"] = """{ "settings": { "name": "About us", "permalink": "/about" } }""";
        _live.Files["pages/s1/landing/contacts.page"] = """{ "settings": { "name": "Contacts", "permalink": "/contacts" } }""";
        _live.Files["pages/s1/landing/no-settings.page"] = """{ "content": [] }""";
        _live.Files["pages/s1/landing/broken.page"] = "not json";
        _live.Files["pages/s1/landing/old/post.page"] = """{ "settings": { "name": "Post", "permalink": "/post" } }""";

        var result = await Controller().Search("s1", null, "pages", "landing");

        var content = Assert.IsType<ContentResult>(result.Result);
        Assert.Null(content.ContentType);
        Assert.Equal(
            """{"pages::landing/about-us.page": {"name":"About us","previewUrl":"/about","path":"landing/about-us.page"}, "pages::landing/contacts.page": {"name":"Contacts","previewUrl":"/contacts","path":"landing/contacts.page"}}""",
            content.Content);
    }

    [Fact]
    public async Task Search_Pattern_KeepsTheFilesWhoseNameContainsItLiterally()
    {
        _live.Files["pages/s1/landing/about-us.page"] = """{ "settings": { "name": "About us", "permalink": "/about" } }""";
        _live.Files["pages/s1/landing/a.b.page"] = """{ "settings": { "name": "A.B", "permalink": "/ab" } }""";
        _live.Files["pages/s1/landing/axb.page"] = """{ "settings": { "name": "AxB", "permalink": "/axb" } }""";

        var result = await Controller().Search("s1", null, "pages", "landing", pattern: "a.b");

        Assert.Equal("""{"pages::landing/a.b.page": {"name":"A.B","previewUrl":"/ab","path":"landing/a.b.page"}}""", Assert.IsType<ContentResult>(result.Result).Content);
    }

    [Fact]
    public async Task Search_StoreOnGit_ListsWhatBlobStorageHolds()
    {
        _live.Files["pages/s1/landing/about-us.page"] = """{ "settings": { "name": "About us", "permalink": "/about" } }""";

        var result = await Controller(git: true).Search("s1", null, "pages", "landing");

        Assert.Equal("""{"pages::landing/about-us.page": {"name":"About us","previewUrl":"/about","path":"landing/about-us.page"}}""",
            Assert.IsType<ContentResult>(result.Result).Content);
    }

    [Fact]
    public async Task Search_NothingFound_AnswersAnEmptyObject()
    {
        var result = await Controller().Search("s1", null, "pages", "landing");

        Assert.Equal("{}", Assert.IsType<ContentResult>(result.Result).Content);
    }

    [Fact]
    public async Task SearchFilesAsync_Pages_AnswersTheirKeysNamesAndPermalinks()
    {
        _live.Files["pages/s1/landing/about-us.page"] = """{ "settings": { "name": "About us", "permalink": "/about" } }""";

        var result = await ContentQueries().SearchFilesAsync(new SiteBuilderFileSearchRequest { StoreId = "s1", ContentType = "pages", Folder = "landing" }, User, Ct);

        var item = Assert.Single(result.Value);
        Assert.Equal(("pages::landing/about-us.page", "About us", "/about", "landing/about-us.page"), (item.Key, item.Name, item.PreviewUrl, item.Path));
    }

    [Fact]
    public async Task SearchFilesAsync_UserOfAnotherStoreSendingABadKeyword_IsForbiddenBeforeTheRequestIsChecked()
    {
        var request = new SiteBuilderFileSearchRequest { StoreId = "s1", ContentType = "pages", Keyword = "a/b" };

        var result = await ContentQueries(new FakeAuthorizationService("s2", Permissions.Read)).SearchFilesAsync(request, User, Ct);

        Assert.Equal(SiteBuilderOperationStatus.Forbidden, result.Status);
    }

    [Fact]
    public async Task SearchFilesAsync_ValueThatDidNotBindOrABadKeyword_IsInvalid()
    {
        var unbound = new SiteBuilderFileSearchRequest { StoreId = "s1", ContentType = "pages", BindingErrors = ["The value is not valid."] };
        var badKeyword = new SiteBuilderFileSearchRequest { StoreId = "s1", ContentType = "pages", Keyword = "a/b" };

        Assert.Equal((SiteBuilderOperationStatus.Invalid, "The value is not valid."),
            ((await ContentQueries().SearchFilesAsync(unbound, User, Ct)).Status, (await ContentQueries().SearchFilesAsync(unbound, User, Ct)).Error));
        Assert.Equal(SiteBuilderOperationStatus.Invalid, (await ContentQueries().SearchFilesAsync(badKeyword, User, Ct)).Status);
    }

    [Fact]
    public async Task GitHistory_StoreWithoutGit_IsNotFound()
    {
        var result = await Controller().GitHistory("s1", "about-us.page", "pages");

        Assert.IsType<NotFoundResult>(result);
    }

    [Fact]
    public async Task GitHistory_NoPath_AnswersNoVersions()
    {
        var history = new RecordingGitHistory(new GitPageHistory());

        var result = await Controller(git: true, history: history).GitHistory("s1", null, null);

        Assert.Equal("""{"versions":[],"truncated":false,"endCursor":null,"otherDraftCount":0,"myDraftBranch":null}""", PlatformJson.SerializeBodyWithNulls(result));
        Assert.Null(history.Query);
    }

    [Fact]
    public async Task GitHistory_Page_AnswersItsVersionsTellingWhichAreTheUsersOwn()
    {
        var myBranch = new GitContentOptions().GetPageLocation("o/r", "pages", "about-us.page", "alice").Branch;
        var history = new RecordingGitHistory(new GitPageHistory
        {
            Versions =
            [
                new GitPageVersion { Sha = "aaaaaaaaaa", Message = "mine", AuthorName = "alice", Branches = [myBranch] },
                new GitPageVersion { Sha = "bbbbbbbbbb", Message = "theirs", Branches = ["designer/kate/about-us"] },
                new GitPageVersion { Sha = "cccccccccc", Message = "live", Branches = ["main"], Published = true, ChangedFiles = 1 },
            ],
            Truncated = true,
            EndCursor = "Y3Vyc29y",
        });

        var result = await Controller(git: true, history: history).GitHistory("s1", "about-us.page", null, take: 5, after: "Y3Vyc29y");

        Assert.Equal(
            "{\"versions\":[" +
            $$"""{"sha":"aaaaaaaaaa","shortSha":"aaaaaaa","date":null,"message":"mine","author":{"name":"alice","email":null,"login":null},"vcUser":null,"branches":["{{myBranch}}"],"published":false,"mine":true,"bulk":false,"changedFiles":null},""" +
            """{"sha":"bbbbbbbbbb","shortSha":"bbbbbbb","date":null,"message":"theirs","author":{"name":null,"email":null,"login":null},"vcUser":null,"branches":["designer/kate/about-us"],"published":false,"mine":false,"bulk":false,"changedFiles":null},""" +
            """{"sha":"cccccccccc","shortSha":"ccccccc","date":null,"message":"live","author":{"name":null,"email":null,"login":null},"vcUser":null,"branches":["main"],"published":true,"mine":false,"bulk":false,"changedFiles":1}],""" +
            $$"""
            "truncated":true,"endCursor":"Y3Vyc29y","otherDraftCount":1,"myDraftBranch":"{{myBranch}}"}
            """,
            PlatformJson.SerializeBodyWithNulls(result));
        Assert.Equal(("o/r", "pages/about-us.page", 5, "Y3Vyc29y"), (history.Repository, history.RepoPath, history.Query.PublishedDepth, history.Query.After));
    }

    [Fact]
    public async Task GetFilePageHistoryAsync_UserOfAnotherStorePagingOutOfRange_IsForbiddenBeforeTheRequestIsChecked()
    {
        var request = new SiteBuilderFilePageHistoryRequest { StoreId = "s1", Path = "about-us.page", Take = 0 };

        var result = await ContentQueries(new FakeAuthorizationService("s2", Permissions.Read), git: true).GetFilePageHistoryAsync(request, User, Ct);

        Assert.Equal(SiteBuilderOperationStatus.Forbidden, result.Status);
    }

    [Fact]
    public async Task GetFilePageHistoryAsync_StoreWithoutGitPagingOutOfRange_IsInvalidBeforeTheFlowIsAsked()
    {
        var request = new SiteBuilderFilePageHistoryRequest { StoreId = "s1", Path = "about-us.page", Take = 101 };

        var result = await ContentQueries().GetFilePageHistoryAsync(request, User, Ct);

        Assert.Equal((SiteBuilderOperationStatus.Invalid, "take must be between 1 and 100."), (result.Status, result.Error));
    }

    [Fact]
    public async Task GetFilePageHistoryAsync_StoreWithoutGit_IsNotFound()
    {
        var request = new SiteBuilderFilePageHistoryRequest { StoreId = "s1", Path = "about-us.page" };

        var result = await ContentQueries().GetFilePageHistoryAsync(request, User, Ct);

        Assert.Equal(SiteBuilderOperationStatus.NotFound, result.Status);
    }

    private SiteBuilderContentQueryService ContentQueries(FakeAuthorizationService authorization = null, bool git = false, IGitContentHistory history = null) =>
        new(authorization ?? new FakeAuthorizationService(true), RequestValidators.Content("s1", "s2"), _live, _live, _live, Themes(), new FakeGitContentPolicy(enabled: git),
            null, GitHubConnections.CreateService(new GitContentOptions()), Options.Create(new GitContentOptions()), history);

    private SiteBuilderPreviewQueryService Previews(FakeAuthorizationService authorization = null) =>
        new(authorization ?? new FakeAuthorizationService(true), RequestValidators.Content("s1", "s2"), _stores, new FakeSettingsManager(), _pages,
            ContentQueries(authorization), new FakeGitContentPolicy(enabled: false), null, null, Options.Create(new GitContentOptions()), TestServices.CustomSectionUrlPolicy(),
            TestServices.PreviewAccess(authorization, storeRequestValidator: RequestValidators.Stores("s1", "s2")));

    private SiteBuilderPublishStatusQueryService PublishStatuses(FakeAuthorizationService authorization = null) =>
        new(authorization ?? new FakeAuthorizationService(true), RequestValidators.Content("s1", "s2"), _pages, _live, new FakeGitContentPolicy(enabled: false),
            null, null, null, null, Options.Create(new GitContentOptions()));

    private ThemeStorageFactory Themes() => new(_stores, _live, _live, _live, TestServices.ThemeMigration());

    private SiteBuilderController Controller(bool git = false, IGitContentHistory history = null)
    {
        var authorization = new FakeAuthorizationService(true);
        var controller = TestServices.CreateSiteBuilderController(
            storeService: _stores,
            pathResolver: _live,
            blobContentStorageProviderFactory: _live,
            publishingService: _live,
            eventPublisher: _live,
            gitContentOptions: Options.Create(new GitContentOptions()),
            gitHubConnectionService: GitHubConnections.CreateService(new GitContentOptions()),
            gitContentPolicy: new FakeGitContentPolicy(enabled: git),
            gitContentRepository: null,
            gitContentHistory: history,
            gitContentPublisher: null,
            gitLivePageService: null,
            settingsManager: new FakeSettingsManager(),
            authorizationService: authorization,
            distributedLock: null,
            requestValidator: RequestValidators.Content("s1", "s2"),
            contentHistory: null,
            themeDraftService: null,
            designerOperationService: null,
            contentPermissionService: null,
            filePageDraftService: null,
            themeStorageFactory: Themes(),
            contentGuard: null,
            groupedPageService: _pages);
        controller.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = User } };

        return controller;
    }

    private SiteBuilderPageController PageController(FakeAuthorizationService authorization) =>
        new(_pages, null, authorization, null, null, Microsoft.Extensions.Logging.Abstractions.NullLogger<SiteBuilderPageController>.Instance, null,
            TestServices.PublishStatuses(authorization, _pages))
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = User } },
        };

    private sealed class RecordingGitHistory(GitPageHistory history) : IGitContentHistory
    {
        public string Repository { get; private set; }

        public string RepoPath { get; private set; }

        public GitHistoryQuery Query { get; private set; }

        public Task<GitPageHistory> GetHistoryAsync(string repository, string repoPath, GitHistoryQuery query, CancellationToken cancellationToken = default)
        {
            (Repository, RepoPath, Query) = (repository, repoPath, query);
            return Task.FromResult(history);
        }

        public void Invalidate(string repository, string repoPath)
        {
            // the history is fixed for the test
        }
    }
}
