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
    IAuthorizationService authorizationService,
    IValidator<SiteBuilderStoreRequest> storeRequestValidator) : Controller
{
    // the folder's limit and the CSS's, with room for JSON's escapes
    private const int MaxSourcesRequestSize = 6 * 1024 * 1024;
    private const int MaxCssRequestSize = 3 * 1024 * 1024;

    private const string CssContentType = "text/css; charset=utf-8";

    // named by its content, a published file never changes
    private const string ImmutableCacheControl = "public, max-age=31536000, immutable";

    private const string ThemeMismatchError = "theme: the query names another design than the body.";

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

    [HttpGet("theme/sources")]
    [Authorize(ModuleConstants.Security.Permissions.Theme)]
    [ProducesResponseType(typeof(ThemeDesignSources), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<ThemeDesignSources>> GetSources([FromQuery] string storeId, [FromQuery] string theme = null,
        CancellationToken cancellationToken = default)
    {
        if (await CheckRequestAsync(storeId, write: false, cancellationToken) is { } refused)
        {
            return refused;
        }

        return Ok(await themeDesignService.GetSourcesAsync(storeId, GetTheme(theme), cancellationToken));
    }

    /// <summary>
    /// Replaces the design's sources in the theme's draft with the folder; an empty folder deletes the design. Answers 412 when the sources changed
    /// since <see cref="ThemeDesignSourcesSaveRequest.BaseHash"/>, and 428 without it.
    /// </summary>
    [HttpPut("theme/sources")]
    [Authorize(ModuleConstants.Security.Permissions.Update)]
    [Authorize(ModuleConstants.Security.Permissions.Theme)]
    [RequestSizeLimit(MaxSourcesRequestSize)]
    [ProducesResponseType(typeof(ThemeDesignSources), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status412PreconditionFailed)]
    [ProducesResponseType(StatusCodes.Status428PreconditionRequired)]
    public async Task<ActionResult<ThemeDesignSources>> SaveSources([FromQuery] string storeId, [FromBody] ThemeDesignSourcesSaveRequest request,
        [FromQuery] string theme = null, CancellationToken cancellationToken = default)
    {
        if (await CheckRequestAsync(storeId, write: true, cancellationToken) is { } refused)
        {
            return refused;
        }

        if (request == null)
        {
            return BadRequest(new { error = "The request has no body." });
        }

        if (!TryTakeTheme(theme, request.Theme, out var requestTheme))
        {
            return BadRequest(new { error = ThemeMismatchError });
        }

        request.Theme = requestTheme;

        try
        {
            return Ok(await themeDesignService.SaveSourcesAsync(storeId, request, cancellationToken));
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
            return StatusCode(StatusCodes.Status412PreconditionFailed, new { error = ex.Message });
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
        [FromQuery] string theme = null, CancellationToken cancellationToken = default)
    {
        if (await CheckRequestAsync(storeId, write: true, cancellationToken) is { } refused)
        {
            return refused;
        }

        if (request == null)
        {
            return BadRequest(new { error = "The request has no body." });
        }

        if (!TryTakeTheme(theme, request.Theme, out var requestTheme))
        {
            return BadRequest(new { error = ThemeMismatchError });
        }

        request.Theme = requestTheme;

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
    public async Task<ActionResult<ThemeDesignSources>> CreateDesign([FromQuery] string storeId, [FromBody] ThemeDesignCreateRequest request,
        CancellationToken cancellationToken = default)
    {
        if (request == null)
        {
            return await RefuseOrAsync(storeId, () => Task.FromResult<ThemeDesignSources>(null), cancellationToken);
        }

        return await RefuseOrAsync(storeId, () => themeDesignService.CreateAsync(storeId, request, cancellationToken), cancellationToken);
    }

    /// <summary>Gives an own design another title as a draft; its name, which its CSS is scoped to, stays.</summary>
    [HttpPatch("theme/design")]
    [Authorize(ModuleConstants.Security.Permissions.Update)]
    [Authorize(ModuleConstants.Security.Permissions.Theme)]
    [ProducesResponseType(typeof(ThemeDesignSources), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<ThemeDesignSources>> RenameDesign([FromQuery] string storeId, [FromBody] ThemeDesignRenameRequest request,
        [FromQuery] string theme = null, CancellationToken cancellationToken = default)
    {
        if (request == null)
        {
            return await RefuseOrAsync(storeId, () => Task.FromResult<ThemeDesignSources>(null), cancellationToken);
        }

        if (!TryTakeTheme(theme, request.Theme, out var requestTheme))
        {
            return await RefuseOrAsync(storeId, () => throw new ThemeValidationException([ThemeMismatchError]), cancellationToken);
        }

        request.Theme = requestTheme;

        return await RefuseOrAsync(storeId, () => themeDesignService.RenameAsync(storeId, request, cancellationToken), cancellationToken);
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
    public Task<ActionResult<ThemeDesignSources>> DeleteDesign([FromQuery] string storeId, [FromQuery] string baseHash, [FromQuery] string theme = null,
        CancellationToken cancellationToken = default)
    {
        return RefuseOrAsync(storeId, () => themeDesignService.DeleteAsync(storeId, GetTheme(theme), baseHash, cancellationToken), cancellationToken);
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
    public Task<ActionResult<ThemeDesignSources>> RestoreDesign([FromQuery] string storeId, [FromQuery] string theme = null,
        CancellationToken cancellationToken = default)
    {
        return RefuseOrAsync(storeId, () => themeDesignService.RestoreAsync(storeId, GetTheme(theme), dryRun: false, cancellationToken), cancellationToken);
    }

    /// <summary>
    /// Discards the changes of an own design since the last theme publication: its sources go back to the live ones, and its title stays.
    /// Answers 412 when its sources changed since <paramref name="baseHash"/> and are not the live ones, and 428 without it.
    /// </summary>
    [HttpPost("theme/design/reset")]
    [Authorize(ModuleConstants.Security.Permissions.Update)]
    [Authorize(ModuleConstants.Security.Permissions.Theme)]
    [ProducesResponseType(typeof(ThemeDesignSources), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status412PreconditionFailed)]
    [ProducesResponseType(StatusCodes.Status428PreconditionRequired)]
    public Task<ActionResult<ThemeDesignSources>> ResetDesignLook([FromQuery] string storeId, [FromQuery] string baseHash, [FromQuery] string theme = null,
        CancellationToken cancellationToken = default)
    {
        return RefuseOrAsync(storeId, () => themeDesignService.ResetLookAsync(storeId, GetTheme(theme), baseHash, dryRun: false, cancellationToken), cancellationToken);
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
    public async Task<ActionResult> GetDesignCss([FromQuery] string storeId, [FromQuery] string theme = null, CancellationToken cancellationToken = default)
    {
        if (await CheckRequestAsync(storeId, write: false, cancellationToken) is { } refused)
        {
            return refused;
        }

        var css = await themeDesignService.GetDesignCssAsync(storeId, GetTheme(theme), cancellationToken);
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

        if (!previewAccessService.TryReadThemeLink(storeId, link, out var theme)
            || await themeDesignService.GetPreviewAsync(storeId, theme, cancellationToken) is not { } preview)
        {
            return NotFound();
        }

        return Ok(preview);
    }

    private static string GetTheme(string theme) => string.IsNullOrWhiteSpace(theme) ? null : theme.Trim();

    /// <summary>The design a request is of: the query's, which the body may repeat, else the body's; false when the two differ.</summary>
    private static bool TryTakeTheme(string query, string body, out string theme)
    {
        var queryTheme = GetTheme(query);
        theme = queryTheme ?? body;

        return queryTheme == null || body == null || string.Equals(queryTheme, body, StringComparison.Ordinal);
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
        catch (SiteBuilderContentVersionRequiredException ex)
        {
            return StatusCode(StatusCodes.Status428PreconditionRequired, new { error = ex.Message });
        }
        catch (SiteBuilderContentConflictException ex)
        {
            return StatusCode(StatusCodes.Status412PreconditionFailed, new { error = ex.Message });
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
