using System.Security.Claims;
using FluentValidation;
using Microsoft.AspNetCore.Authorization;
using VirtoCommerce.SiteBuilder.Core.History;
using VirtoCommerce.SiteBuilder.Core.Models;
using VirtoCommerce.SiteBuilder.Core.Services;
using VirtoCommerce.SiteBuilder.Core.Theme;
using VirtoCommerce.SiteBuilder.Data.Extensions;
using VirtoCommerce.SiteBuilder.Data.Theme;
using VirtoCommerce.SiteBuilder.Data.Validation;
using VirtoCommerce.Platform.Core.Common;
using static VirtoCommerce.SiteBuilder.Core.ModuleConstants.ChangePreview;
using static VirtoCommerce.SiteBuilder.Core.ModuleConstants.PageStatuses;
using static VirtoCommerce.SiteBuilder.Core.ModuleConstants.Security.Permissions;

namespace VirtoCommerce.SiteBuilder.Data.Services;

public class ThemeOperationService(
    IAuthorizationService authorizationService,
    IValidator<SiteBuilderStoreRequest> storeRequestValidator,
    IThemePublisher themePublisher,
    IContentHistory contentHistory,
    IThemeTemplateService themeTemplateService) : IThemeOperationService
{
    private const string NoHistoryWarning = "The store keeps no content history, so who last changed the drafts is not known.";
    private const string NotTemplateKeyError = "key must be a template key: product, category or page with an alternate name, such as 'product.with-video'.";
    private const string TemplateVersionRequiredError = "Read the template with designer/theme-file and send its ETag before deleting it.";

    public virtual Task<SiteBuilderOperationResult<ThemePublicationPointer>> PublishAsync(ThemePublishOperationRequest request, ClaimsPrincipal user,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        return PublishInternalAsync(request, user, cancellationToken);
    }

    private async Task<SiteBuilderOperationResult<ThemePublicationPointer>> PublishInternalAsync(ThemePublishOperationRequest request, ClaimsPrincipal user,
        CancellationToken cancellationToken)
    {
        var storeRequest = new SiteBuilderStoreRequest { StoreId = request.StoreId, CatalogHash = request.CatalogHash };
        if (await CheckRequestAsync(storeRequest, request.BindingErrors, user, cancellationToken) is { } refused)
        {
            return refused.As<ThemePublicationPointer>();
        }

        try
        {
            if (request.DryRun)
            {
                var publication = await themePublisher.PreviewPublishAsync(request.StoreId, request.CatalogHash, cancellationToken);
                return SiteBuilderOperationResult.DryRun<ThemePublicationPointer>(await CreatePublishPreviewAsync(request.StoreId, publication, cancellationToken));
            }

            var result = AbstractTypeFactory<ThemePublicationPointer>.TryCreateInstance();
            result.Publication = await themePublisher.PublishAsync(request.StoreId, request.CatalogHash, request.ExpectedVersions, user, cancellationToken);

            return SiteBuilderOperationResult.Success(result, affectsPublished: request.ReportImpact);
        }
        catch (ThemeValidationException ex)
        {
            return SiteBuilderOperationResult.Invalid(ex.Message, ex.Errors).As<ThemePublicationPointer>();
        }
        catch (SiteBuilderContentConflictException ex)
        {
            return SiteBuilderOperationResult.Conflict(ex.Message).As<ThemePublicationPointer>();
        }
    }

    public virtual Task<SiteBuilderOperationResult<ThemeTemplateDeleteResult>> DeleteTemplateAsync(ThemeTemplateDeleteRequest request, ClaimsPrincipal user,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        return DeleteTemplateInternalAsync(request, user, cancellationToken);
    }

    private async Task<SiteBuilderOperationResult<ThemeTemplateDeleteResult>> DeleteTemplateInternalAsync(ThemeTemplateDeleteRequest request,
        ClaimsPrincipal user, CancellationToken cancellationToken)
    {
        var storeRequest = new SiteBuilderStoreRequest { StoreId = request.StoreId };
        // a template is a theme file and the delete a write: both permissions on top of builder:read for the store
        var refused = await CheckRequestAsync(storeRequest, request.BindingErrors, user, cancellationToken)
                      ?? await authorizationService.CheckStoreOperationAsync(user, storeRequest, Update)
                      ?? await authorizationService.CheckStoreOperationAsync(user, storeRequest, Templates);
        if (refused != null)
        {
            return refused.As<ThemeTemplateDeleteResult>();
        }

        if (request.Key == null || !ThemeStorage.IsTemplateKey(request.Key))
        {
            return SiteBuilderOperationResult.Invalid(NotTemplateKeyError).As<ThemeTemplateDeleteResult>();
        }

        if (!ThemeTemplateDeletion.IsDeletable(request.Key))
        {
            return SiteBuilderOperationResult.Invalid(ThemeTemplateService.NotDeletableMessage).As<ThemeTemplateDeleteResult>();
        }

        if (string.IsNullOrWhiteSpace(request.ETag))
        {
            return SiteBuilderOperationResult.VersionRequired(TemplateVersionRequiredError).As<ThemeTemplateDeleteResult>();
        }

        if (!SiteBuilderContentVersion.IsWellFormed(request.ETag.Trim()))
        {
            return SiteBuilderOperationResult.Invalid(SiteBuilderContentRules.VersionError).As<ThemeTemplateDeleteResult>();
        }

        try
        {
            var result = await themeTemplateService.DeleteAsync(request.StoreId, request.Key, request.ETag, cancellationToken);
            if (result.References.Count > 0)
            {
                return SiteBuilderOperationResult.Invalid(result,
                    $"Template '{request.Key}' is in use: change or remove the rules and pages that name it, then delete it.",
                    ThemeTemplateDeletion.DescribeListed(result.References));
            }

            return SiteBuilderOperationResult.Success(result);
        }
        catch (KeyNotFoundException)
        {
            return SiteBuilderOperationResult.NotFound().As<ThemeTemplateDeleteResult>();
        }
        catch (SiteBuilderContentConflictException ex)
        {
            return SiteBuilderOperationResult.Conflict(ex.Message).As<ThemeTemplateDeleteResult>();
        }
    }

    public virtual Task<SiteBuilderOperationResult<ThemeStatus>> GetStatusAsync(SiteBuilderOperationRequest request, ClaimsPrincipal user,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        return GetStatusInternalAsync(request, user, cancellationToken);
    }

    private async Task<SiteBuilderOperationResult<ThemeStatus>> GetStatusInternalAsync(SiteBuilderOperationRequest request, ClaimsPrincipal user,
        CancellationToken cancellationToken)
    {
        var storeRequest = new SiteBuilderStoreRequest { StoreId = request.StoreId };
        if (await CheckRequestAsync(storeRequest, request.BindingErrors, user, cancellationToken) is { } refused)
        {
            return refused.As<ThemeStatus>();
        }

        var status = request is ThemeStatusOperationRequest { IncludeDraftVersions: false }
            ? await themePublisher.GetStatusAsync(request.StoreId, includeDraftVersions: false, cancellationToken)
            : await themePublisher.GetStatusAsync(request.StoreId, cancellationToken);

        return SiteBuilderOperationResult.Success(status);
    }

    /// <summary>Store access first, so a user bound to another store cannot tell from a refused request which stores exist.</summary>
    protected virtual async Task<SiteBuilderOperationResult> CheckRequestAsync(SiteBuilderStoreRequest request, IList<string> bindingErrors,
        ClaimsPrincipal user, CancellationToken cancellationToken) =>
        await authorizationService.CheckStoreOperationAsync(user, request)
        ?? await storeRequestValidator.CheckOperationRequestAsync(request, bindingErrors, cancellationToken);

    /// <summary>Every draft goes live, at the version it has now; the publication itself reaches what the storefront serves even with none.</summary>
    protected virtual async Task<SiteBuilderChangePreview> CreatePublishPreviewAsync(string storeId, ThemePublicationPreview publication,
        CancellationToken cancellationToken)
    {
        var preview = AbstractTypeFactory<SiteBuilderChangePreview>.TryCreateInstance();
        preview.AffectsPublished = true;

        var historyKept = true;
        foreach (var draft in publication.Drafts)
        {
            var change = preview.AddObject(ThemeFile, draft.Path, draft.ETag);
            var isDesignFile = ThemeDesignFiles.IsDesignFile(SiteBuilderContentPaths.GetPathInTheme(draft.Path));
            if (draft.Deleted && isDesignFile)
            {
                // the design's sources go with it: its own files, which no page names
                change.AddField(Status, Published, Removed);
            }
            else if (draft.Deleted)
            {
                change.AddField(Status, Published, Removed);
                preview.Warnings.Add(ThemeStorage.IsBuiltInTemplate(ThemeTemplateMainSections.GetTemplateKey(SiteBuilderContentPaths.GetPathInTheme(draft.Path)))
                    ? $"{draft.Path}: the publication removes the theme's own template; the storefront's built-in one takes its place."
                    : $"{draft.Path}: the publication removes the template from the live site.");
            }
            else
            {
                change.AddField(Status, Draft, Published);
                // the history keeps no design files, so it has no author of them
                if (historyKept && !isDesignFile)
                {
                    historyKept = await AddAuthorAsync(storeId, change, preview, cancellationToken);
                }
            }
        }

        if (!historyKept)
        {
            preview.Warnings.Add(NoHistoryWarning);
        }

        foreach (var warning in publication.Warnings)
        {
            preview.Warnings.Add(warning);
        }

        return preview;
    }

    /// <summary>
    /// The author of a draft is that of the last version of the file in the history, when that version is a save: a draft holds what was saved
    /// last, while a published version means the draft was written without the history hearing of it.
    /// </summary>
    /// <returns><c>false</c> when the store keeps no history.</returns>
    protected virtual async Task<bool> AddAuthorAsync(string storeId, SiteBuilderObjectChange change, SiteBuilderChangePreview preview,
        CancellationToken cancellationToken)
    {
        var versions = await contentHistory.ListAsync(storeId, [HistoryItem.ForThemeFile(change.ObjectId)], cursor: null, take: 1, cancellationToken);
        if (versions.Status != ContentHistoryStatus.Enabled)
        {
            return false;
        }

        if (versions.Versions.FirstOrDefault() is { Published: false, Author: { } author } version)
        {
            change.ChangedBy = author;
            change.ChangedDate = version.Date;
        }
        else
        {
            preview.Warnings.Add($"The history records no author of the draft of {change.ObjectId}.");
        }

        return true;
    }
}
