using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Web;
using FluentValidation;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Newtonsoft.Json;
using VirtoCommerce.CustomerModule.Core.Extensions;
using VirtoCommerce.CustomerModule.Core.Model;
using VirtoCommerce.CustomerModule.Core.Services;
using VirtoCommerce.Platform.Core.Common;
using VirtoCommerce.Platform.Core.Security;
using VirtoCommerce.SiteBuilder.Core.Models;
using VirtoCommerce.SiteBuilder.Core.Services;
using VirtoCommerce.SiteBuilder.Data.Extensions;
using VirtoCommerce.SiteBuilder.Data.Theme;
using VirtoCommerce.SiteBuilder.Data.Validation;
using static VirtoCommerce.SiteBuilder.Core.ModuleConstants.PageStatuses;
using static VirtoCommerce.SiteBuilder.Core.ModuleConstants.Security;

namespace VirtoCommerce.SiteBuilder.Data.Services;

public class SiteBuilderPreviewAccessService(
    IAuthorizationService authorizationService,
    IValidator<SiteBuilderStoreRequest> storeRequestValidator,
    IDataProtectionProvider dataProtectionProvider,
    Func<UserManager<ApplicationUser>> userManagerFactory,
    IMemberService memberService,
    ISiteBuilderPageSearchService pageSearchService,
    IGroupedPageSearchService groupedPageSearchService) : ISiteBuilderPreviewAccessService
{
    public virtual Task<SiteBuilderOperationResult<PreviewPageLink>> CreatePageLinkAsync(PreviewPageLinkOperationRequest request, ClaimsPrincipal user,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        return CreatePageLinkInternalAsync(request, user, cancellationToken);
    }

    private async Task<SiteBuilderOperationResult<PreviewPageLink>> CreatePageLinkInternalAsync(PreviewPageLinkOperationRequest request, ClaimsPrincipal user,
        CancellationToken cancellationToken)
    {
        var storeRequest = new SiteBuilderStoreRequest { StoreId = request.StoreId };
        if ((await authorizationService.CheckStoreOperationAsync(user, storeRequest)
             ?? await storeRequestValidator.CheckOperationRequestAsync(storeRequest, request.BindingErrors, cancellationToken)) is { } refused)
        {
            return refused.As<PreviewPageLink>();
        }

        if (string.IsNullOrWhiteSpace(request.PageId))
        {
            return SiteBuilderOperationResult.Invalid("The request names no page to preview.").As<PreviewPageLink>();
        }

        var pageId = request.PageId.Trim();
        if (!await IsPageOfStoreAsync(request.StoreId, pageId))
        {
            return SiteBuilderOperationResult.NotFound().As<PreviewPageLink>();
        }

        return SiteBuilderOperationResult.Success(CreatePageLink(request.StoreId, pageId));
    }

    /// <summary>
    /// Whether <paramref name="pageId"/> names a content file, a page or a page group of the store, as the <c>builderPage</c> query looks it up.
    /// </summary>
    protected virtual async Task<bool> IsPageOfStoreAsync(string storeId, string pageId)
    {
        if (IsReadableFile(storeId, pageId, canPreview: true))
        {
            return true;
        }

        var criteria = AbstractTypeFactory<SiteBuilderPageSearchCriteria>.TryCreateInstance();
        criteria.StoreId = storeId;
        criteria.ObjectIds = [pageId];

        return (await pageSearchService.SearchAsync(criteria)).Results.Count > 0
            || (await groupedPageSearchService.SearchAsync(criteria)).Results.Count > 0;
    }

    protected virtual PreviewPageLink CreatePageLink(string storeId, string pageId)
    {
        ArgumentException.ThrowIfNullOrEmpty(storeId);
        ArgumentException.ThrowIfNullOrEmpty(pageId);

        var ticket = new PageLinkTicket { StoreId = storeId, PageId = pageId };

        var link = AbstractTypeFactory<PreviewPageLink>.TryCreateInstance();
        link.PageId = PreviewAuth.PageLinkPrefix + Protect(PreviewAuth.PageLinkPurpose, ticket);
        link.ExpiresInSeconds = (int)PreviewAuth.PageLinkLifetime.TotalSeconds;

        return link;
    }

    public virtual string ReadPageLink(string storeId, string linkPageId)
    {
        if (string.IsNullOrEmpty(storeId) || linkPageId?.StartsWith(PreviewAuth.PageLinkPrefix, StringComparison.Ordinal) != true)
        {
            return null;
        }

        var ticket = Unprotect<PageLinkTicket>(PreviewAuth.PageLinkPurpose, linkPageId[PreviewAuth.PageLinkPrefix.Length..]);

        // a link made for one store does not open another store's pages
        return ticket != null && storeId.EqualsIgnoreCase(ticket.StoreId) ? ticket.PageId.EmptyToNull() : null;
    }

    public virtual Task<SiteBuilderOperationResult<PreviewThemeLink>> CreateThemeLinkAsync(PreviewThemeLinkOperationRequest request, ClaimsPrincipal user,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        return CreateThemeLinkInternalAsync(request, user, cancellationToken);
    }

    private async Task<SiteBuilderOperationResult<PreviewThemeLink>> CreateThemeLinkInternalAsync(PreviewThemeLinkOperationRequest request, ClaimsPrincipal user,
        CancellationToken cancellationToken)
    {
        var storeRequest = new SiteBuilderStoreRequest { StoreId = request.StoreId };
        if ((await authorizationService.CheckStoreOperationAsync(user, storeRequest)
             ?? await authorizationService.CheckStoreOperationAsync(user, storeRequest, Permissions.Theme)
             ?? await storeRequestValidator.CheckOperationRequestAsync(storeRequest, request.BindingErrors, cancellationToken)) is { } refused)
        {
            return refused.As<PreviewThemeLink>();
        }

        if (request.Theme != null && !ThemeDesignFiles.IsName(request.Theme) && !ThemeDesignFiles.IsBuiltInName(request.Theme))
        {
            return SiteBuilderOperationResult.Invalid("theme: not the name of a design.").As<PreviewThemeLink>();
        }

        var link = AbstractTypeFactory<PreviewThemeLink>.TryCreateInstance();
        link.Link = Protect(PreviewAuth.ThemeLinkPurpose, new ThemeLinkTicket { StoreId = request.StoreId, Theme = request.Theme });
        link.ExpiresInSeconds = (int)PreviewAuth.PageLinkLifetime.TotalSeconds;

        return SiteBuilderOperationResult.Success(link);
    }

    public virtual bool TryReadThemeLink(string storeId, string link, out string theme)
    {
        var ticket = string.IsNullOrEmpty(storeId) || string.IsNullOrEmpty(link) ? null : Unprotect<ThemeLinkTicket>(PreviewAuth.ThemeLinkPurpose, link);
        var isOfStore = ticket != null && storeId.EqualsIgnoreCase(ticket.StoreId);
        theme = isOfStore ? ticket.Theme : null;

        return isOfStore;
    }

    private string Protect(string purpose, object ticket) =>
        GetProtector(purpose).Protect(JsonConvert.SerializeObject(ticket), PreviewAuth.PageLinkLifetime);

    /// <returns><c>null</c> for a text that was not protected for <paramref name="purpose"/>, or has expired.</returns>
    private T Unprotect<T>(string purpose, string text)
        where T : class
    {
        try
        {
            return JsonConvert.DeserializeObject<T>(GetProtector(purpose).Unprotect(text, out _));
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException or JsonException)
        {
            return null;
        }
    }

    private ITimeLimitedDataProtector GetProtector(string purpose) => dataProtectionProvider.CreateProtector(purpose).ToTimeLimitedDataProtector();

    public virtual async Task<bool> CanPreviewAsync(ClaimsPrincipal user, string storeId)
    {
        if (user?.Identity?.IsAuthenticated != true || string.IsNullOrEmpty(user.GetUserId()) || string.IsNullOrEmpty(storeId))
        {
            return false;
        }

        return await authorizationService.CheckStoreOperationAsync(user, new SiteBuilderStoreRequest { StoreId = storeId }) == null;
    }

    public virtual async Task<bool> IsShownToVisitorAsync(GroupedSiteBuilderPage group, ClaimsPrincipal user, DateTime now)
    {
        if (!IsPublishedAt(group, now))
        {
            return false;
        }

        var userGroups = GetUserGroups(group);
        if (IsForEveryone(group, userGroups))
        {
            return true;
        }

        var member = await GetMemberAsync(user);

        return member != null && IsInUserGroups(member, userGroups) && IsInCurrentOrganization(user, group.OrganizationId);
    }

    protected static bool IsPublishedAt(GroupedSiteBuilderPage group, DateTime now)
    {
        return group?.Pages?.Any(x => x.Status == Published) == true && !(group.StartDate > now) && !(group.EndDate < now);
    }

    protected static string[] GetUserGroups(GroupedSiteBuilderPage group)
    {
        return (group.UserGroups ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }

    protected static bool IsForEveryone(GroupedSiteBuilderPage group, string[] userGroups)
    {
        return group.Visibility && userGroups.Length == 0 && string.IsNullOrEmpty(group.OrganizationId);
    }

    protected static bool IsInUserGroups(Member member, string[] userGroups)
    {
        return userGroups.Length == 0 || userGroups.Any(x => member.Groups?.Contains(x, StringComparer.OrdinalIgnoreCase) == true);
    }

    // An organization's page goes only to a visitor acting for it now, as Pages filters by the current organization, not to every
    // organization of the contact.
    protected static bool IsInCurrentOrganization(ClaimsPrincipal user, string organizationId)
    {
        return string.IsNullOrEmpty(organizationId) || organizationId.EqualsIgnoreCase(user.GetCurrentOrganizationId());
    }

    public virtual bool IsReadableFile(string storeId, string documentId, bool canPreview)
    {
        var (fileStoreId, contentType, relativeUrl) = ParseDocumentId(documentId);

        return fileStoreId != null &&
            fileStoreId.EqualsIgnoreCase(storeId) &&
            SiteBuilderContentPaths.IsPageContentType(contentType) &&
            IsReadablePath(relativeUrl, canPreview);
    }

    /// <summary>
    /// The content module and its storage decode the path before they read it, so a path decoding changes is refused: the path checked is the
    /// path read.
    /// </summary>
    protected static bool IsReadablePath(string relativeUrl, bool canPreview)
    {
        return HttpUtility.UrlDecode(relativeUrl) == relativeUrl &&
            SiteBuilderContentPaths.IsRelativePath(relativeUrl) &&
            (canPreview || !SiteBuilderContentPaths.IsLegacyDraft(relativeUrl));
    }

    /// <summary>As the content module parses its document id, base64("storeId::contentType::relativeUrl"); all <c>null</c> for an id it would not read.</summary>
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

    protected virtual async Task<Member> GetMemberAsync(ClaimsPrincipal user)
    {
        var userId = user?.Identity?.IsAuthenticated == true ? user.GetUserId() : null;
        if (string.IsNullOrEmpty(userId))
        {
            return null;
        }

        using var userManager = userManagerFactory();
        var applicationUser = await userManager.FindByIdAsync(userId);

        return string.IsNullOrEmpty(applicationUser?.MemberId) ? null : await memberService.GetByIdAsync(applicationUser.MemberId);
    }

    private sealed class PageLinkTicket
    {
        public string StoreId { get; set; }

        public string PageId { get; set; }
    }

    private sealed class ThemeLinkTicket
    {
        public string StoreId { get; set; }

        public string Theme { get; set; }
    }
}
