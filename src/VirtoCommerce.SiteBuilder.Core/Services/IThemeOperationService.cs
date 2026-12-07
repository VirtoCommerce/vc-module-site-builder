using System.Security.Claims;
using VirtoCommerce.SiteBuilder.Core.Models;
using VirtoCommerce.SiteBuilder.Core.Theme;

namespace VirtoCommerce.SiteBuilder.Core.Services;

/// <summary>The publication of a store's theme, checking the user and the request itself: store access first, then the request.</summary>
public interface IThemeOperationService
{
    /// <summary>
    /// Publishes the theme with its drafts, or previews the publication on a dry run: every draft it would put live, with its version and who
    /// last changed it. A palette draft that leaves the palette short of the WCAG 2.2 AA contrast is refused, with the failing pairs;
    /// a live palette that fails and is not published again is told in the dry run's warnings.
    /// </summary>
    Task<SiteBuilderOperationResult<ThemePublicationPointer>> PublishAsync(ThemePublishOperationRequest request, ClaimsPrincipal user,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Deletes an alternate template in the theme's draft, with builder:read for the store, builder:update and builder:templates. Refused as
    /// Invalid, with <see cref="ThemeTemplateDeleteResult.References"/> filled in, while a template rule or a page names the template and the
    /// storefront has no such template built in; product, category and page cannot be deleted. VersionRequired without an ETag.
    /// </summary>
    Task<SiteBuilderOperationResult<ThemeTemplateDeleteResult>> DeleteTemplateAsync(ThemeTemplateDeleteRequest request, ClaimsPrincipal user,
        CancellationToken cancellationToken = default);

    /// <summary>The current publication and the files with drafts.</summary>
    Task<SiteBuilderOperationResult<ThemeStatus>> GetStatusAsync(SiteBuilderOperationRequest request, ClaimsPrincipal user,
        CancellationToken cancellationToken = default);
}
