using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using VirtoCommerce.SiteBuilder.Core.Models;
using VirtoCommerce.SiteBuilder.Data.Services;
using VirtoCommerce.SiteBuilder.Web.Controllers.Api;
using Xunit;
using Permissions = VirtoCommerce.SiteBuilder.Core.ModuleConstants.Security.Permissions;

namespace VirtoCommerce.SiteBuilder.Tests;

public class PreviewAuthControllerTests
{
    private const string StoreId = "s1";

    [Fact]
    public async Task CreateThemeLink_EditorOfTheTheme_IsALinkToTheDesignNamed()
    {
        var links = Links(new FakeAuthorizationService(StoreId, Permissions.Read, Permissions.Theme));

        var link = Assert.IsType<PreviewThemeLink>(Assert.IsType<OkObjectResult>(await CreateThemeLinkAsync(links, StoreId, "sb-acme")).Value);

        Assert.True(links.TryReadThemeLink(StoreId, link.Link, out var theme));
        Assert.Equal("sb-acme", theme);
    }

    [Theory]
    [InlineData(StoreId, Permissions.Read)]
    [InlineData("s2", Permissions.Read, Permissions.Theme)]
    public async Task CreateThemeLink_RoleWithoutTheThemeOrOfAnotherStore_IsForbidden(string storeId, params string[] permissions)
    {
        var links = Links(new FakeAuthorizationService(storeId, permissions));

        Assert.IsType<ForbidResult>(await CreateThemeLinkAsync(links, StoreId, "sb-acme"));
    }

    [Theory]
    [InlineData("gone", "sb-acme")]
    [InlineData(StoreId, "../soft")]
    public async Task CreateThemeLink_UnknownStoreOrDesignsName_IsBadRequest(string storeId, string theme)
    {
        Assert.IsType<BadRequestObjectResult>(await CreateThemeLinkAsync(Links(new FakeAuthorizationService(true)), storeId, theme));
    }

    [Fact]
    public async Task CreateThemeLink_NoBody_IsBadRequest()
    {
        var response = await Controller(Links(new FakeAuthorizationService(true))).CreateThemeLink(null, TestContext.Current.CancellationToken);

        Assert.IsType<BadRequestObjectResult>(response.Result);
    }

    private static async Task<ActionResult> CreateThemeLinkAsync(SiteBuilderPreviewAccessService links, string storeId, string theme) =>
        (await Controller(links).CreateThemeLink(new PreviewThemeLinkRequest { StoreId = storeId, Theme = theme }, TestContext.Current.CancellationToken)).Result;

    // a link needs no code, so there is no service of the codes
    private static PreviewAuthController Controller(SiteBuilderPreviewAccessService links) =>
        new(previewAuthCodeService: null, links) { ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() } };

    private static SiteBuilderPreviewAccessService Links(FakeAuthorizationService authorization) =>
        TestServices.PreviewAccess(authorization, storeRequestValidator: RequestValidators.Stores(StoreId));
}
