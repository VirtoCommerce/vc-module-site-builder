using System;
using System.Linq;
using System.Security.Claims;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using VirtoCommerce.ContentModule.Core.Services;
using VirtoCommerce.Platform.Core.Common;
using VirtoCommerce.Platform.Core.Settings;
using VirtoCommerce.SiteBuilder.Core.Models;
using VirtoCommerce.SiteBuilder.Core.Services;
using VirtoCommerce.StoreModule.Core.Services;
using VirtoCommerce.Xapi.Core.Infrastructure;
using VirtoCommerce.XCMS.Core.Models;
using VirtoCommerce.XCMS.Core.Queries;
using static VirtoCommerce.ContentModule.Core.ContentConstants;
using static VirtoCommerce.SiteBuilder.Core.ModuleConstants.PageStatuses;

namespace VirtoCommerce.SiteBuilder.Xapi.Queries;

/// <summary>
/// Answers the x-cms <c>builderPage</c> query from Site Builder pages: x-cms reads Page Builder services, which are not
/// there when Site Builder is installed instead.
/// The query takes no credentials of its own and anyone may send it, so a draft, an archived page and a page hidden from the
/// caller are shown only to an editor who reads the store's pages, or for a preview link one made
/// (<see cref="ISiteBuilderPreviewAccessService"/>); anyone else gets the published page the storefront would show them, else nothing.
/// </summary>
public class GetSiteBuilderPreviewPageQueryHandler(
    ISiteBuilderPageSearchService pageSearchService,
    IGroupedPageSearchService groupedPageSearchService,
    IContentService contentService,
    IStoreService storeService,
    ISiteBuilderPreviewAccessService previewAccessService,
    IHttpContextAccessor httpContextAccessor
) : IQueryHandler<GetBuilderPageQuery, BuilderPageItem>
{
    private const string DraftSuffix = "-draft";

    public virtual async Task<BuilderPageItem> Handle(GetBuilderPageQuery request, CancellationToken cancellationToken)
    {
        var store = await storeService.GetByIdAsync(request.StoreId);
        if (store == null)
        {
            return AbstractTypeFactory<BuilderPageItem>.TryCreateInstance();
        }

        var user = httpContextAccessor.HttpContext?.User;
        var canPreview = await CanPreviewAsync(request, user);

        return store.Settings.GetValue<bool>(Pages.Core.ModuleConstants.Settings.General.Enable)
            ? await GetBuilderPage(request, canPreview, user)
            : await GetStaticContentPage(request, canPreview);
    }

    /// <summary>
    /// Whether the caller sees drafts and hidden pages: for a preview link, whose page then replaces the link in
    /// <paramref name="request"/>, or for an editor who reads the store's pages.
    /// </summary>
    protected virtual async Task<bool> CanPreviewAsync(GetBuilderPageQuery request, ClaimsPrincipal user)
    {
        var linkedPageId = previewAccessService.ReadPageLink(request.StoreId, request.PageId);
        if (linkedPageId == null)
        {
            return await previewAccessService.CanPreviewAsync(user, request.StoreId);
        }

        request.PageId = linkedPageId;
        return true;
    }

    /// <summary>A Site Builder page; for anyone but <paramref name="canPreview"/>, only one the storefront shows the caller now.</summary>
    protected virtual async Task<BuilderPageItem> GetBuilderPage(GetBuilderPageQuery request, bool canPreview, ClaimsPrincipal user)
    {
        var (page, group) = await GetPage(request, canPreview);

        if (page != null && group == null)
        {
            group = await GetGroupById(request.StoreId, page.GroupId);
        }

        var pageItem = AbstractTypeFactory<BuilderPageItem>.TryCreateInstance();

        if (page == null || (!canPreview && !await IsShownToVisitorAsync(page, group, user)))
        {
            return pageItem;
        }

        pageItem.PageId = page.Id;
        pageItem.Permalink = group?.Permalink;
        return pageItem;
    }

    /// <summary>The published page of the group, shown to the caller now as the storefront would show it.</summary>
    protected virtual Task<bool> IsShownToVisitorAsync(SiteBuilderPage page, GroupedSiteBuilderPage group, ClaimsPrincipal user)
    {
        return page.Status == Published && group != null
            ? previewAccessService.IsShownToVisitorAsync(group, user, DateTime.UtcNow)
            : Task.FromResult(false);
    }

    /// <summary>A page or blog file of the request's store; its draft only for <paramref name="canPreview"/>.</summary>
    protected virtual async Task<BuilderPageItem> GetStaticContentPage(GetBuilderPageQuery request, bool canPreview)
    {
        var result = AbstractTypeFactory<BuilderPageItem>.TryCreateInstance();

        if (!IsReadableFile(request.StoreId, request.PageId, canPreview))
        {
            return result;
        }

        var file = await contentService.GetFileContentAsync(request.PageId);

        result.PageId = request.PageId;
        result.Permalink = file?.Permalink;
        result.Content = file?.Content;

        return result;
    }

    /// <summary>
    /// The content module reads any file of any store by its document id, base64("storeId::contentType::relativeUrl"), so the id is
    /// checked first: the request's store, a page or a blog, no step out of the folder, and a draft only for <paramref name="canPreview"/>.
    /// </summary>
    protected virtual bool IsReadableFile(string storeId, string documentId, bool canPreview)
    {
        var (fileStoreId, contentType, relativeUrl) = ParseDocumentId(documentId);

        return fileStoreId != null &&
            fileStoreId.EqualsIgnoreCase(storeId) &&
            IsPageOrBlog(contentType) &&
            IsReadablePath(relativeUrl, canPreview);
    }

    protected static bool IsPageOrBlog(string contentType)
    {
        return contentType == ContentTypes.Pages || contentType == ContentTypes.Blogs;
    }

    /// <summary>No step out of the folder, and a draft only for <paramref name="canPreview"/>.</summary>
    protected static bool IsReadablePath(string relativeUrl, bool canPreview)
    {
        return !relativeUrl.Replace('\\', '/').Split('/').Contains("..") &&
            (canPreview || !relativeUrl.EndsWith(DraftSuffix, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>As the content module parses its document id; all <c>null</c> for an id it would not read.</summary>
    protected static (string StoreId, string ContentType, string RelativeUrl) ParseDocumentId(string documentId)
    {
        if (string.IsNullOrEmpty(documentId))
        {
            return (null, null, null);
        }

        string decoded;
        try
        {
            decoded = Encoding.ASCII.GetString(Convert.FromBase64String(documentId.Replace('-', '=')));
        }
        catch (FormatException)
        {
            return (null, null, null);
        }

        var parts = decoded.Split(["::"], StringSplitOptions.RemoveEmptyEntries);

        return parts is [var fileStoreId, var contentType, var relativeUrl] ? (fileStoreId, contentType, relativeUrl) : (null, null, null);
    }

    /// <summary>
    /// By page id, that page; by group id, for <paramref name="canPreview"/> its draft, else its published, else its latest archived page,
    /// and for anyone else its published page only.
    /// </summary>
    protected virtual async Task<(SiteBuilderPage, GroupedSiteBuilderPage)> GetPage(GetBuilderPageQuery request, bool canPreview)
    {
        var page = await GetPageById(request.StoreId, request.PageId);
        GroupedSiteBuilderPage group = null;
        if (page == null)
        {
            group = await GetGroupById(request.StoreId, request.PageId);
            if (group != null)
            {
                var pageModel = canPreview
                    ? group.Pages.FirstOrDefault(x => x.Status == Draft)
                        ?? group.Pages.FirstOrDefault(x => x.Status == Published)
                        ?? group.Pages.OrderByDescending(x => x.ModifiedDate).FirstOrDefault(x => x.Status == Archived)
                    : group.Pages.FirstOrDefault(x => x.Status == Published);
                if (pageModel != null)
                {
                    request.PageId = pageModel.Id;
                    page = await GetPageById(request.StoreId, pageModel.Id);
                }
            }
        }

        return (page, group);
    }

    protected virtual async Task<SiteBuilderPage> GetPageById(string storeId, string pageId)
    {
        var criteria = AbstractTypeFactory<SiteBuilderPageSearchCriteria>.TryCreateInstance();
        criteria.StoreId = storeId;
        criteria.ObjectIds = [pageId];

        var searchResult = await pageSearchService.SearchAsync(criteria);

        return searchResult.Results.FirstOrDefault();
    }

    protected virtual async Task<GroupedSiteBuilderPage> GetGroupById(string storeId, string groupId)
    {
        var criteria = AbstractTypeFactory<SiteBuilderPageSearchCriteria>.TryCreateInstance();
        criteria.StoreId = storeId;
        criteria.ObjectIds = [groupId];

        var searchResult = await groupedPageSearchService.SearchAsync(criteria);

        return searchResult.Results.FirstOrDefault();
    }
}
