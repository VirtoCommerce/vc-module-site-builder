using System;
using System.Globalization;
using System.IO;
using System.Net.Mime;
using System.Threading;
using System.Threading.Tasks;
using FluentValidation;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using VirtoCommerce.SiteBuilder.Core;
using VirtoCommerce.SiteBuilder.Core.Models;
using VirtoCommerce.SiteBuilder.Core.Services;
using VirtoCommerce.SiteBuilder.Core.Theme;
using VirtoCommerce.SiteBuilder.Web.Extensions;
using VirtoCommerce.SiteBuilder.Web.Models;
using VirtoCommerce.Platform.Core.Common;

namespace VirtoCommerce.SiteBuilder.Web.Controllers.Api;

[Route("api/site-builder")]
[Authorize]
public class ThemeController(
    IThemeOperationService themeOperationService,
    ISchemaCatalogService schemaCatalogService,
    IThemePaletteService themePaletteService,
    IAuthorizationService authorizationService,
    IValidator<SiteBuilderStoreRequest> storeRequestValidator,
    IValidator<ThemePaletteGenerationRequest> paletteGenerationRequestValidator,
    IValidator<ThemePaletteCheckRequest> paletteCheckRequestValidator) : Controller
{
    private const int MaxCatalogMegabytes = 8;

    /// <summary>Of a catalog upload, in bytes: anyone who may save a page uploads one, and every save and publication reads it.</summary>
    public const int MaxCatalogSize = MaxCatalogMegabytes * OversizeRequestAttribute.BytesInMegabyte;

    [HttpPost("theme/publish")]
    [Authorize(ModuleConstants.Security.Permissions.Publish)]
    [ProducesResponseType(typeof(ThemePublicationPointer), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status412PreconditionFailed)]
    public async Task<ActionResult<ThemePublicationPointer>> Publish([FromQuery] string storeId, [FromQuery] string catalogHash,
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] ThemePublishRequest body = null, CancellationToken cancellationToken = default)
    {
        if (body is { ExpectedVersions: null })
        {
            ModelState.AddModelError(nameof(ThemePublishRequest.ExpectedVersions),
                "The body names no expectedVersions: send the draftVersions of theme/status, or no body to publish the drafts as they are.");
        }

        var request = new ThemePublishOperationRequest
        {
            StoreId = storeId,
            CatalogHash = catalogHash,
            ExpectedVersions = body?.ExpectedVersions,
            BindingErrors = ModelState.GetBindingErrors(),
        };

        return (await themeOperationService.PublishAsync(request, User, cancellationToken)).ToActionResult();
    }

    /// <summary>
    /// Deletes an alternate template in the theme's draft: the next theme publication removes it, and a Discard of its draft brings it back.
    /// Answers 409 with the rules and pages that name the template, which keep it from being deleted.
    /// </summary>
    [HttpDelete("theme/template")]
    [Authorize(ModuleConstants.Security.Permissions.Update)]
    [Authorize(ModuleConstants.Security.Permissions.Templates)]
    [ProducesResponseType(typeof(ThemeTemplateDeleteResult), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status412PreconditionFailed)]
    [ProducesResponseType(StatusCodes.Status428PreconditionRequired)]
    public async Task<ActionResult<ThemeTemplateDeleteResult>> DeleteTemplate([FromQuery] string storeId, [FromQuery] string key, [FromQuery] string eTag,
        CancellationToken cancellationToken = default)
    {
        var request = new ThemeTemplateDeleteRequest { StoreId = storeId, Key = key, ETag = eTag, BindingErrors = ModelState.GetBindingErrors() };
        var result = await themeOperationService.DeleteTemplateAsync(request, User, cancellationToken);
        if (result.Status == SiteBuilderOperationStatus.Invalid && result.Value?.References.Count > 0)
        {
            return Conflict(new { error = result.Error, errors = result.Errors, references = result.Value.References });
        }

        return result.ToActionResult();
    }

    [HttpGet("theme/status")]
    [ProducesResponseType(typeof(ThemeStatus), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<ThemeStatus>> GetStatus([FromQuery] string storeId, CancellationToken cancellationToken = default)
    {
        var request = new SiteBuilderOperationRequest { StoreId = storeId, BindingErrors = ModelState.GetBindingErrors() };

        return (await themeOperationService.GetStatusAsync(request, User, cancellationToken)).ToActionResult();
    }

    [HttpPut("catalog")]
    [Authorize(ModuleConstants.Security.Permissions.Update)]
    [RequestSizeLimit(MaxCatalogSize)]
    [ProducesResponseType(typeof(SchemaCatalogPointer), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<SchemaCatalogPointer>> SaveCatalog([FromQuery] string storeId, CancellationToken cancellationToken = default)
    {
        if (await CheckRequestAsync(storeId, cancellationToken) is { } refused)
        {
            return refused;
        }

        // read as text: the service parses the catalog itself, while MVC's JSON settings would turn its dates to UTC
        string catalog;
        try
        {
            using var reader = new StreamReader(Request.Body);
            catalog = await reader.ReadToEndAsync(cancellationToken);
        }
        catch (BadHttpRequestException ex) when (ex.StatusCode == StatusCodes.Status413PayloadTooLarge)
        {
            return BadRequest(new { error = string.Create(CultureInfo.InvariantCulture, $"The catalog is larger than {MaxCatalogMegabytes} MB.") });
        }

        try
        {
            var result = AbstractTypeFactory<SchemaCatalogPointer>.TryCreateInstance();
            result.Hash = await schemaCatalogService.SaveAsync(storeId, catalog, cancellationToken);
            return Ok(result);
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
    }

    [HttpGet("catalog")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult> GetCatalog([FromQuery] string storeId, [FromQuery] string hash, CancellationToken cancellationToken = default)
    {
        if (await CheckRequestAsync(storeId, cancellationToken, hash) is { } refused)
        {
            return refused;
        }

        var catalog = await schemaCatalogService.GetAsync(storeId, hash, cancellationToken);
        return catalog == null ? NotFound() : Content(catalog, MediaTypeNames.Application.Json);
    }

    [HttpPost("theme/palette")]
    [Authorize(ModuleConstants.Security.Permissions.Theme)]
    [ProducesResponseType(typeof(ThemePaletteGenerationResult), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<ThemePaletteGenerationResult>> GeneratePalette([FromQuery] string storeId, [FromBody] ThemePaletteGenerationRequest request, CancellationToken cancellationToken = default)
    {
        if ((await CheckRequestAsync(storeId, cancellationToken) ?? await ValidateBodyAsync(paletteGenerationRequestValidator, request, cancellationToken)) is { } refused)
        {
            return refused;
        }

        return Ok(themePaletteService.GeneratePalette(request));
    }

    [HttpPost("theme/palette/check")]
    [Authorize(ModuleConstants.Security.Permissions.Theme)]
    [ProducesResponseType(typeof(ThemePaletteCheckResult), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<ThemePaletteCheckResult>> CheckPalette([FromQuery] string storeId, [FromBody] ThemePaletteCheckRequest request, CancellationToken cancellationToken = default)
    {
        if ((await CheckRequestAsync(storeId, cancellationToken) ?? await ValidateBodyAsync(paletteCheckRequestValidator, request, cancellationToken)) is { } refused)
        {
            return refused;
        }

        return Ok(themePaletteService.CheckPalette(request));
    }

    private Task<ActionResult> CheckRequestAsync(string storeId, CancellationToken cancellationToken, string catalogHash = null)
    {
        var request = new SiteBuilderStoreRequest { StoreId = storeId, CatalogHash = catalogHash };

        return authorizationService.CheckStoreRequestAsync(User, storeRequestValidator, request, ModelState, cancellationToken);
    }

    private async Task<ActionResult> ValidateBodyAsync<T>(IValidator<T> validator, T request, CancellationToken cancellationToken)
    {
        if (request == null)
        {
            return new BadRequestObjectResult(new { error = "The request has no body." });
        }

        return await validator.ValidateRequestAsync(request, ModelState, cancellationToken);
    }
}
