using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Moq;
using VirtoCommerce.ContentModule.Core.Model;
using VirtoCommerce.ContentModule.Core.Services;
using VirtoCommerce.CustomerModule.Core.Model;
using VirtoCommerce.CustomerModule.Core.Services;
using VirtoCommerce.Platform.Core.Security;
using VirtoCommerce.Platform.Core.Settings;
using VirtoCommerce.SiteBuilder.Core.Models;
using VirtoCommerce.SiteBuilder.Core.Services;
using VirtoCommerce.SiteBuilder.Xapi.Queries;
using VirtoCommerce.StoreModule.Core.Model;
using VirtoCommerce.StoreModule.Core.Services;
using VirtoCommerce.XCMS.Core.Models;
using VirtoCommerce.XCMS.Core.Queries;
using Xunit;
using static VirtoCommerce.SiteBuilder.Core.ModuleConstants.PageStatuses;
using Permissions = VirtoCommerce.SiteBuilder.Core.ModuleConstants.Security.Permissions;

namespace VirtoCommerce.SiteBuilder.Tests;

public class GetSiteBuilderPreviewPageQueryHandlerTests
{
    private const string StoreId = "B2B-store";

    private static readonly ClaimsPrincipal Anonymous = new(new ClaimsIdentity());

    private readonly List<SiteBuilderPage> _pages = [];
    private readonly List<GroupedSiteBuilderPage> _groups = [];
    private readonly Mock<IContentService> _content = new(MockBehavior.Strict);
    private readonly Mock<IMemberService> _members = new(MockBehavior.Strict);
    private ClaimsPrincipal _user = Anonymous;
    private IAuthorizationService _authorization = new FakeAuthorizationService(StoreId, Permissions.Read);

    public GetSiteBuilderPreviewPageQueryHandlerTests()
    {
        // the platform sets them at startup; the same as the MCP tests set, which run alongside
        ClaimsPrincipalExtensions.UserIdClaimTypes = ["sub", ClaimTypes.NameIdentifier];
    }

    [Fact]
    public async Task Handle_ForAPublishedPage_ReturnsItAndThePermalinkOfItsGroup()
    {
        AddGroup("group-1", "/spring", Page("page-1", Published));

        var result = await Handle("page-1");

        Assert.Equal("page-1", result.PageId);
        Assert.Equal("/spring", result.Permalink);
        Assert.Null(result.Content);
    }

    [Theory]
    [InlineData(new[] { Published, Draft, Archived }, "Draft")]
    [InlineData(new[] { Archived, Published }, "Published")]
    [InlineData(new[] { Archived, Archived }, "Archived-1")]
    public async Task Handle_ForAGroup_ToAnEditor_PreviewsItsDraft_ElseItsPublished_ElseItsLatestArchivedPage(string[] statuses, string expected)
    {
        AddGroup("group-1", "/spring", PagesOf(statuses));
        _user = Editor();
        var query = new GetBuilderPageQuery { StoreId = StoreId, PageId = "group-1" };

        var result = await CreateHandler(pagesEnabled: true).Handle(query, CancellationToken.None);

        Assert.Equal(expected, result.PageId);
        Assert.Equal(expected, query.PageId);
        Assert.Equal("/spring", result.Permalink);
    }

    [Theory]
    [InlineData(new[] { Published, Draft, Archived }, "Published")]
    [InlineData(new[] { Archived, Published }, "Published")]
    [InlineData(new[] { Draft }, null)]
    [InlineData(new[] { Archived, Archived }, null)]
    public async Task Handle_ForAGroup_ToAnyoneElse_ReturnsOnlyItsPublishedPage(string[] statuses, string expected)
    {
        AddGroup("group-1", "/spring", PagesOf(statuses));

        var result = await Handle("group-1");

        Assert.Equal(expected, result.PageId);
        Assert.Equal(expected == null ? null : "/spring", result.Permalink);
    }

    [Fact]
    public async Task Handle_ForAGroup_ToASignedInUserWhoDoesNotReadTheStoresPages_ReturnsOnlyItsPublishedPage()
    {
        AddGroup("group-1", "/spring", PagesOf([Published, Draft]));
        _user = Editor();
        _authorization = new FakeAuthorizationService("other-store", Permissions.Read);
        _members.Setup(x => x.GetByIdAsync("member-1", null, null)).ReturnsAsync(new Contact { Id = "member-1" });

        Assert.Equal("Published", (await Handle("group-1")).PageId);
    }

    [Theory]
    [InlineData(Draft)]
    [InlineData(Archived)]
    public async Task Handle_ForAnUnpublishedPageById_ToAnAnonymousVisitor_ReturnsAnEmptyItem(string status)
    {
        AddGroup("group-1", "/spring", Page("page-1", status), Page("page-2", Published));

        var result = await Handle("page-1");

        Assert.Null(result.PageId);
        Assert.Null(result.Permalink);
    }

    public static TheoryData<string, Action<GroupedSiteBuilderPage>> HiddenFromAnonymousVisitors => new()
    {
        { "registered users only", x => x.Visibility = false },
        { "user groups", x => x.UserGroups = "VIP" },
        { "an organization", x => x.OrganizationId = "org-1" },
        { "not started", x => x.StartDate = DateTime.UtcNow.AddDays(1) },
        { "over", x => x.EndDate = DateTime.UtcNow.AddDays(-1) },
    };

    [Theory]
    [MemberData(nameof(HiddenFromAnonymousVisitors), DisableDiscoveryEnumeration = true)]
    public async Task Handle_ForAPublishedPageHiddenFromTheVisitor_ReturnsAnEmptyItem_ButShowsItToAnEditor(string reason, Action<GroupedSiteBuilderPage> hide)
    {
        AddGroup("group-1", "/spring", Page("page-1", Published));
        hide(_groups.Single());

        Assert.True((await Handle("group-1")).PageId == null, reason);

        _user = Editor();
        Assert.Equal("page-1", (await Handle("group-1")).PageId);
    }

    [Fact]
    public async Task Handle_ForAPageForUserGroups_ShowsItToASignedInMemberOfOneOfThem()
    {
        AddGroup("group-1", "/spring", Page("page-1", Published));
        _groups.Single().UserGroups = "Wholesale, VIP";
        _user = Editor();
        _authorization = new FakeAuthorizationService(allowed: false);
        _members.Setup(x => x.GetByIdAsync("member-1", null, null)).ReturnsAsync(new Contact { Id = "member-1", Groups = ["vip"] });

        Assert.Equal("page-1", (await Handle("group-1")).PageId);

        _members.Setup(x => x.GetByIdAsync("member-1", null, null)).ReturnsAsync(new Contact { Id = "member-1", Groups = ["Retail"] });
        Assert.Null((await Handle("group-1")).PageId);
    }

    [Fact]
    public async Task Handle_ForAPageForAnOrganization_ShowsItToAMemberOnlyWhileTheyActForIt()
    {
        AddGroup("group-1", "/spring", Page("page-1", Published));
        _groups.Single().OrganizationId = "org-1";
        _authorization = new FakeAuthorizationService(allowed: false);
        _members.Setup(x => x.GetByIdAsync("member-1", null, null)).ReturnsAsync(new Contact { Id = "member-1", Organizations = ["org-1", "org-2"] });

        _user = Editor(currentOrganizationId: "org-1");
        Assert.Equal("page-1", (await Handle("group-1")).PageId);

        _user = Editor(currentOrganizationId: "org-2");
        Assert.Null((await Handle("group-1")).PageId);
    }

    [Fact]
    public async Task Handle_ForAPreviewLink_ShowsTheDraftToAnyone()
    {
        AddGroup("group-1", "/spring", PagesOf([Published, Draft]));
        var link = await TestServices.PageLinkAsync(StoreId, "group-1");
        var query = new GetBuilderPageQuery { StoreId = StoreId, PageId = link };

        var result = await CreateHandler(pagesEnabled: true).Handle(query, CancellationToken.None);

        Assert.Equal("Draft", result.PageId);
        Assert.Equal("/spring", result.Permalink);
    }

    [Fact]
    public async Task Handle_ForAPreviewLinkOfAnotherStoreOrAlteredOne_ReturnsAnEmptyItem()
    {
        AddGroup("group-1", "/spring", PagesOf([Draft]));
        var link = await TestServices.PageLinkAsync("other-store", "group-1");

        Assert.Null((await Handle(link)).PageId);
        Assert.Null((await Handle(await TestServices.PageLinkAsync(StoreId, "group-1") + "x")).PageId);
    }

    [Fact]
    public async Task Handle_ForAnUnknownId_ReturnsAnEmptyItem()
    {
        var result = await Handle("unknown");

        Assert.NotNull(result);
        Assert.Null(result.PageId);
        Assert.Null(result.Permalink);
    }

    [Fact]
    public async Task Handle_WithPagesOff_ReturnsThePublishedContentFile()
    {
        var id = DocumentId(StoreId, "pages", "spring.page");
        _content
            .Setup(x => x.GetFileContentAsync(id))
            .ReturnsAsync(new IndexableContentFile { Permalink = "/spring", Content = "{\"content\":[]}" });

        var result = await CreateHandler(pagesEnabled: false).Handle(new GetBuilderPageQuery { StoreId = StoreId, PageId = id }, CancellationToken.None);

        Assert.Equal(id, result.PageId);
        Assert.Equal("/spring", result.Permalink);
        Assert.Equal("{\"content\":[]}", result.Content);
    }

    [Fact]
    public async Task Handle_WithPagesOff_ShowsTheDraftFileToAnEditorAndForAPreviewLink()
    {
        var id = DocumentId(StoreId, "blogs", "news/spring.md-draft");
        _content.Setup(x => x.GetFileContentAsync(id)).ReturnsAsync(new IndexableContentFile { Content = "draft" });

        Assert.Null((await HandleFile(id)).Content);

        Assert.Equal("draft", (await HandleFile(await TestServices.PageLinkAsync(StoreId, id))).Content);

        _user = Editor();
        Assert.Equal("draft", (await HandleFile(id)).Content);
    }

    public static TheoryData<string> UnreadableFiles => new()
    {
        DocumentId("other-store", "pages", "spring.page"),
        DocumentId(StoreId, "themes", "default/config/settings_data.json"),
        DocumentId(StoreId, "pages", "../../other-store/pages/spring.page"),
        DocumentId(StoreId, "pages", "spring.page::extra"),
        DocumentId(StoreId, "pages", "spring.page%2Ddraft"),
        DocumentId(StoreId, "pages", "spring.page-draf%74"),
        DocumentId(StoreId, "pages", "spring.page%u002Ddraft"),
        DocumentId(StoreId, "pages", "%2e%2e/%2e%2e/other-store/pages/spring.page"),
        DocumentId(StoreId, "pages", "news\\..\\..\\other-store\\pages\\spring.page"),
        DocumentId(StoreId, "pages", "https://blob.example/pages/B2B-store/spring.page-draft?x=1"),
        DocumentId(StoreId, "pages", "spring.page-draft."),
        DocumentId(StoreId, "pages", "spring.page-draft "),
        DocumentId(StoreId, "pages", "spring.page-draft:$DATA"),
        "/spring.page",
        "not base64!",
    };

    [Theory]
    [MemberData(nameof(UnreadableFiles))]
    public async Task Handle_WithPagesOff_ReadsNoFileOutsideTheStoresPagesAndBlogs_EvenForAnEditor(string id)
    {
        _user = Editor();

        // the strict content service mock throws if the file is read
        var result = await HandleFile(id);

        Assert.Null(result.PageId);
        Assert.Null(result.Content);
    }

    private Task<BuilderPageItem> Handle(string id)
    {
        return CreateHandler(pagesEnabled: true).Handle(new GetBuilderPageQuery { StoreId = StoreId, PageId = id }, CancellationToken.None);
    }

    private Task<BuilderPageItem> HandleFile(string id)
    {
        return CreateHandler(pagesEnabled: false).Handle(new GetBuilderPageQuery { StoreId = StoreId, PageId = id }, CancellationToken.None);
    }

    private static string DocumentId(string storeId, string contentType, string relativeUrl) =>
        Convert.ToBase64String(Encoding.ASCII.GetBytes($"{storeId}::{contentType}::{relativeUrl}")).Replace('=', '-');

    private static ClaimsPrincipal Editor(string currentOrganizationId = null)
    {
        var claims = new List<Claim> { new(ClaimTypes.NameIdentifier, "user-1") };
        if (currentOrganizationId != null)
        {
            claims.Add(new Claim(CustomerModule.Core.ModuleConstants.Security.Claims.OrganizationId, currentOrganizationId));
        }

        return new ClaimsPrincipal(new ClaimsIdentity(claims, "test"));
    }

    private static SiteBuilderPage Page(string id, string status, DateTime? modifiedDate = null) =>
        new() { Id = id, StoreId = StoreId, Status = status, ModifiedDate = modifiedDate };

    private static SiteBuilderPage[] PagesOf(string[] statuses) => statuses
        .Select((status, i) => Page(status == Archived ? $"{status}-{i}" : status, status, new DateTime(2026, 1, 1).AddDays(i)))
        .ToArray();

    private void AddGroup(string id, string permalink, params SiteBuilderPage[] pages)
    {
        foreach (var page in pages)
        {
            page.GroupId = id;
        }

        _pages.AddRange(pages);
        _groups.Add(new GroupedSiteBuilderPage { Id = id, StoreId = StoreId, Permalink = permalink, Visibility = true, Pages = pages });
    }

    private GetSiteBuilderPreviewPageQueryHandler CreateHandler(bool pagesEnabled)
    {
        var pageSearch = new Mock<ISiteBuilderPageSearchService>(MockBehavior.Strict);
        pageSearch
            .Setup(x => x.SearchAsync(It.IsAny<SiteBuilderPageSearchCriteria>(), It.IsAny<bool>()))
            .ReturnsAsync((SiteBuilderPageSearchCriteria criteria, bool _) =>
            {
                var results = _pages.Where(x => x.StoreId == criteria.StoreId && criteria.ObjectIds.Contains(x.Id)).ToList();
                return new SiteBuilderPageSearchResult { TotalCount = results.Count, Results = results };
            });

        var groupSearch = new Mock<IGroupedPageSearchService>(MockBehavior.Strict);
        groupSearch
            .Setup(x => x.SearchAsync(It.IsAny<SiteBuilderPageSearchCriteria>(), It.IsAny<bool>()))
            .ReturnsAsync((SiteBuilderPageSearchCriteria criteria, bool _) =>
            {
                var results = _groups.Where(x => x.StoreId == criteria.StoreId && criteria.ObjectIds.Contains(x.Id)).ToList();
                return new GroupedSiteBuilderPageSearchResult { TotalCount = results.Count, Results = results };
            });

        var store = new Store
        {
            Id = StoreId,
            Settings =
            [
                new ObjectSettingEntry(Pages.Core.ModuleConstants.Settings.General.Enable) { Value = pagesEnabled },
            ],
        };
        var stores = new Mock<IStoreService>(MockBehavior.Strict);
        stores
            .Setup(x => x.GetAsync(It.Is<IList<string>>(ids => ids.SequenceEqual(new[] { StoreId })), It.IsAny<string>(), It.IsAny<bool>()))
            .ReturnsAsync([store]);

        var users = new Mock<UserManager<ApplicationUser>>(Mock.Of<IUserStore<ApplicationUser>>(), null, null, null, null, null, null, null, null);
        users.Setup(x => x.FindByIdAsync("user-1")).ReturnsAsync(new ApplicationUser { Id = "user-1", MemberId = "member-1" });

        var access = TestServices.PreviewAccess(_authorization, _members.Object, () => users.Object);
        var httpContext = new HttpContextAccessor { HttpContext = new DefaultHttpContext { User = _user } };

        return new GetSiteBuilderPreviewPageQueryHandler(pageSearch.Object, groupSearch.Object, _content.Object, stores.Object, access, httpContext);
    }
}
