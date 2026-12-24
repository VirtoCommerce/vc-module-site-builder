using System.Security.Claims;
using VirtoCommerce.SiteBuilder.Core.Models;

namespace VirtoCommerce.SiteBuilder.Core.Services;

/// <summary>
/// Who may see a page through the storefront's preview page (the x-cms <c>builderPage</c> query): a draft, an archived page and a page
/// hidden from the visitor only an editor who reads the store's pages, or the holder of a preview link one made; anyone else only
/// what the storefront would show them anyway.
/// </summary>
public interface ISiteBuilderPreviewAccessService
{
    /// <summary>
    /// A preview link to the page of the store, for an editor who reads the store's pages: the page id it carries in place of the page's own,
    /// which lets the storefront's preview page show a draft for <see cref="ModuleConstants.Security.PreviewAuth.PageLinkLifetime"/>.
    /// </summary>
    Task<SiteBuilderOperationResult<PreviewPageLink>> CreatePageLinkAsync(PreviewPageLinkOperationRequest request, ClaimsPrincipal user,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// The page id the preview link <paramref name="linkPageId"/> was made for, when it was made for <paramref name="storeId"/> and has not
    /// expired; <c>null</c> for any other id, a page's own id too.
    /// </summary>
    string ReadPageLink(string storeId, string linkPageId);

    /// <summary>
    /// A preview link to the look of the store's theme by its drafts, for an editor who reads the store's theme: it lives as long as a page's.
    /// </summary>
    Task<SiteBuilderOperationResult<PreviewThemeLink>> CreateThemeLinkAsync(PreviewThemeLinkOperationRequest request, ClaimsPrincipal user,
        CancellationToken cancellationToken = default);

    /// <summary>False for a link that was not made for <paramref name="storeId"/> or has expired.</summary>
    /// <param name="theme">The design the link was made for; null for the one chosen in the store's draft.</param>
    bool TryReadThemeLink(string storeId, string link, out string theme);

    /// <summary>The user reads the store's pages (<see cref="ModuleConstants.Security.Permissions.Read"/>): an anonymous visitor never does.</summary>
    Task<bool> CanPreviewAsync(ClaimsPrincipal user, string storeId);

    /// <summary>
    /// The storefront shows the page to the visitor at <paramref name="now"/>: it is published, within its dates, and for the visitor's
    /// audience (visibility, user groups, organization), as the storefront picks a page for a permalink.
    /// </summary>
    Task<bool> IsShownToVisitorAsync(GroupedSiteBuilderPage group, ClaimsPrincipal user, DateTime now);

    /// <summary>
    /// The content file the document id names may be read for the store: a page or a blog of the store inside its folder, and a draft only
    /// for <paramref name="canPreview"/>.
    /// </summary>
    bool IsReadableFile(string storeId, string documentId, bool canPreview);
}
