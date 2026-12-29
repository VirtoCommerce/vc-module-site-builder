using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Claims;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.Routing;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Options;
using Moq;
using Newtonsoft.Json.Linq;
using VirtoCommerce.Platform.Core.Exceptions;
using VirtoCommerce.SiteBuilder.Core.Models;
using VirtoCommerce.SiteBuilder.Core.Theme;
using VirtoCommerce.SiteBuilder.Data.Services;
using VirtoCommerce.SiteBuilder.Data.Theme;
using VirtoCommerce.SiteBuilder.Web.Controllers.Api;
using VirtoCommerce.StoreModule.Core.Model;
using VirtoCommerce.StoreModule.Core.Services;
using Xunit;
using Permissions = VirtoCommerce.SiteBuilder.Core.ModuleConstants.Security.Permissions;

namespace VirtoCommerce.SiteBuilder.Tests;

/// <summary>The REST answers of a theme's own designs, with their preview and published CSS.</summary>
public sealed class ThemeDesignControllerTests() : ThemeDesignTestBase("design-endpoints")
{
    [Fact]
    public async Task GetPreview_LinkOfTheStore_IsTheDesignsDraftsWithTheThemesOwnColorsAndNotCached()
    {
        await PutLiveDesignAsync();
        var service = CreateService();
        var saved = await service.SaveSourcesAsync(StoreId, SourcesRequest(ThemeDesignFiles.ComputeSourcesHash(Sources), "$gap: 4px;"), Ct);
        const string draftCss = """@layer theme { html[data-design="sb-acme"] { color: blue; } }""";
        await service.SaveCssAsync(StoreId, CssRequest(saved.SourcesHash, css: draftCss), Ct);
        Storage.Files[Theme("config/palette.json")] = """{ "primary": "#111111" }""";
        Storage.Files[Theme("config/palette.json-draft")] = """{ "primary": "#222222" }""";
        Storage.Written.Clear();
        var controller = CreateController(service);

        var preview = await GetPreviewAsync(controller, Name);

        Assert.Equal(Name, preview.Design.Name);
        Assert.Equal(draftCss, preview.Design.Css);
        Assert.Null(preview.Design.CssUrl);
        Assert.Equal("#112233", preview.Design.Preset.Light["primary"]);
        Assert.Equal("#445566", preview.Design.Preset.Dark["primary"]);
        Assert.Equal("#222222", preview.Palette.Light["primary"]);
        Assert.Equal("no-store", controller.Response.Headers.CacheControl.ToString());
        Assert.Empty(Storage.Written);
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

    [Theory]
    [InlineData(TestServices.AssetsUrl)]
    [InlineData(null)]
    public async Task GetPreview_StoreNeverPublished_NamesTheAssetLibrarysAddressOrLeavesItOut(string assetsUrl)
    {
        var controller = CreateController(CreateService(), assetsUrl: assetsUrl);

        var body = JObject.Parse(PlatformJson.SerializeBodyWithNulls(new OkObjectResult(await GetPreviewAsync(controller, null))));

        Assert.Equal(assetsUrl != null, body.ContainsKey("assetsBaseUrl"));
        Assert.Equal(assetsUrl, body.Value<string>("assetsBaseUrl"));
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
        Storage.Files[Theme($"design/published/{hash}.json")] = content;

        Assert.Null(await CreateQueryService().GetPublishedCssAsync(StoreId, hash, Ct));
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

        Assert.Equal(status, Assert.IsType<ObjectResult>(saved.Result).StatusCode);
        Assert.Empty(Storage.Written);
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
        Assert.Empty(Storage.Written);
        Assert.DoesNotContain(Storage.Files.Keys, x => x.Contains("/design/", StringComparison.Ordinal));
    }

    [Fact]
    public async Task SaveSources_WithoutFiles_AnswersBadRequestAndKeepsTheDesign()
    {
        var service = CreateService();
        var sources = await service.SaveSourcesAsync(StoreId, SourcesRequest(), Ct);
        Storage.Written.Clear();

        var result = await CreateController(service).SaveSources(StoreId, new ThemeDesignSourcesSaveRequest { Name = Name, BaseHash = sources.SourcesHash }, cancellationToken: Ct);

        Assert.StartsWith("files: missing", Assert.Single(GetErrors(Assert.IsType<BadRequestObjectResult>(result.Result))));
        Assert.Empty(Storage.Written);
        Assert.Equal(sources.SourcesHash, (await service.GetSourcesAsync(StoreId, null, Ct)).SourcesHash);
    }

    [Fact]
    public async Task SaveSources_StorageRefusesTheFile_AnswersBadRequestAndWritesNothing()
    {
        await OpenThemeAsync();
        Storage.BeforeWrite = path => throw new PlatformException($"File extension {Path.GetExtension(path)} is not allowed. Please contact administrator.");
        var controller = CreateController(CreateService());

        var result = await controller.SaveSources(StoreId, SourcesRequest(), cancellationToken: Ct);

        var error = Assert.Single(GetErrors(Assert.IsType<BadRequestObjectResult>(result.Result)));
        Assert.Equal("design/sb-acme/meta.json-draft: the platform did not store the file: its log says why.", error);
        Assert.Empty(Storage.Written);
        Assert.DoesNotContain(Storage.Files.Keys, x => x.Contains("/design/", StringComparison.Ordinal));
    }

    [Fact]
    public async Task SaveCss_ExtensionTheWhitelistRefuses_AnswersBadRequestAndKeepsTheBuild()
    {
        var service = CreateService();
        var sources = await service.SaveSourcesAsync(StoreId, SourcesRequest(), Ct);
        var build = await service.SaveCssAsync(StoreId, CssRequest(sources.SourcesHash), Ct);
        var before = Storage.Files[Theme("design/sb-acme/build.json-draft")];
        Storage.Written.Clear();
        var controller = CreateController(CreateService(TestServices.FileExtensions(".json")));

        var result = await controller.SaveCss(StoreId, CssRequest(sources.SourcesHash, "2.41.0"), cancellationToken: Ct);

        Assert.Equal([ThemeFileExtensions.GetRefusedError("design/sb-acme/build.json-draft")], GetErrors(Assert.IsType<BadRequestObjectResult>(result.Result)));
        Assert.Empty(Storage.Written);
        Assert.Equal(before, Storage.Files[Theme("design/sb-acme/build.json-draft")]);
        Assert.Equal(build.BuiltWith, (await service.GetSourcesAsync(StoreId, null, Ct)).Build.BuiltWith);
    }

    [Fact]
    public async Task SaveCss_BuiltFromOtherSources_AnswersConflictAndWritesNothing()
    {
        await PutLiveDesignAsync();
        var controller = CreateController(CreateService());

        var result = await controller.SaveCss(StoreId, CssRequest(ThemeDesignFiles.ComputeHash("other sources")), cancellationToken: Ct);

        Assert.Equal(StatusCodes.Status409Conflict, Assert.IsAssignableFrom<ObjectResult>(result.Result).StatusCode);
        Assert.Empty(Storage.Written);
    }

    [Fact]
    public async Task SaveCss_CssThatBreaksARule_AnswersBadRequestWithTheLineAndWritesNothing()
    {
        await PutLiveDesignAsync();
        var controller = CreateController(CreateService());
        var request = CssRequest(ThemeDesignFiles.ComputeSourcesHash(Sources), css: "body { color: red; }");

        var result = await controller.SaveCss(StoreId, request, cancellationToken: Ct);

        Assert.Contains(GetErrors(Assert.IsType<BadRequestObjectResult>(result.Result)), x => x.Contains("line 1: layer: ", StringComparison.Ordinal));
        Assert.Empty(Storage.Written);
    }

    [Fact]
    public async Task SaveSources_QueryNamesAnotherDesignThanTheBody_AnswersBadRequestAndWritesNothing()
    {
        await OpenThemeAsync();
        var controller = CreateController(CreateService());

        var result = await controller.SaveSources(StoreId, SourcesRequest(), "sb-other", Ct);

        Assert.Equal(["name: the query names another design than the body."], GetErrors(Assert.IsType<BadRequestObjectResult>(result.Result)));
        Assert.Empty(Storage.Written);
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
        Storage.Written.Clear();
        var controller = CreateController(service);

        var deleted = await controller.DeleteDesign(StoreId, baseHash, Name, Ct);
        var reset = await controller.ResetDesignLook(StoreId, baseHash, Name, Ct);

        Assert.Equal(status, Assert.IsType<ObjectResult>(deleted.Result).StatusCode);
        Assert.Equal(status, Assert.IsType<ObjectResult>(reset.Result).StatusCode);
        Assert.Empty(Storage.Written);
    }

    [Fact]
    public async Task GetPreview_DesignNamed_LooksAtNoOtherDesignsFolder()
    {
        await PutLiveDesignAsync();
        PutLiveOtherDesign();

        var preview = await GetPreviewAsync(CreateController(CreateService()), Name);

        Assert.Equal(Css, preview.Design.Css);
        Assert.False(IsOtherDesignRead());
    }

    [Fact]
    public async Task GetPublishedCss_PublishedFile_IsCssAnyoneMayKeep()
    {
        var hash = ThemeDesignFiles.ComputeHash(Css);
        Storage.Files[Theme($"design/published/{hash}.json")] = ThemeDesignState.SerializePublishedCss(Css);
        var controller = CreateController(CreateService(), new FakeAuthorizationService(allowed: false));

        var content = Assert.IsType<ContentResult>(await controller.GetPublishedCss(StoreId, hash, Ct));

        Assert.Equal((Css, "text/css; charset=utf-8"), (content.Content, content.ContentType));
        Assert.Equal("public, max-age=31536000, immutable", controller.Response.Headers.CacheControl.ToString());
        Assert.Equal("*", controller.Response.Headers.AccessControlAllowOrigin.ToString());
        Assert.IsType<NotFoundResult>(await controller.GetPublishedCss(StoreId, ThemeDesignFiles.ComputeHash("other"), Ct));
    }

    [Theory]
    [InlineData("no-such-store", true)]
    [InlineData("../design-endpoints", true)]
    [InlineData("design-endpoints/", true)]
    [InlineData("", true)]
    [InlineData(null, true)]
    [InlineData("design-endpoints", false)]
    public async Task GetPublishedCss_MalformedOrUnknownAddress_IsNotFoundAndReadsNoFile(string storeId, bool validHash)
    {
        var hash = ThemeDesignFiles.ComputeHash(Css);
        Storage.Files[Theme($"design/published/{hash}.json")] = ThemeDesignState.SerializePublishedCss(Css);
        var controller = CreateController(CreateService());

        Assert.IsType<NotFoundResult>(await controller.GetPublishedCss(storeId, validHash ? hash : $"../{hash}", Ct));

        Assert.Empty(Storage.LookedUp);
    }

    [Fact]
    public async Task GetPublishedCssAsync_StoreIdInAnotherCase_ReadsTheStoresOwnFolder()
    {
        var hash = ThemeDesignFiles.ComputeHash(Css);
        Storage.Files[Theme($"design/published/{hash}.json")] = ThemeDesignState.SerializePublishedCss(Css);
        // the database finds a store whatever the case of its id
        var stores = new Mock<IStoreService>();
        stores.Setup(x => x.GetAsync(It.IsAny<IList<string>>(), It.IsAny<string>(), It.IsAny<bool>())).ReturnsAsync([new Store { Id = StoreId }]);
        var service = new ThemeDesignQueryService(StorageFactory, stores.Object, Cache, Options.Create(new ThemeSnapshotOptions()), TestServices.CustomSectionUrlPolicy());

        Assert.Equal(Css, await service.GetPublishedCssAsync(StoreId.ToUpperInvariant(), hash, Ct));
    }

    [Fact]
    public async Task DesignActions_RoleOfTheStore_AreAllowed()
    {
        await PutLiveDesignAsync();
        var controller = CreateController(CreateService(), new FakeAuthorizationService(StoreId, Permissions.Read, Permissions.Update, Permissions.Theme));
        var edited = SourcesRequest(ThemeDesignFiles.ComputeSourcesHash(Sources), "$a: 1;");
        var hash = ThemeDesignFiles.ComputeSourcesHash(edited.Files);

        Assert.All(await ReadAllAsync(controller, StoreId), x => Assert.True(x is OkObjectResult or ContentResult));
        Assert.IsType<OkObjectResult>((await controller.SaveSources(StoreId, edited, cancellationToken: Ct)).Result);
        Assert.IsType<OkObjectResult>((await controller.SaveCss(StoreId, CssRequest(hash), cancellationToken: Ct)).Result);
        Assert.IsType<OkObjectResult>((await controller.SaveChoice(StoreId, new ThemeDesignChoiceSaveRequest { Name = Name }, Ct)).Result);
        Assert.IsType<OkObjectResult>((await controller.CreateDesign(StoreId, new ThemeDesignCreateRequest { CopyOf = Name }, Ct)).Result);
        Assert.IsType<OkObjectResult>((await controller.RenameDesign(StoreId, new ThemeDesignRenameRequest { Title = "Acme", BaseHash = hash }, Name, Ct)).Result);
        Assert.IsType<OkObjectResult>((await controller.DeleteDesign(StoreId, hash, Name, Ct)).Result);
        Assert.IsType<OkObjectResult>((await controller.RestoreDesign(StoreId, Name, Ct)).Result);
        Assert.IsType<OkObjectResult>((await controller.ResetDesignLook(StoreId, hash, Name, Ct)).Result);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DesignActions_RoleOfAnotherStore_AreForbiddenAndWriteNothing(bool withBody)
    {
        await PutLiveDesignAsync();
        var controller = CreateController(CreateService(), new FakeAuthorizationService("s2", Permissions.Read, Permissions.Update, Permissions.Theme));

        Assert.All(await ReadAllAsync(controller, StoreId), x => Assert.IsType<ForbidResult>(x));
        Assert.All(await WriteAllAsync(controller, StoreId, withBody), x => Assert.IsType<ForbidResult>(x));
        Assert.Empty(Storage.Written);
    }

    [Theory]
    [InlineData(Permissions.Theme, true)]
    [InlineData(Permissions.Update, false)]
    public async Task DesignActions_RoleWithoutUpdateOrTheme_WriteNothing(string permission, bool reads)
    {
        await PutLiveDesignAsync();
        var controller = CreateController(CreateService(), new FakeAuthorizationService(StoreId, Permissions.Read, permission));

        Assert.All(await ReadAllAsync(controller, StoreId), x => Assert.Equal(reads, x is not ForbidResult));
        Assert.All(await WriteAllAsync(controller, StoreId, withBody: true), x => Assert.IsType<ForbidResult>(x));
        Assert.Empty(Storage.Written);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("gone")]
    public async Task DesignActions_UnknownStore_AnswerBadRequest(string storeId)
    {
        var controller = CreateController(CreateService());

        Assert.All(await ReadAllAsync(controller, storeId), x => Assert.IsType<BadRequestObjectResult>(x));
        Assert.All(await WriteAllAsync(controller, storeId, withBody: true), x => Assert.IsType<BadRequestObjectResult>(x));
    }

    [Fact]
    public async Task DesignActions_NoBody_AnswerBadRequest()
    {
        await PutLiveDesignAsync();
        var controller = CreateController(CreateService());

        foreach (var result in await WriteBodiesAsync(controller, StoreId, withBody: false))
        {
            Assert.Equal("The request has no body.", GetError(Assert.IsType<BadRequestObjectResult>(result)));
        }

        Assert.Empty(Storage.Written);
    }

    [Fact]
    public async Task GetDesignCss_BuiltDesign_IsAStyleSheetAndNotFoundForAnother()
    {
        await PutLiveDesignAsync();
        var controller = CreateController(CreateService());

        var content = Assert.IsType<ContentResult>(await controller.GetDesignCss(StoreId, Name, Ct));
        var missing = await controller.GetDesignCss(StoreId, "sb-none", Ct);

        Assert.Equal(Css, content.Content);
        Assert.StartsWith("text/css", content.ContentType, StringComparison.Ordinal);
        Assert.Equal("nosniff", controller.Response.Headers.XContentTypeOptions);
        Assert.IsType<NotFoundResult>(missing);
    }

    [Theory]
    [InlineData("0123", StatusCodes.Status412PreconditionFailed)]
    [InlineData(null, StatusCodes.Status428PreconditionRequired)]
    public async Task RenameDesign_StaleOrNoBaseHash_IsRefused(string baseHash, int status)
    {
        await PutLiveDesignAsync();
        var controller = CreateController(CreateService());

        var result = await controller.RenameDesign(StoreId, new ThemeDesignRenameRequest { Title = "Acme", BaseHash = baseHash }, Name, Ct);

        Assert.Equal(status, Assert.IsType<ObjectResult>(result.Result).StatusCode);
        Assert.Empty(Storage.Written);
    }

    [Fact]
    public async Task SaveSources_NoFiles_AnswersBadRequestAndDeletesNothing()
    {
        await PutLiveDesignAsync();
        var controller = CreateController(CreateService());
        var request = new ThemeDesignSourcesSaveRequest { Files = new Dictionary<string, string>(), BaseHash = ThemeDesignFiles.ComputeSourcesHash(Sources) };

        var saved = await controller.SaveSources(StoreId, request, Name, Ct);

        Assert.NotEmpty(GetErrors(Assert.IsType<BadRequestObjectResult>(saved.Result)));
        Assert.Empty(Storage.Written);
    }

    [Fact]
    public async Task DeleteDesign_DesignThereIsNot_AnswersBadRequestAndWritesNothing()
    {
        await OpenThemeAsync();

        var deleted = await CreateController(CreateService()).DeleteDesign(StoreId, string.Empty, "sb-none", Ct);

        Assert.NotEmpty(GetErrors(Assert.IsType<BadRequestObjectResult>(deleted.Result)));
        Assert.Empty(Storage.Written);
    }

    [Theory]
    [InlineData(nameof(ThemeDesignController.GetSources), "theme/design/sources")]
    [InlineData(nameof(ThemeDesignController.SaveSources), "theme/design/sources")]
    [InlineData(nameof(ThemeDesignController.SaveCss), "theme/design/css")]
    [InlineData(nameof(ThemeDesignController.GetDesignCss), "theme/design/css")]
    [InlineData(nameof(ThemeDesignController.GetPublishedCss), "theme/css/{storeId}/{hash}.css")]
    public void Route_OfADesignOrItsPublishedCss_IsTheContracts(string action, string template)
    {
        var route = typeof(ThemeDesignController).GetMethod(action)!.GetCustomAttribute<HttpMethodAttribute>();

        Assert.Equal(template, route!.Template);
    }

    [Theory]
    [InlineData(nameof(ThemeDesignController.SaveSources), "The design is larger than 6 MB.")]
    [InlineData(nameof(ThemeDesignController.SaveCss), "The CSS is larger than 3 MB.")]
    public void OversizeBody_OfASave_AnswersBadRequestWithTheLimit(string action, string error)
    {
        var filter = typeof(ThemeDesignController).GetMethod(action)!.GetCustomAttribute<OversizeRequestAttribute>();
        var context = CreateExceptionContext(new BadHttpRequestException("Too large.", StatusCodes.Status413PayloadTooLarge));

        filter!.OnException(context);

        Assert.True(context.ExceptionHandled);
        Assert.Equal(error, GetError(Assert.IsType<BadRequestObjectResult>(context.Result)));
    }

    [Fact]
    public void OversizeBody_OtherBadRequest_IsLeftUnhandled()
    {
        var context = CreateExceptionContext(new BadHttpRequestException("Cut short."));

        new OversizeRequestAttribute("design", 6).OnException(context);

        Assert.False(context.ExceptionHandled);
        Assert.Null(context.Result);
    }

    private static ExceptionContext CreateExceptionContext(Exception exception) =>
        new(new ActionContext(new DefaultHttpContext(), new RouteData(), new ActionDescriptor()), []) { Exception = exception };

    private static async Task<List<ActionResult>> ReadAllAsync(ThemeDesignController controller, string storeId) =>
    [
        (await controller.ListDesigns(storeId, Ct)).Result,
        (await controller.GetSources(storeId, cancellationToken: Ct)).Result,
        await controller.GetDesignCss(storeId, cancellationToken: Ct),
    ];

    private static async Task<List<ActionResult>> WriteAllAsync(ThemeDesignController controller, string storeId, bool withBody)
    {
        var hash = ThemeDesignFiles.ComputeSourcesHash(Sources);
        var results = await WriteBodiesAsync(controller, storeId, withBody);
        results.Add((await controller.DeleteDesign(storeId, hash, Name, Ct)).Result);
        results.Add((await controller.RestoreDesign(storeId, Name, Ct)).Result);
        results.Add((await controller.ResetDesignLook(storeId, hash, Name, Ct)).Result);

        return results;
    }

    private static async Task<List<ActionResult>> WriteBodiesAsync(ThemeDesignController controller, string storeId, bool withBody)
    {
        var hash = ThemeDesignFiles.ComputeSourcesHash(Sources);

        return
        [
            (await controller.SaveSources(storeId, withBody ? SourcesRequest(hash, "$a: 1;") : null, cancellationToken: Ct)).Result,
            (await controller.SaveCss(storeId, withBody ? CssRequest(hash) : null, cancellationToken: Ct)).Result,
            (await controller.SaveChoice(storeId, withBody ? new ThemeDesignChoiceSaveRequest { Name = Name } : null, Ct)).Result,
            (await controller.CreateDesign(storeId, withBody ? new ThemeDesignCreateRequest { CopyOf = Name } : null, Ct)).Result,
            (await controller.RenameDesign(storeId, withBody ? new ThemeDesignRenameRequest { Title = "Acme", BaseHash = hash } : null, Name, Ct)).Result,
        ];
    }

    private ThemeDesignQueryService CreateQueryService(string assetsUrl = TestServices.AssetsUrl) =>
        new(StorageFactory, Stores, Cache, Options.Create(new ThemeSnapshotOptions()), TestServices.CustomSectionUrlPolicy(assetsUrl));

    private ThemeDesignController CreateController(
        ThemeDesignService service, FakeAuthorizationService authorization = null, string assetsUrl = TestServices.AssetsUrl) =>
        new(service, CreateQueryService(assetsUrl), authorization ?? new FakeAuthorizationService(allowed: true), RequestValidators.Stores(StoreId))
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, "john")], "test")) },
            },
        };

    private async Task<ThemePreview> GetPreviewAsync(ThemeDesignController controller, string theme)
    {
        var links = TestServices.PreviewAccess(storeRequestValidator: RequestValidators.Stores(StoreId));
        var response = await controller.GetPreview(StoreId, await CreateThemeLinkAsync(links, theme), links, Ct);

        return Assert.IsType<ThemePreview>(Assert.IsType<OkObjectResult>(response.Result).Value);
    }

    private async Task<string> CreateThemeLinkAsync(SiteBuilderPreviewAccessService links, string theme) =>
        (await links.CreateThemeLinkAsync(new PreviewThemeLinkOperationRequest { StoreId = StoreId, Name = theme }, null, Ct)).Value.Link;

    private static string GetError(BadRequestObjectResult result) => JObject.FromObject(result.Value!).Value<string>("error");

    private static List<string> GetErrors(BadRequestObjectResult result) =>
        JObject.FromObject(result.Value!)["errors"]!.Values<string>().ToList();
}
