using System;
using System.Threading;
using System.Threading.Tasks;
using FluentValidation;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using VirtoCommerce.SiteBuilder.Core;
using VirtoCommerce.SiteBuilder.Core.Models;
using VirtoCommerce.SiteBuilder.Core.Services;
using VirtoCommerce.SiteBuilder.Core.Theme;
using VirtoCommerce.SiteBuilder.Web.Extensions;

namespace VirtoCommerce.SiteBuilder.Web.Controllers.Api;

/// <summary>
/// The theme's designs: the sources of each own design, which the designer edits, the CSS the storefront's preview builds from them, which the
/// server checks before it keeps it, and the design the store shows. Each write is a draft that the next theme publication puts live. The
/// optional <c>theme</c> of a request names the own design, as "sb-acme"; without it the request is of the one the store shows, or the only one.
/// </summary>
[Route("api/site-builder")]
[Authorize]
public class ThemeDesignController(
    IThemeDesignService themeDesignService,
    IThemeDesignQueryService themeDesignQueryService,
    IAuthorizationService authorizationService,
    IValidator<SiteBuilderStoreRequest> storeRequestValidator) : Controller
{
    // the folder's limit and the CSS's, with room for JSON's escapes
    private const int MaxSourcesMegabytes = 6;
    private const int MaxCssMegabytes = 3;

    private const string CssContentType = "text/css; charset=utf-8";

    // named by its content, a published file never changes
    private const string ImmutableCacheControl = "public, max-age=31536000, immutable";

    private const string NameMismatchError = "name: the query names another design than the body.";

    /// <summary>The storefront's built-in designs, the theme's own ones, deleted ones too, and the design the store shows.</summary>
    [HttpGet("theme/designs")]
    [Authorize(ModuleConstants.Security.Permissions.Theme)]
    [ProducesResponseType(typeof(ThemeDesignList), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<ThemeDesignList>> ListDesigns([FromQuery] string storeId, CancellationToken cancellationToken = default)
    {
        if (await CheckRequestAsync(storeId, write: false, cancellationToken) is { } refused)
        {
            return refused;
        }

        return Ok(await themeDesignService.ListAsync(storeId, cancellationToken));
    }

    [HttpGet("theme/design/sources")]
    [Authorize(ModuleConstants.Security.Permissions.Theme)]
    [ProducesResponseType(typeof(ThemeDesignSources), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<ThemeDesignSources>> GetSources([FromQuery] string storeId, [FromQuery] string name = null,
        CancellationToken cancellationToken = default)
    {
        if (await CheckRequestAsync(storeId, write: false, cancellationToken) is { } refused)
        {
            return refused;
        }

        return Ok(await themeDesignService.GetSourcesAsync(storeId, GetName(name), cancellationToken));
    }

    /// <summary>
    /// Replaces the design's sources in the theme's draft with the folder. Answers 412 when the sources changed since
    /// <see cref="ThemeDesignSourcesSaveRequest.BaseHash"/>, 428 without it, and 400 for a folder without files: DELETE theme/design deletes a design.
    /// </summary>
    [HttpPut("theme/design/sources")]
    [Authorize(ModuleConstants.Security.Permissions.Update)]
    [Authorize(ModuleConstants.Security.Permissions.Theme)]
    [RequestSizeLimit(MaxSourcesMegabytes * OversizeRequestAttribute.BytesInMegabyte)]
    [OversizeRequest("design", MaxSourcesMegabytes)]
    [ProducesResponseType(typeof(ThemeDesignSources), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status412PreconditionFailed)]
    [ProducesResponseType(StatusCodes.Status428PreconditionRequired)]
    public Task<ActionResult<ThemeDesignSources>> SaveSources([FromQuery] string storeId, [FromBody] ThemeDesignSourcesSaveRequest request,
        [FromQuery] string name = null, CancellationToken cancellationToken = default)
    {
        return WriteBodyAsync(storeId, request, () =>
        {
            request.Name = TakeName(name, request.Name);

            return themeDesignService.SaveSourcesAsync(storeId, request, cancellationToken);
        }, StatusCodes.Status412PreconditionFailed, cancellationToken);
    }

    /// <summary>
    /// Saves the CSS the storefront's preview built from the stored sources as the design's draft, once the server's checks pass. Answers 400 with
    /// the violations, each "line N: rule: message", and 409 when the CSS was built from other sources than those stored.
    /// </summary>
    [HttpPut("theme/design/css")]
    [Authorize(ModuleConstants.Security.Permissions.Update)]
    [Authorize(ModuleConstants.Security.Permissions.Theme)]
    [RequestSizeLimit(MaxCssMegabytes * OversizeRequestAttribute.BytesInMegabyte)]
    [OversizeRequest("CSS", MaxCssMegabytes)]
    [ProducesResponseType(typeof(ThemeDesignBuild), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public Task<ActionResult<ThemeDesignBuild>> SaveCss([FromQuery] string storeId, [FromBody] ThemeDesignCssSaveRequest request,
        [FromQuery] string name = null, CancellationToken cancellationToken = default)
    {
        return WriteBodyAsync(storeId, request, () =>
        {
            request.Name = TakeName(name, request.Name);

            return themeDesignService.SaveCssAsync(storeId, request, cancellationToken);
        }, StatusCodes.Status409Conflict, cancellationToken);
    }

    /// <summary>
    /// Chooses the design the store shows, as a draft the next theme publication puts live: a built-in design of the storefront the catalog names,
    /// as "soft", or the theme's own design by its name; an empty name is the storefront's default and needs no catalog. Answers 400 for a design
    /// there is not. The last choice saved wins.
    /// </summary>
    [HttpPut("theme/design/choice")]
    [Authorize(ModuleConstants.Security.Permissions.Update)]
    [Authorize(ModuleConstants.Security.Permissions.Theme)]
    [ProducesResponseType(typeof(ThemeDesignSources), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public Task<ActionResult<ThemeDesignSources>> SaveChoice([FromQuery] string storeId, [FromBody] ThemeDesignChoiceSaveRequest request,
        CancellationToken cancellationToken = default)
    {
        return WriteBodyAsync(storeId, request, () => themeDesignService.SaveChoiceAsync(storeId, request, cancellationToken), StatusCodes.Status412PreconditionFailed,
            cancellationToken);
    }

    /// <summary>
    /// Creates an own design named after the title: from the storefront's example of a built-in design, which it chooses, or as a copy of another
    /// own design (<see cref="ThemeDesignCreateRequest.CopyOf"/>), which leaves the choice. Answers 400 when the theme keeps as many designs as the
    /// store's limit, or the storefront has no example for the base.
    /// </summary>
    [HttpPost("theme/design")]
    [Authorize(ModuleConstants.Security.Permissions.Update)]
    [Authorize(ModuleConstants.Security.Permissions.Theme)]
    [ProducesResponseType(typeof(ThemeDesignSources), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public Task<ActionResult<ThemeDesignSources>> CreateDesign([FromQuery] string storeId, [FromBody] ThemeDesignCreateRequest request,
        CancellationToken cancellationToken = default)
    {
        return WriteBodyAsync(storeId, request, () => themeDesignService.CreateAsync(storeId, request, cancellationToken), StatusCodes.Status412PreconditionFailed,
            cancellationToken);
    }

    /// <summary>
    /// Gives an own design another title as a draft; its name, which its CSS is scoped to, stays. Answers 412 when its sources changed since
    /// <see cref="ThemeDesignRenameRequest.BaseHash"/>, and 428 without it.
    /// </summary>
    [HttpPatch("theme/design")]
    [Authorize(ModuleConstants.Security.Permissions.Update)]
    [Authorize(ModuleConstants.Security.Permissions.Theme)]
    [ProducesResponseType(typeof(ThemeDesignSources), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status412PreconditionFailed)]
    [ProducesResponseType(StatusCodes.Status428PreconditionRequired)]
    public Task<ActionResult<ThemeDesignSources>> RenameDesign([FromQuery] string storeId, [FromBody] ThemeDesignRenameRequest request,
        [FromQuery] string name = null, CancellationToken cancellationToken = default)
    {
        return WriteBodyAsync(storeId, request, () =>
        {
            request.Name = TakeName(name, request.Name);

            return themeDesignService.RenameAsync(storeId, request, cancellationToken);
        }, StatusCodes.Status412PreconditionFailed, cancellationToken);
    }

    /// <summary>
    /// Deletes an own design as a draft, which can be brought back until the next theme publication. Answers 412 when its sources changed since
    /// <paramref name="baseHash"/>, and 428 without it, unless the design is broken and has none.
    /// </summary>
    [HttpDelete("theme/design")]
    [Authorize(ModuleConstants.Security.Permissions.Update)]
    [Authorize(ModuleConstants.Security.Permissions.Theme)]
    [ProducesResponseType(typeof(ThemeDesignSources), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status412PreconditionFailed)]
    [ProducesResponseType(StatusCodes.Status428PreconditionRequired)]
    public Task<ActionResult<ThemeDesignSources>> DeleteDesign([FromQuery] string storeId, [FromQuery] string baseHash, [FromQuery] string name = null,
        CancellationToken cancellationToken = default)
    {
        return WriteAsync(storeId, () => themeDesignService.DeleteAsync(storeId, GetName(name), baseHash, dryRun: false, cancellationToken),
            StatusCodes.Status412PreconditionFailed, cancellationToken);
    }

    /// <summary>
    /// Brings back a design deleted since the last theme publication: the one named, else the deleted one chosen, else the only one deleted.
    /// </summary>
    [HttpPost("theme/design/restore")]
    [Authorize(ModuleConstants.Security.Permissions.Update)]
    [Authorize(ModuleConstants.Security.Permissions.Theme)]
    [ProducesResponseType(typeof(ThemeDesignSources), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public Task<ActionResult<ThemeDesignSources>> RestoreDesign([FromQuery] string storeId, [FromQuery] string name = null,
        CancellationToken cancellationToken = default)
    {
        return WriteAsync(storeId, () => themeDesignService.RestoreAsync(storeId, GetName(name), dryRun: false, cancellationToken),
            StatusCodes.Status412PreconditionFailed, cancellationToken);
    }

    /// <summary>
    /// Discards the changes of an own design since the last theme publication: its sources go back to the live ones, and its title stays.
    /// Answers 412 when its sources changed since <paramref name="baseHash"/> and are not the live ones, and 428 without it, unless the draft does
    /// not read and the design has none.
    /// </summary>
    [HttpPost("theme/design/reset")]
    [Authorize(ModuleConstants.Security.Permissions.Update)]
    [Authorize(ModuleConstants.Security.Permissions.Theme)]
    [ProducesResponseType(typeof(ThemeDesignSources), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status412PreconditionFailed)]
    [ProducesResponseType(StatusCodes.Status428PreconditionRequired)]
    public Task<ActionResult<ThemeDesignSources>> ResetDesignLook([FromQuery] string storeId, [FromQuery] string baseHash, [FromQuery] string name = null,
        CancellationToken cancellationToken = default)
    {
        return WriteAsync(storeId, () => themeDesignService.ResetLookAsync(storeId, GetName(name), baseHash, dryRun: false, cancellationToken),
            StatusCodes.Status412PreconditionFailed, cancellationToken);
    }

    /// <summary>
    /// The CSS last built of an own design, its draft over the live one, for the designer's small scene of it. Answers 404 when the theme has no such
    /// design or it was never built.
    /// </summary>
    [HttpGet("theme/design/css")]
    [Authorize(ModuleConstants.Security.Permissions.Theme)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult> GetDesignCss([FromQuery] string storeId, [FromQuery] string name = null, CancellationToken cancellationToken = default)
    {
        if (await CheckRequestAsync(storeId, write: false, cancellationToken) is { } refused)
        {
            return refused;
        }

        var css = await themeDesignService.GetDesignCssAsync(storeId, GetName(name), cancellationToken);
        if (css == null)
        {
            return NotFound();
        }

        Response.Headers.XContentTypeOptions = "nosniff";

        return Content(css, CssContentType);
    }

    /// <summary>
    /// Anonymous: the storefront loads a published theme's CSS as a style sheet, and a publication's snapshot, which names it, is public too. Only
    /// a file a publication wrote is served, by the hash of its content, so a draft never is.
    /// </summary>
    [HttpGet("theme/css/{storeId}/{hash}.css")]
    [AllowAnonymous]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult> GetPublishedCss([FromRoute] string storeId, [FromRoute] string hash, CancellationToken cancellationToken = default)
    {
        var css = await themeDesignQueryService.GetPublishedCssAsync(storeId, hash, cancellationToken);
        if (css == null)
        {
            return NotFound();
        }

        Response.Headers.CacheControl = ImmutableCacheControl;
        Response.Headers.XContentTypeOptions = "nosniff";
        Response.Headers.AccessControlAllowOrigin = "*";

        return Content(css, CssContentType);
    }

    /// <summary>
    /// Anonymous: the storefront of a preview tab has no sign-in of the platform. The link, which an editor's designer asked for
    /// (<c>POST api/site-builder/preview-auth/theme-link</c>), is what lets it read the drafts of the one store and design it was made for.
    /// </summary>
    [HttpGet("theme/preview")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(ThemePreview), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ThemePreview>> GetPreview([FromQuery] string storeId, [FromQuery] string link,
        [FromServices] ISiteBuilderPreviewAccessService previewAccessService, CancellationToken cancellationToken = default)
    {
        Response.Headers.CacheControl = "no-store";

        if (!previewAccessService.TryReadThemeLink(storeId, link, out var name)
            || await themeDesignQueryService.GetPreviewAsync(storeId, name, cancellationToken) is not { } preview)
        {
            return NotFound();
        }

        return Ok(preview);
    }

    private static string GetName(string name) => string.IsNullOrWhiteSpace(name) ? null : name.Trim();

    /// <summary>The design a request is of: the query's, which the body may repeat, else the body's.</summary>
    /// <exception cref="ThemeValidationException">The two differ.</exception>
    private static string TakeName(string query, string body)
    {
        var name = GetName(query);
        if (name != null && body != null && !string.Equals(name, body, StringComparison.Ordinal))
        {
            throw new ThemeValidationException([NameMismatchError]);
        }

        return name ?? body;
    }

    private Task<ActionResult<T>> WriteBodyAsync<T>(string storeId, object request, Func<Task<T>> write, int conflictStatus, CancellationToken cancellationToken) =>
        WriteAsync(storeId, request == null ? null : write, conflictStatus, cancellationToken);

    /// <summary>A write of the design, with what it refuses as the endpoint's status codes.</summary>
    /// <param name="write">Null for a request whose body is missing.</param>
    /// <param name="conflictStatus">The status of a write asked at a version of the sources the theme no longer holds.</param>
    private async Task<ActionResult<T>> WriteAsync<T>(string storeId, Func<Task<T>> write, int conflictStatus, CancellationToken cancellationToken)
    {
        if (await CheckRequestAsync(storeId, write: true, cancellationToken) is { } refused)
        {
            return refused;
        }

        if (write == null)
        {
            return BadRequest(new { error = "The request has no body." });
        }

        try
        {
            return Ok(await write());
        }
        catch (ThemeValidationException ex)
        {
            return BadRequest(new { error = ex.Message, errors = ex.Errors });
        }
        catch (SiteBuilderContentVersionRequiredException ex)
        {
            return StatusCode(StatusCodes.Status428PreconditionRequired, new { error = ex.Message });
        }
        catch (SiteBuilderContentConflictException ex)
        {
            return StatusCode(conflictStatus, new { error = ex.Message });
        }
    }

    private async Task<ActionResult> CheckRequestAsync(string storeId, bool write, CancellationToken cancellationToken)
    {
        var request = new SiteBuilderStoreRequest { StoreId = storeId };
        if (await authorizationService.CheckStoreRequestAsync(User, storeRequestValidator, request, ModelState, cancellationToken) is { } refused)
        {
            return refused;
        }

        // the permissions [Authorize] checks may be scoped to stores, which it does not see
        var permissions = write
            ? new[] { ModuleConstants.Security.Permissions.Update, ModuleConstants.Security.Permissions.Theme }
            : new[] { ModuleConstants.Security.Permissions.Theme };
        foreach (var permission in permissions)
        {
            if (await authorizationService.CheckStoreAccessAsync(User, request, permission) is { } forbidden)
            {
                return forbidden;
            }
        }

        return null;
    }
}
