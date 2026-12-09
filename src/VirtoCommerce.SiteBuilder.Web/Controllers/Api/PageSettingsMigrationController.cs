using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using VirtoCommerce.SiteBuilder.Core;
using VirtoCommerce.SiteBuilder.Core.Models;
using VirtoCommerce.SiteBuilder.Core.Services;
using VirtoCommerce.SiteBuilder.Web.Extensions;

namespace VirtoCommerce.SiteBuilder.Web.Controllers.Api;

[Route("api/site-builder/page-settings-migration")]
[Authorize]
public class PageSettingsMigrationController(IPageSettingsMigrationOperationService migrationService) : Controller
{
    [HttpGet]
    [ProducesResponseType(typeof(PageSettingsMigrationStatus), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<PageSettingsMigrationStatus>> GetStatus([FromQuery] string storeId, CancellationToken cancellationToken = default)
    {
        return (await migrationService.GetStatusAsync(CreateRequest(storeId), User, cancellationToken)).ToActionResult();
    }

    [HttpGet("documents")]
    [ProducesResponseType(typeof(PageSettingsMigrationDocumentSearchResult), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<PageSettingsMigrationDocumentSearchResult>> SearchDocuments([FromQuery] string storeId, [FromQuery] string runId,
        [FromQuery] PageSettingsMigrationOutcome? outcome = null, [FromQuery] int skip = 0,
        [FromQuery] int take = ModuleConstants.PageSettingsMigration.DefaultPageSize, CancellationToken cancellationToken = default)
    {
        var request = new PageSettingsMigrationDocumentSearchOperationRequest
        {
            StoreId = storeId,
            RunId = runId,
            Outcome = outcome,
            Skip = skip,
            Take = take,
            BindingErrors = ModelState.GetBindingErrors(),
        };

        return (await migrationService.SearchDocumentsAsync(request, User, cancellationToken)).ToActionResult();
    }

    [HttpPost]
    [Authorize(ModuleConstants.Security.Permissions.Update)]
    [Authorize(ModuleConstants.Security.Permissions.Publish)]
    [ProducesResponseType(typeof(PageSettingsMigrationRun), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<PageSettingsMigrationRun>> Start([FromQuery] string storeId, [FromQuery] bool dryRun = false,
        CancellationToken cancellationToken = default)
    {
        var request = new PageSettingsMigrationOperationRequest { StoreId = storeId, DryRun = dryRun, BindingErrors = ModelState.GetBindingErrors() };

        return (await migrationService.StartAsync(request, User, cancellationToken)).ToActionResult();
    }

    /// <summary>
    /// With <c>dryRun</c>, starts nothing and answers a <see cref="PageSettingsMigrationRollbackPreview"/>. Swagger lists <see cref="PageSettingsMigrationRun"/>,
    /// whose <c>totals</c> have the same shape: ApiExplorer keeps one type per status code.
    /// </summary>
    [HttpPost("rollback")]
    [Authorize(ModuleConstants.Security.Permissions.Update)]
    [Authorize(ModuleConstants.Security.Permissions.Publish)]
    [ProducesResponseType(typeof(PageSettingsMigrationRun), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult> Rollback([FromQuery] string storeId, [FromQuery] bool dryRun = false, CancellationToken cancellationToken = default)
    {
        return dryRun
            ? (await migrationService.PreviewRollbackAsync(CreateRequest(storeId), User, cancellationToken)).ToActionResult()
            : (await migrationService.RollbackAsync(CreateRequest(storeId), User, cancellationToken)).ToActionResult();
    }

    private SiteBuilderOperationRequest CreateRequest(string storeId) => new() { StoreId = storeId, BindingErrors = ModelState.GetBindingErrors() };
}
