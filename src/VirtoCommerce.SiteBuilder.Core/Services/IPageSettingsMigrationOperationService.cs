using System.Security.Claims;
using VirtoCommerce.SiteBuilder.Core.Models;

namespace VirtoCommerce.SiteBuilder.Core.Services;

/// <summary>The move of a store's page settings to sections, checking the user and the request itself: store access first, then the request.</summary>
public interface IPageSettingsMigrationOperationService
{
    Task<SiteBuilderOperationResult<PageSettingsMigrationStatus>> GetStatusAsync(SiteBuilderOperationRequest request, ClaimsPrincipal user,
        CancellationToken cancellationToken = default);

    /// <summary>The documents of a run, the skipped and the failed ones first.</summary>
    Task<SiteBuilderOperationResult<PageSettingsMigrationDocumentSearchResult>> SearchDocumentsAsync(
        PageSettingsMigrationDocumentSearchOperationRequest request, ClaimsPrincipal user, CancellationToken cancellationToken = default);

    /// <summary>Queues a move, or a check on a dry run. Refused while the storefront lacks the sections, and while another run of the store goes on.</summary>
    Task<SiteBuilderOperationResult<PageSettingsMigrationRun>> StartAsync(PageSettingsMigrationOperationRequest request, ClaimsPrincipal user,
        CancellationToken cancellationToken = default);

    /// <summary>Queues a rollback of every move since the last completed rollback. Refused when there is none, and while another run of the store goes on.</summary>
    Task<SiteBuilderOperationResult<PageSettingsMigrationRun>> RollbackAsync(SiteBuilderOperationRequest request, ClaimsPrincipal user,
        CancellationToken cancellationToken = default);

    /// <summary>What a rollback would do now; nothing is queued or stored.</summary>
    Task<SiteBuilderOperationResult<PageSettingsMigrationRollbackPreview>> PreviewRollbackAsync(SiteBuilderOperationRequest request, ClaimsPrincipal user,
        CancellationToken cancellationToken = default);
}
