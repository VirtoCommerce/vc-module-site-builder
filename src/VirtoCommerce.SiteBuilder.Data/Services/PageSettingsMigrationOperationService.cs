using System.Diagnostics.CodeAnalysis;
using System.Security.Claims;
using FluentValidation;
using Microsoft.AspNetCore.Authorization;
using Newtonsoft.Json.Linq;
using VirtoCommerce.SiteBuilder.Core;
using VirtoCommerce.SiteBuilder.Core.Models;
using VirtoCommerce.SiteBuilder.Core.Services;
using VirtoCommerce.SiteBuilder.Core.Theme;
using VirtoCommerce.SiteBuilder.Data.BackgroundJobs;
using VirtoCommerce.SiteBuilder.Data.Extensions;
using VirtoCommerce.Platform.Core.Common;
using VirtoCommerce.Platform.Core.Jobs;
using VirtoCommerce.Platform.Core.Security;
using static VirtoCommerce.SiteBuilder.Core.ModuleConstants.Security;

namespace VirtoCommerce.SiteBuilder.Data.Services;

[SuppressMessage("Major Code Smell", "S107:Methods should not have too many parameters",
    Justification = "The services come from dependency injection; a parameter object would only hide them and change the constructor that subclasses call.")]
public class PageSettingsMigrationOperationService(
    IAuthorizationService authorizationService,
    IValidator<SiteBuilderStoreRequest> storeRequestValidator,
    IValidator<PageSettingsMigrationDocumentSearchRequest> documentSearchRequestValidator,
    ISchemaCatalogService schemaCatalogService,
    PageSettingsMigrationRunService runService,
    PageSettingsMigrationRunner runner,
    IBackgroundJob backgroundJob,
    IUserNameResolver userNameResolver) : IPageSettingsMigrationOperationService
{
    private const string ActiveRunError = "Another run of this store is in progress.";
    private const string NothingToRollBackError = "There is nothing to roll back.";

    private static readonly string[] _requiredPermissions = [Permissions.Update, Permissions.Publish];
    private static readonly string[] _requiredSections = [PageSettingsConverter.BreadcrumbsType, PageSettingsConverter.HeadingType];

    public virtual Task<SiteBuilderOperationResult<PageSettingsMigrationStatus>> GetStatusAsync(SiteBuilderOperationRequest request, ClaimsPrincipal user,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        return GetStatusInternalAsync(request, user, cancellationToken);
    }

    private async Task<SiteBuilderOperationResult<PageSettingsMigrationStatus>> GetStatusInternalAsync(SiteBuilderOperationRequest request, ClaimsPrincipal user,
        CancellationToken cancellationToken)
    {
        if (await CheckRequestAsync(request, user, cancellationToken) is { } refused)
        {
            return refused.As<PageSettingsMigrationStatus>();
        }

        var status = AbstractTypeFactory<PageSettingsMigrationStatus>.TryCreateInstance();
        status.MissingPermissions = await GetMissingPermissionsAsync(request.StoreId, user);
        status.CanRun = status.MissingPermissions.Count == 0;
        status.MissingSections = await GetMissingSectionsAsync(request.StoreId, cancellationToken);
        status.StorefrontReady = status.MissingSections.Count == 0;
        status.CanRollback = await runService.HasBackupsAsync(request.StoreId, cancellationToken);
        status.Run = await runService.GetLatestAsync(request.StoreId, cancellationToken);

        return SiteBuilderOperationResult.Success(status);
    }

    public virtual Task<SiteBuilderOperationResult<PageSettingsMigrationDocumentSearchResult>> SearchDocumentsAsync(
        PageSettingsMigrationDocumentSearchOperationRequest request, ClaimsPrincipal user, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        return SearchDocumentsInternalAsync(request, user, cancellationToken);
    }

    private async Task<SiteBuilderOperationResult<PageSettingsMigrationDocumentSearchResult>> SearchDocumentsInternalAsync(
        PageSettingsMigrationDocumentSearchOperationRequest request, ClaimsPrincipal user, CancellationToken cancellationToken)
    {
        var searchRequest = new PageSettingsMigrationDocumentSearchRequest
        {
            StoreId = request.StoreId,
            RunId = request.RunId,
            Skip = request.Skip,
            Take = request.Take,
        };
        if (await CheckDocumentsRequestAsync(searchRequest, request.BindingErrors, user, cancellationToken) is { } refused)
        {
            return refused.As<PageSettingsMigrationDocumentSearchResult>();
        }

        var documents = await runService.GetDocumentsAsync(request.StoreId, request.RunId, cancellationToken);
        if (documents == null)
        {
            return SiteBuilderOperationResult.NotFound().As<PageSettingsMigrationDocumentSearchResult>();
        }

        var found = documents
            .Where(x => request.Outcome == null ? x.Outcome != PageSettingsMigrationOutcome.Unchanged : x.Outcome == request.Outcome)
            .OrderBy(x => x.Outcome is PageSettingsMigrationOutcome.Skipped or PageSettingsMigrationOutcome.Failed ? 0 : 1)
            .ToList();

        var result = AbstractTypeFactory<PageSettingsMigrationDocumentSearchResult>.TryCreateInstance();
        result.TotalCount = found.Count;
        result.Results = found.Skip(request.Skip).Take(request.Take).ToList();

        return SiteBuilderOperationResult.Success(result);
    }

    public virtual Task<SiteBuilderOperationResult<PageSettingsMigrationRun>> StartAsync(PageSettingsMigrationOperationRequest request, ClaimsPrincipal user,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        return StartInternalAsync(request, user, cancellationToken);
    }

    private async Task<SiteBuilderOperationResult<PageSettingsMigrationRun>> StartInternalAsync(PageSettingsMigrationOperationRequest request,
        ClaimsPrincipal user, CancellationToken cancellationToken)
    {
        if (await CheckRunRequestAsync(request, user, cancellationToken) is { } refused)
        {
            return refused.As<PageSettingsMigrationRun>();
        }

        var action = request.DryRun ? PageSettingsMigrationAction.Check : PageSettingsMigrationAction.Move;

        return await EnqueueAsync(request.StoreId, action, user, async () =>
        {
            var missingSections = await GetMissingSectionsAsync(request.StoreId, cancellationToken);

            return missingSections.Count == 0 ? null : SiteBuilderOperationResult.Invalid(
                $"The store's storefront has no {string.Join(" and ", missingSections.Select(x => $"\"{x}\""))} section, so its pages would lose what moves there. " +
                "Update the storefront and open the designer once: it uploads the storefront's sections.");
        }, cancellationToken);
    }

    public virtual Task<SiteBuilderOperationResult<PageSettingsMigrationRun>> RollbackAsync(SiteBuilderOperationRequest request, ClaimsPrincipal user,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        return RollbackInternalAsync(request, user, cancellationToken);
    }

    private async Task<SiteBuilderOperationResult<PageSettingsMigrationRun>> RollbackInternalAsync(SiteBuilderOperationRequest request, ClaimsPrincipal user,
        CancellationToken cancellationToken)
    {
        return await CheckRunRequestAsync(request, user, cancellationToken) is { } refused
            ? refused.As<PageSettingsMigrationRun>()
            : await EnqueueAsync(request.StoreId, PageSettingsMigrationAction.Rollback, user, () => CheckRollbackAsync(request.StoreId, cancellationToken),
                cancellationToken);
    }

    public virtual Task<SiteBuilderOperationResult<PageSettingsMigrationRollbackPreview>> PreviewRollbackAsync(SiteBuilderOperationRequest request,
        ClaimsPrincipal user, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        return PreviewRollbackInternalAsync(request, user, cancellationToken);
    }

    private async Task<SiteBuilderOperationResult<PageSettingsMigrationRollbackPreview>> PreviewRollbackInternalAsync(SiteBuilderOperationRequest request,
        ClaimsPrincipal user, CancellationToken cancellationToken)
    {
        if ((await CheckRunRequestAsync(request, user, cancellationToken)
            ?? await CheckActiveRunAsync(request.StoreId, cancellationToken)
            ?? await CheckRollbackAsync(request.StoreId, cancellationToken)) is { } refused)
        {
            return refused.As<PageSettingsMigrationRollbackPreview>();
        }

        var preview = AbstractTypeFactory<PageSettingsMigrationRollbackPreview>.TryCreateInstance();
        preview.Totals = await runner.PreviewRollbackAsync(request.StoreId, user, cancellationToken);

        return SiteBuilderOperationResult.Success(preview);
    }

    /// <summary>One run per store: what is checked and the run it allows are not parted by another start.</summary>
    private Task<SiteBuilderOperationResult<PageSettingsMigrationRun>> EnqueueAsync(string storeId, PageSettingsMigrationAction action, ClaimsPrincipal user,
        Func<Task<SiteBuilderOperationResult>> check, CancellationToken cancellationToken)
    {
        return runService.ExecuteExclusiveAsync(storeId, async () =>
        {
            if ((await CheckActiveRunAsync(storeId, cancellationToken) ?? await check()) is { } refused)
            {
                return refused.As<PageSettingsMigrationRun>();
            }

            var userName = userNameResolver.GetCurrentUserName();
            var run = await runService.CreateAsync(storeId, action, userName, cancellationToken);
            try
            {
                await backgroundJob.Enqueue<PageSettingsMigrationJob>(new PageSettingsMigrationJobPayload
                {
                    StoreId = storeId,
                    RunId = run.Id,
                    Action = action,
                    UserName = user?.Identity?.Name,
                    UserEmail = user?.FindFirstValue(ClaimTypes.Email),
                    CurrentUserName = userName,
                }, cancellationToken: cancellationToken);
            }
            catch
            {
                // nobody will execute it, and it would block the store until it counts as interrupted
                await runService.DeleteAsync(run.Id, CancellationToken.None);
                throw;
            }

            return SiteBuilderOperationResult.Success(run);
        }, cancellationToken);
    }

    private async Task<SiteBuilderOperationResult> CheckActiveRunAsync(string storeId, CancellationToken cancellationToken) =>
        PageSettingsMigrationRunService.IsActive(await runService.GetLatestAsync(storeId, cancellationToken))
            ? SiteBuilderOperationResult.ConcurrentChange(ActiveRunError)
            : null;

    private async Task<SiteBuilderOperationResult> CheckRollbackAsync(string storeId, CancellationToken cancellationToken) =>
        await runService.HasBackupsAsync(storeId, cancellationToken) ? null : SiteBuilderOperationResult.Invalid(NothingToRollBackError);

    private async Task<SiteBuilderOperationResult> CheckRunRequestAsync(SiteBuilderOperationRequest request, ClaimsPrincipal user,
        CancellationToken cancellationToken)
    {
        if (await CheckRequestAsync(request, user, cancellationToken) is { } refused)
        {
            return refused;
        }

        return (await GetMissingPermissionsAsync(request.StoreId, user)).Count == 0 ? null : SiteBuilderOperationResult.Forbidden();
    }

    /// <summary>Store access first, so a user bound to another store cannot tell from a refused request which stores exist.</summary>
    protected virtual async Task<SiteBuilderOperationResult> CheckRequestAsync(SiteBuilderOperationRequest request, ClaimsPrincipal user,
        CancellationToken cancellationToken)
    {
        var storeRequest = new SiteBuilderStoreRequest { StoreId = request.StoreId };

        return await authorizationService.CheckStoreOperationAsync(user, storeRequest)
            ?? await storeRequestValidator.CheckOperationRequestAsync(storeRequest, request.BindingErrors, cancellationToken);
    }

    /// <summary>Store access first, as for the other requests.</summary>
    protected virtual async Task<SiteBuilderOperationResult> CheckDocumentsRequestAsync(PageSettingsMigrationDocumentSearchRequest request,
        IList<string> bindingErrors, ClaimsPrincipal user, CancellationToken cancellationToken)
    {
        return await authorizationService.CheckStoreOperationAsync(user, request)
               ?? await documentSearchRequestValidator.CheckOperationRequestAsync(request, bindingErrors, cancellationToken);
    }

    private async Task<IList<string>> GetMissingPermissionsAsync(string storeId, ClaimsPrincipal user)
    {
        var storeRequest = new SiteBuilderStoreRequest { StoreId = storeId };
        var missing = new List<string>();
        foreach (var permission in _requiredPermissions)
        {
            if (await authorizationService.CheckStoreOperationAsync(user, storeRequest, permission) != null)
            {
                missing.Add(permission);
            }
        }

        return missing;
    }

    private async Task<IList<string>> GetMissingSectionsAsync(string storeId, CancellationToken cancellationToken)
    {
        var catalog = await schemaCatalogService.GetCatalogObjectAsync(storeId, hash: null, cancellationToken);
        var sections = catalog?[ModuleConstants.SchemaKinds.Sections] as JObject;

        return _requiredSections.Where(x => sections?.ContainsKey(x) != true).ToList();
    }
}
