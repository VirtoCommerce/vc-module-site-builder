using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using VirtoCommerce.SiteBuilder.Core.Models;
using VirtoCommerce.SiteBuilder.Core.Services;
using VirtoCommerce.SiteBuilder.Web.Extensions;

namespace VirtoCommerce.SiteBuilder.Web.Controllers.Api;

[Route("api/site-builder/preview-auth")]
[Authorize]
public class PreviewAuthController(IPreviewAuthCodeService previewAuthCodeService, ISiteBuilderPreviewAccessService previewAccessService) : Controller
{
    /// <summary>A one-time code the designer's preview exchanges at the storefront's own token endpoint, to render as one of the store's preview users.</summary>
    [HttpPost("code")]
    [ProducesResponseType(typeof(PreviewAuthCode), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<PreviewAuthCode>> CreateCode([FromBody] PreviewAuthCodeRequest request, CancellationToken cancellationToken = default)
    {
        if (request == null)
        {
            return BadRequest(new { error = "The request has no body." });
        }

        var operationRequest = new PreviewAuthCodeOperationRequest
        {
            StoreId = request.StoreId,
            UserId = request.UserId,
            BindingErrors = ModelState.GetBindingErrors(),
        };

        return (await previewAuthCodeService.CreateCodeAsync(operationRequest, User, cancellationToken)).ToActionResult();
    }

    /// <summary>
    /// The page id of a preview link: the storefront's preview page (<c>/designer-preview?pageId=…</c>) shows the page's draft for it until
    /// it expires, while the page's own id shows only what the storefront shows the visitor. For an editor who reads the store's pages.
    /// </summary>
    [HttpPost("page-link")]
    [ProducesResponseType(typeof(PreviewPageLink), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<PreviewPageLink>> CreatePageLink([FromBody] PreviewPageLinkRequest request, CancellationToken cancellationToken = default)
    {
        if (request == null)
        {
            return BadRequest(new { error = "The request has no body." });
        }

        var operationRequest = new PreviewPageLinkOperationRequest
        {
            StoreId = request.StoreId,
            PageId = request.PageId,
            BindingErrors = ModelState.GetBindingErrors(),
        };

        return (await previewAccessService.CreatePageLinkAsync(operationRequest, User, cancellationToken)).ToActionResult();
    }

    /// <summary>
    /// What the storefront reads the look of the store's theme by its drafts with (<c>GET api/site-builder/theme/preview</c>), until it expires.
    /// For an editor who reads the store's theme.
    /// </summary>
    [HttpPost("theme-link")]
    [ProducesResponseType(typeof(PreviewThemeLink), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<PreviewThemeLink>> CreateThemeLink([FromBody] PreviewThemeLinkRequest request, CancellationToken cancellationToken = default)
    {
        if (request == null)
        {
            return BadRequest(new { error = "The request has no body." });
        }

        var operationRequest = new PreviewThemeLinkOperationRequest
        {
            StoreId = request.StoreId,
            Theme = request.Theme,
            BindingErrors = ModelState.GetBindingErrors(),
        };

        return (await previewAccessService.CreateThemeLinkAsync(operationRequest, User, cancellationToken)).ToActionResult();
    }
}
