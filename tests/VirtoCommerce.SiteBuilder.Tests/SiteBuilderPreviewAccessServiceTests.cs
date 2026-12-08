using System;
using System.Security.Claims;
using System.Text;
using System.Threading.Tasks;
using VirtoCommerce.SiteBuilder.Core;
using VirtoCommerce.SiteBuilder.Core.Models;
using VirtoCommerce.SiteBuilder.Data.Services;
using Xunit;
using Permissions = VirtoCommerce.SiteBuilder.Core.ModuleConstants.Security.Permissions;

namespace VirtoCommerce.SiteBuilder.Tests;

public class SiteBuilderPreviewAccessServiceTests
{
    private const string StoreId = "B2B-store";
    private const string OtherStoreId = "Electronics";

    private static readonly ClaimsPrincipal Editor = new(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, "editor")], "test"));

    [Fact]
    public async Task CreatePageLinkAsync_EditorWhoReadsTheStoresPages_GetsALinkToThePageThatExpires()
    {
        var result = await Service(StoreId).CreatePageLinkAsync(Request("group-1"), Editor, TestContext.Current.CancellationToken);

        Assert.Equal(SiteBuilderOperationStatus.Succeeded, result.Status);
        Assert.StartsWith(ModuleConstants.Security.PreviewAuth.PageLinkPrefix, result.Value.PageId);
        Assert.Equal(3600, result.Value.ExpiresInSeconds);
        Assert.Equal("group-1", Service(StoreId).ReadPageLink(StoreId, result.Value.PageId));
    }

    [Fact]
    public async Task CreatePageLinkAsync_UserWhoDoesNotReadTheStoresPages_IsForbidden()
    {
        var result = await Service("other-store").CreatePageLinkAsync(Request("group-1"), Editor, TestContext.Current.CancellationToken);

        Assert.Equal(SiteBuilderOperationStatus.Forbidden, result.Status);
        Assert.Null(result.Value);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(" ")]
    public async Task CreatePageLinkAsync_NoPage_IsInvalid(string pageId)
    {
        var result = await Service(StoreId).CreatePageLinkAsync(Request(pageId), Editor, TestContext.Current.CancellationToken);

        Assert.Equal(SiteBuilderOperationStatus.Invalid, result.Status);
    }

    [Theory]
    [InlineData("page-1")]
    [InlineData("group-1")]
    public async Task CreatePageLinkAsync_PageOrGroupOfTheStore_GetsALink(string pageId)
    {
        var result = await Service(StoreId).CreatePageLinkAsync(Request(pageId), Editor, TestContext.Current.CancellationToken);

        Assert.Equal(SiteBuilderOperationStatus.Succeeded, result.Status);
        Assert.Equal(pageId, Service(StoreId).ReadPageLink(StoreId, result.Value.PageId));
    }

    [Theory]
    [InlineData("other-page")]
    [InlineData("other-group")]
    [InlineData("no-such-page")]
    public async Task CreatePageLinkAsync_PageOfAnotherStoreOrNone_IsNotFoundAndSignsNothing(string pageId)
    {
        var result = await Service(StoreId).CreatePageLinkAsync(Request(pageId), Editor, TestContext.Current.CancellationToken);

        Assert.Equal(SiteBuilderOperationStatus.NotFound, result.Status);
        Assert.Null(result.Value);
    }

    [Fact]
    public async Task CreatePageLinkAsync_ContentFileOfTheStore_GetsALink()
    {
        var documentId = DocumentId(StoreId, "pages/about.page-draft");

        var result = await Service(StoreId).CreatePageLinkAsync(Request(documentId), Editor, TestContext.Current.CancellationToken);

        Assert.Equal(SiteBuilderOperationStatus.Succeeded, result.Status);
        Assert.Equal(documentId, Service(StoreId).ReadPageLink(StoreId, result.Value.PageId));
    }

    [Fact]
    public async Task CreatePageLinkAsync_ContentFileOfAnotherStore_IsNotFound()
    {
        var result = await Service(StoreId).CreatePageLinkAsync(Request(DocumentId(OtherStoreId, "pages/about.page-draft")), Editor,
            TestContext.Current.CancellationToken);

        Assert.Equal(SiteBuilderOperationStatus.NotFound, result.Status);
        Assert.Null(result.Value);
    }

    [Theory]
    [InlineData("group-1")]
    [InlineData("preview.")]
    [InlineData("preview.not-a-protected-payload")]
    [InlineData(null)]
    public void ReadPageLink_AnyIdButALinksOwn_IsNull(string pageId)
    {
        Assert.Null(Service(StoreId).ReadPageLink(StoreId, pageId));
    }

    [Fact]
    public async Task CanPreviewAsync_AnonymousVisitor_NeverCan()
    {
        Assert.False(await Service(StoreId).CanPreviewAsync(new ClaimsPrincipal(new ClaimsIdentity()), StoreId));
        Assert.False(await Service(StoreId).CanPreviewAsync(null, StoreId));
    }

    private static readonly SiteBuilderPage[] Pages =
    [
        new() { Id = "page-1", GroupId = "group-1", StoreId = StoreId },
        new() { Id = "other-page", GroupId = "other-group", StoreId = OtherStoreId },
    ];

    private static PreviewPageLinkOperationRequest Request(string pageId) => new() { StoreId = StoreId, PageId = pageId };

    private static string DocumentId(string storeId, string relativeUrl) =>
        Convert.ToBase64String(Encoding.ASCII.GetBytes($"{storeId}::pages::{relativeUrl}")).Replace('=', '-');

    private static SiteBuilderPreviewAccessService Service(string readerStoreId) =>
        TestServices.PreviewAccess(new FakeAuthorizationService(readerStoreId, Permissions.Read), storeRequestValidator: RequestValidators.Stores(StoreId),
            pages: Pages);
}
