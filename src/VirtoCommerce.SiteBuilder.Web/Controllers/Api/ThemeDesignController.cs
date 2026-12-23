using System;
using System.Threading;
using System.Threading.Tasks;
using FluentValidation;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using VirtoCommerce.SiteBuilder.Core;
using VirtoCommerce.SiteBuilder.Core.Models;
using VirtoCommerce.SiteBuilder.Core.Theme;
using VirtoCommerce.SiteBuilder.Web.Extensions;

namespace VirtoCommerce.SiteBuilder.Web.Controllers.Api;

/// <summary>
/// The theme's design: the sources the designer edits, and the CSS the storefront's preview builds from them, which the server checks before it
/// keeps it. Each write is a draft that the next theme publication puts live.
/// </summary>
[Route("api/site-builder")]
[Authorize]
public class ThemeDesignController(
    IThemeDesignService themeDesignService,
    IAuthorizationService authorizationService,
    IValidator<SiteBuilderStoreRequest> storeRequestValidator) : Controller
{
    // the folder's limit and the CSS's, with room for JSON's escapes
    private const int MaxSourcesRequestSize = 6 * 1024 * 1024;
    private const int MaxCssRequestSize = 3 * 1024 * 1024;

    private const string CssContentType = "text/css; charset=utf-8";

    // named by its content, a published file never changes
    private const string ImmutableCacheControl = "public, max-age=31536000, immutable";

    [HttpGet("theme/sources")]
    [Authorize(ModuleConstants.Security.Permissions.Theme)]
    [ProducesResponseType(typeof(ThemeDesignSources), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<ThemeDesignSources>> GetSources([FromQuery] string storeId, CancellationToken cancellationToken = default)
    {
        if (await CheckRequestAsync(storeId, write: false, cancellationToken) is { } refused)
        {
            return refused;
        }

        return Ok(await themeDesignService.GetSourcesAsync(storeId, cancellationToken));
    }

    /// <summary>
    /// Replaces the design's sources in the theme's draft with the folder; an empty folder deletes the design. Answers 409 when the sources changed
    /// since <see cref="ThemeDesignSourcesSaveRequest.BaseHash"/>.
    /// </summary>
    [HttpPut("theme/sources")]
    [Authorize(ModuleConstants.Security.Permissions.Update)]
    [Authorize(ModuleConstants.Security.Permissions.Theme)]
    [RequestSizeLimit(MaxSourcesRequestSize)]
    [ProducesResponseType(typeof(ThemeDesignSources), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ThemeDesignSources>> SaveSources([FromQuery] string storeId, [FromBody] ThemeDesignSourcesSaveRequest request,
        CancellationToken cancellationToken = default)
    {
        if (await CheckRequestAsync(storeId, write: true, cancellationToken) is { } refused)
        {
            return refused;
        }

        if (request == null)
        {
            return BadRequest(new { error = "The request has no body." });
        }

        try
        {
            return Ok(await themeDesignService.SaveSourcesAsync(storeId, request, cancellationToken));
        }
        catch (ThemeValidationException ex)
        {
            return BadRequest(new { error = ex.Message, errors = ex.Errors });
        }
        catch (SiteBuilderContentConflictException ex)
        {
            return Conflict(new { error = ex.Message });
        }
    }

    /// <summary>
    /// Saves the CSS the storefront's preview built from the stored sources as the design's draft, once the server's checks pass. Answers 400 with
    /// the violations, each "line N: rule: message", and 409 when the CSS was built from other sources than those stored.
    /// </summary>
    [HttpPut("theme/css")]
    [Authorize(ModuleConstants.Security.Permissions.Update)]
    [Authorize(ModuleConstants.Security.Permissions.Theme)]
    [RequestSizeLimit(MaxCssRequestSize)]
    [ProducesResponseType(typeof(ThemeDesignBuild), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ThemeDesignBuild>> SaveCss([FromQuery] string storeId, [FromBody] ThemeDesignCssSaveRequest request,
        CancellationToken cancellationToken = default)
    {
        if (await CheckRequestAsync(storeId, write: true, cancellationToken) is { } refused)
        {
            return refused;
        }

        if (request == null)
        {
            return BadRequest(new { error = "The request has no body." });
        }

        try
        {
            return Ok(await themeDesignService.SaveCssAsync(storeId, request, cancellationToken));
        }
        catch (ThemeValidationException ex)
        {
            return BadRequest(new { error = ex.Message, errors = ex.Errors });
        }
        catch (SiteBuilderContentConflictException ex)
        {
            return Conflict(new { error = ex.Message });
        }
    }

    /// <summary>
    /// Chooses the design the store shows, as a draft the next theme publication puts live: a built-in design of the storefront the catalog names,
    /// as "soft", or the theme's own design by its name. Answers 400 for a design there is not.
    /// </summary>
    [HttpPut("theme/design/choice")]
    [Authorize(ModuleConstants.Security.Permissions.Update)]
    [Authorize(ModuleConstants.Security.Permissions.Theme)]
    [ProducesResponseType(typeof(ThemeDesignSources), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<ThemeDesignSources>> SaveChoice([FromQuery] string storeId, [FromBody] ThemeDesignChoiceSaveRequest request,
        CancellationToken cancellationToken = default)
    {
        if (request == null)
        {
            return await RefuseOrAsync(storeId, () => Task.FromResult<ThemeDesignSources>(null), cancellationToken);
        }

        return await RefuseOrAsync(storeId, () => themeDesignService.SaveChoiceAsync(storeId, request, cancellationToken), cancellationToken);
    }

    /// <summary>
    /// Creates the theme's own design from the storefront's example of a built-in design, named after the title, and chooses it. Answers 400 when
    /// the theme has a design already or the storefront has no example for the base.
    /// </summary>
    [HttpPost("theme/design")]
    [Authorize(ModuleConstants.Security.Permissions.Update)]
    [Authorize(ModuleConstants.Security.Permissions.Theme)]
    [ProducesResponseType(typeof(ThemeDesignSources), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<ThemeDesignSources>> CreateDesign([FromQuery] string storeId, [FromBody] ThemeDesignCreateRequest request,
        CancellationToken cancellationToken = default)
    {
        if (request == null)
        {
            return await RefuseOrAsync(storeId, () => Task.FromResult<ThemeDesignSources>(null), cancellationToken);
        }

        return await RefuseOrAsync(storeId, () => themeDesignService.CreateAsync(storeId, request, cancellationToken), cancellationToken);
    }

    /// <summary>
    /// Deletes the theme's own design as a draft, which can be brought back until the next theme publication. Answers 409 when the sources changed
    /// since <paramref name="baseHash"/>.
    /// </summary>
    [HttpDelete("theme/design")]
    [Authorize(ModuleConstants.Security.Permissions.Update)]
    [Authorize(ModuleConstants.Security.Permissions.Theme)]
    [ProducesResponseType(typeof(ThemeDesignSources), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public Task<ActionResult<ThemeDesignSources>> DeleteDesign([FromQuery] string storeId, [FromQuery] string baseHash,
        CancellationToken cancellationToken = default)
    {
        return RefuseOrAsync(storeId, () => themeDesignService.DeleteAsync(storeId, baseHash, cancellationToken), cancellationToken);
    }

    /// <summary>Brings back the design deleted since the last theme publication, and chooses it.</summary>
    [HttpPost("theme/design/restore")]
    [Authorize(ModuleConstants.Security.Permissions.Update)]
    [Authorize(ModuleConstants.Security.Permissions.Theme)]
    [ProducesResponseType(typeof(ThemeDesignSources), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public Task<ActionResult<ThemeDesignSources>> RestoreDesign([FromQuery] string storeId, CancellationToken cancellationToken = default)
    {
        return RefuseOrAsync(storeId, () => themeDesignService.RestoreAsync(storeId, cancellationToken), cancellationToken);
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
        var css = await themeDesignService.GetPublishedCssAsync(storeId, hash, cancellationToken);
        if (css == null)
        {
            return NotFound();
        }

        Response.Headers.CacheControl = ImmutableCacheControl;
        Response.Headers.XContentTypeOptions = "nosniff";
        Response.Headers.AccessControlAllowOrigin = "*";

        return Content(css, CssContentType);
    }

    /// <summary>A write of the design, refused as the others are: a <c>null</c> from <paramref name="write"/> is a request without a body.</summary>
    private async Task<ActionResult<ThemeDesignSources>> RefuseOrAsync(string storeId, Func<Task<ThemeDesignSources>> write,
        CancellationToken cancellationToken)
    {
        if (await CheckRequestAsync(storeId, write: true, cancellationToken) is { } refused)
        {
            return refused;
        }

        try
        {
            var result = await write();
            if (result == null)
            {
                return BadRequest(new { error = "The request has no body." });
            }

            return Ok(result);
        }
        catch (ThemeValidationException ex)
        {
            return BadRequest(new { error = ex.Message, errors = ex.Errors });
        }
        catch (SiteBuilderContentConflictException ex)
        {
            return Conflict(new { error = ex.Message });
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
