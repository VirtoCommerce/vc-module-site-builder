using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Logging;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using VirtoCommerce.MCP.Core;
using VirtoCommerce.MCP.Core.Attributes;
using VirtoCommerce.Platform.Core.Common;
using VirtoCommerce.SiteBuilder.Core.Models;
using VirtoCommerce.SiteBuilder.Core.Services;
using VirtoCommerce.SiteBuilder.Core.Theme;
using VirtoCommerce.SiteBuilder.Data.Theme;
using VirtoCommerce.SiteBuilder.MCP.Extensions;
using VirtoCommerce.SiteBuilder.MCP.Services;
using VirtoCommerce.StoreModule.Core.Services;
using static VirtoCommerce.SiteBuilder.Core.ModuleConstants;
using static VirtoCommerce.SiteBuilder.Core.ModuleConstants.Security.Permissions;

namespace VirtoCommerce.SiteBuilder.MCP.Tools;

[SuppressMessage("Major Code Smell", "S107:Methods should not have too many parameters",
    Justification = "The services come from dependency injection; a parameter object would only hide them and change the constructor that subclasses call.")]
[McpServerToolType]
[McpScope(McpScopes.Admin)]
public class DraftTools(
    IAuthorizationService authorizationService,
    IGroupedPageService groupedPageService,
    IGroupedPageOperationService groupedPageOperationService,
    IDesignerOperationService designerOperationService,
    IThemeOperationService themeOperationService,
    ISiteBuilderContentQueryService contentQueryService,
    IContentPermissionService contentPermissionService,
    IFilePageOperationService filePageOperationService,
    SectionTypePages sectionTypePages,
    IStoreService storeService,
    ILogger<DraftTools> logger)
{
    public const string PageKind = "page";
    public const string ThemeFileKind = "theme_file";

    [SuppressMessage("Major Code Smell", "S107:Methods should not have too many parameters",
        Justification = "Each parameter is an argument of the MCP tool's input schema.")]
    [McpServerTool(Name = "discard_draft", ReadOnly = false, Destructive = true, Idempotent = false)]
    [McpPermission(Read)]
    [Authorize(Update)]
    [McpRequiresConfirmation(Fallback = McpConfirmationFallback.Refuse)]
    [Description("Discard the draft of a page or of a theme file: its unpublished changes are deleted and it is its " +
        "published version again. A page never published has nothing to go back to and is refused; a theme file never published " +
        "is deleted, and a custom section type never published is removed. A page is a " +
        "database page by its id, or a page stored as a file by its path ('pages/about.page') with store_id; in git, its " +
        "draft is your own draft branch of the page. A theme file is a " +
        "template, the template rules, the header, the footer, the brand, a palette or a custom section type, named by its path as search_templates " +
        "and list_versions name it; discarding it needs builder:templates for templates and rules, builder:theme for the others. " +
        "First call it with dryRun: it shows the changes the discard undoes and answers expected_versions. Then call it without " +
        "dryRun and with those expected_versions unchanged: a draft saved again in between is not discarded, and a call without " +
        "them is refused. The user confirms the call in the chat; a client that cannot ask refuses it, and the user discards the " +
        "draft in the designer instead. The confirmation names only the call's arguments, so show the user the dry run's warnings before the call: " +
        "for a theme file never published they say that it is deleted for good, for a custom section type never published, by its " +
        "name, also which pages place it. " +
        "Returns the changes the discard undoes.")]
    public async Task<SiteBuilderChange> DiscardDraft(
        RequestContext<CallToolRequestParams> context,
        [Description("What to discard the draft of: 'page' or 'theme_file'.")] string kind,
        [Description("page: id of a Landing Page or of a language version (search_site_pages), or the path of a page stored as a file.")] string page_id = null,
        [Description("theme_file, or a page stored as a file: the store of the theme or of the page.")] string store_id = null,
        [Description("theme_file: the file with the theme folder, for example 'default/templates/product.bicycles.json', 'default/config/palette.json' or " +
            "'default/custom-sections/custom-stats.json'.")] string theme_file = null,
        [Description(ReviewedVersions.Description)] Dictionary<string, string> expected_versions = null,
        [Description("true to return what the discard would undo, without discarding.")] bool dryRun = false,
        CancellationToken cancellationToken = default)
    {
        if (kind == ThemeFileKind)
        {
            return await DiscardThemeFileAsync(context, store_id, theme_file, expected_versions, dryRun, cancellationToken);
        }

        if (kind != PageKind)
        {
            throw new McpException($"kind must be '{PageKind}' or '{ThemeFileKind}'.");
        }

        if (PageLookup.IsFilePagePath(page_id))
        {
            return await DiscardFilePageAsync(context, store_id, page_id, expected_versions, dryRun, cancellationToken);
        }

        var group = await groupedPageService.LoadPageAsync(authorizationService, context.User, page_id);
        var change = new SiteBuilderChange
        {
            Action = "discard_draft",
            ObjectType = ChangePreview.Page,
            ObjectId = group.Id,
            ObjectName = group.Name,
            PageId = group.Id,
            MultilanguagePageId = group.MultilanguagePageId,
        };

        await SiteBuilderChanges.RunAsync(change,
            isDryRun => groupedPageOperationService.DiscardDraftAsync(new GroupedPageDiscardOperationRequest
            {
                GroupId = group.Id,
                SaveId = Guid.NewGuid().ToString("N"),
                ExpectedDraftVersion = isDryRun ? null : ReviewedVersions.Of(change, group.Id),
                DryRun = isDryRun,
                ReportImpact = true,
            }, context.User, cancellationToken),
            x => EnsureDiscarded(x, change, group),
            dryRun,
            checkAsync: x => PinAsync(change, x.Preview?.Objects.Select(item => Version(item.ObjectId, item.ETag)), expected_versions, dryRun));

        return change;
    }

    private async Task<SiteBuilderChange> DiscardThemeFileAsync(RequestContext<CallToolRequestParams> context, string storeId, string themeFile,
        IDictionary<string, string> expectedVersions, bool dryRun, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(storeId) || string.IsNullOrWhiteSpace(themeFile))
        {
            throw new McpException("Pass store_id and theme_file, the file with the theme folder such as 'default/config/palette.json'.");
        }

        await authorizationService.EnsureStoreAllowedAsync(context.User, storeId);

        var path = themeFile.Trim().TrimStart('/');
        var permission = contentPermissionService.GetThemeFileEditPermission(path);
        var forbidden = $"You may not discard '{path}': it needs builder:update and {permission}, and builder:read in store '{storeId}'.";
        var check = await designerOperationService.DiscardAsync(ThemeFileDiscard(storeId, path, isDryRun: true, versions: null), context.User, cancellationToken);
        SiteBuilderChanges.EnsureSucceeded(check, $"'{path}'", forbidden);

        var pathInTheme = ThemeFileEdits.GetPathInTheme(path);
        var status = await themeOperationService.GetStatusAsync(new ThemeStatusOperationRequest { StoreId = storeId, IncludeDraftVersions = false }, context.User, cancellationToken);
        SiteBuilderChanges.EnsureSucceeded(status, $"The theme of store '{storeId}'", $"Your builder:read permission does not cover store '{storeId}'.");

        EnsureHasDraft(status.Value, path, pathInTheme);
        if (check.Preview?.Objects.Any(x => x.ObjectType == ChangePreview.ThemeFile) != true)
        {
            throw new McpException($"'{path}' was never published, so its draft is all there is and is not discarded. Change it with the design tools instead.");
        }

        var neverPublished = IsOnlyCopy(check.Preview);
        var change = new SiteBuilderChange
        {
            Action = "discard_draft",
            ObjectType = ChangePreview.ThemeFile,
            ObjectId = path,
            ObjectName = path,
            DryRun = true,
        };

        await DescribeThemeFileDiscardAsync(change, context.User, storeId, path, neverPublished, cancellationToken);
        await PinAsync(change, check.Preview?.Objects.Where(x => x.ObjectType == ChangePreview.ThemeFile).Select(x => Version(x.ObjectId, x.ETag)),
            expectedVersions, dryRun);
        if (dryRun)
        {
            return change;
        }

        var result = await designerOperationService.DiscardAsync(ThemeFileDiscard(storeId, path, isDryRun: false, change.ExpectedVersions), context.User,
            cancellationToken);
        EnsureNotChanged(result, change);
        SiteBuilderChanges.EnsureSucceeded(result, $"'{path}'", forbidden);

        change.DryRun = false;
        return change;
    }

    private async Task DescribeThemeFileDiscardAsync(SiteBuilderChange change, ClaimsPrincipal user, string storeId, string path, bool neverPublished,
        CancellationToken cancellationToken)
    {
        var newType = neverPublished ? ThemeCustomSections.GetCustomSectionType(ThemeFileEdits.GetPathInTheme(path)) : null;
        if (newType != null)
        {
            change.AddChange("section type", newType, "removed for good: it was never published, so its draft is its only copy and cannot be restored");
            change.AddWarning(await DescribeLostTypeAsync(user, storeId, path, newType, cancellationToken));
            change.AddWarning($"A page that places it shows nothing in its place, and get_publish_readiness names such a page; a template draft that " +
                $"places it blocks publish_theme until the section is removed, as the theme no longer has {newType}.");
            return;
        }

        var draft = await ThemeFiles.ReadAsync(designerOperationService, user, storeId, path, cancellationToken);
        var live = await ThemeFiles.ReadLiveAsync(contentQueryService, user, storeId, path, cancellationToken);
        var changes = ThemeFileEdits.Compare(path, draft.Content, live);
        foreach (var item in changes)
        {
            change.AddChange(item.Field, item.From, item.To);
        }

        if (changes.Count == 0)
        {
            change.AddChange("draft", "saved draft", neverPublished ? "deleted" : "published version");
        }

        if (neverPublished)
        {
            change.AddWarning($"'{path}' was never published, so its draft is its only copy: the discard deletes the file for good.");
        }
    }

    private static void EnsureHasDraft(ThemeStatus status, string path, string pathInTheme)
    {
        if (!status.Drafts.Contains(pathInTheme, StringComparer.OrdinalIgnoreCase))
        {
            // a design's drafts are its own tools' to change
            var drafts = status.Drafts.Where(x => !ThemeDesignFiles.IsDesignFile(x)).ToList();
            var designs = drafts.Count < status.Drafts.Count ? " The theme's designs have drafts too: reset_theme_design discards those of a design." : null;
            throw new McpException($"'{path}' has no unpublished changes, so there is nothing to discard. The files with drafts: " +
                $"{(drafts.Count == 0 ? "none" : string.Join(", ", drafts))}.{designs}");
        }
    }

    private async Task<string> DescribeLostTypeAsync(ClaimsPrincipal user, string storeId, string path, string type, CancellationToken cancellationToken)
    {
        var draft = await ThemeFiles.ReadAsync(designerOperationService, user, storeId, path, cancellationToken);
        var language = (await storeService.GetNoCloneAsync(storeId))?.DefaultLanguage;
        var name = ReadName(draft.Content, language) ?? type;
        var pages = await sectionTypePages.DescribePublishedAndDraftsAsync(user, storeId, type, cancellationToken);

        return $"Section type '{CustomSectionText.Quote(name)}' ({type}) is deleted for good: an AI agent created it for this store, it was never " +
            $"published, and its draft is its only copy, so it cannot be restored. {pages}";
    }

    private static string ReadName(string content, string language)
    {
        try
        {
            return string.IsNullOrWhiteSpace(content)
                ? null
                : ThemeCustomSections.GetName((ThemeJson.Parse(content) as JObject)?[ThemeCustomSections.NameKey], language);
        }
        catch (JsonReaderException)
        {
            return null;
        }
    }

    private static DesignerDiscardOperationRequest ThemeFileDiscard(string storeId, string path, bool isDryRun, IDictionary<string, string> versions) => new()
    {
        StoreId = storeId,
        Changes = new DesignerDiscardRequest { ThemeFiles = [path] },
        SaveId = Guid.NewGuid().ToString("N"),
        ExpectedThemeFileVersions = versions == null ? null : new Dictionary<string, string>(versions),
        DryRun = isDryRun,
    };

    private async Task<SiteBuilderChange> DiscardFilePageAsync(RequestContext<CallToolRequestParams> context, string storeId, string pageId,
        IDictionary<string, string> expectedVersions, bool dryRun, CancellationToken cancellationToken)
    {
        var page = await FilePages.LoadAsync(authorizationService, context.User, storeId, pageId);
        var change = new SiteBuilderChange
        {
            Action = "discard_draft",
            ObjectType = ChangePreview.FilePage,
            ObjectId = page.Path,
            ObjectName = page.PageId,
            PageId = page.PageId,
        };

        FileDraftDiscardOperationRequest BlobRequest(bool isDryRun) => new()
        {
            StoreId = page.StoreId,
            ContentType = page.ContentType,
            Path = page.Path,
            SaveId = Guid.NewGuid().ToString("N"),
            ExpectedDraftVersion = isDryRun ? null : ReviewedVersions.Of(change, page.PageId),
            DryRun = isDryRun,
            ReportImpact = true,
        };

        var blob = await FilePages.RunAsync(logger, () => filePageOperationService.DiscardDraftAsync(BlobRequest(true), context.User, cancellationToken));
        if (blob.Status == SiteBuilderOperationStatus.Invalid && blob.Value?.KeptInGit == true)
        {
            await SiteBuilderChanges.RunAsync(change,
                isDryRun => FilePages.RunAsync(logger, () => filePageOperationService.DiscardGitDraftAsync(new FilePageDraftOperationRequest
                {
                    StoreId = page.StoreId,
                    ContentType = page.ContentType,
                    Path = page.Path,
                    ExpectedDraftHead = isDryRun ? null : ReviewedVersions.Of(change, page.PageId),
                    DryRun = isDryRun,
                    ReportImpact = true,
                }, context.User, cancellationToken)),
                x => EnsureFileDiscarded(x, change, page, onlyCopy: IsOnlyCopy(x.Preview)),
                dryRun,
                includeWarnings: true,
                checkAsync: x => PinAsync(change, x.Preview?.Objects.Select(item => Version(page.PageId, item.DraftHead)), expectedVersions, dryRun));

            return change;
        }

        await SiteBuilderChanges.RunAsync(change,
            isDryRun => isDryRun
                ? Task.FromResult(blob)
                : FilePages.RunAsync(logger, () => filePageOperationService.DiscardDraftAsync(BlobRequest(isDryRun: false), context.User, cancellationToken)),
            x => EnsureFileDiscarded(x, change, page, onlyCopy: x is SiteBuilderOperationResult<FileDraftDiscard> { Status: SiteBuilderOperationStatus.Invalid, Value.Status: DraftDiscardStatus.OnlyCopy }),
            dryRun,
            checkAsync: x => PinAsync(change, x.Preview?.Objects.Select(item => Version(page.PageId, item.ETag)), expectedVersions, dryRun));

        return change;
    }

    // The discard leaves no content: the draft is all there is, of a page only a draft branch holds or of a theme file never published.
    private static bool IsOnlyCopy(SiteBuilderChangePreview preview) =>
        preview?.Objects.Any(x => x.Fields.Any(field => field.Name == ChangePreview.Content && field.To == null)) == true;

    private static Task PinAsync(SiteBuilderChange change, IEnumerable<KeyValuePair<string, string>> versions, IDictionary<string, string> expectedVersions,
        bool dryRun)
    {
        ReviewedVersions.Pin(change, versions ?? [], expectedVersions, dryRun);
        return Task.CompletedTask;
    }

    private static KeyValuePair<string, string> Version(string key, string version) => new(key, version);

    private static void EnsureNotChanged(SiteBuilderOperationResult result, SiteBuilderChange change)
    {
        if (result.Status == SiteBuilderOperationStatus.Conflict)
        {
            throw ReviewedVersions.Changed(change);
        }
    }

    private static void EnsureFileDiscarded(SiteBuilderOperationResult result, SiteBuilderChange change, FilePage page, bool onlyCopy)
    {
        if (onlyCopy)
        {
            throw new McpException($"Page '{page.PageId}' was never published, so its draft is all there is and is not discarded. Edit it with edit_page_draft instead.");
        }

        if (result.Succeeded && result.Preview?.Objects.Count == 0)
        {
            throw new McpException($"Page '{page.PageId}' has no unpublished changes of yours, so there is nothing to discard.");
        }

        EnsureNotChanged(result, change);
        FilePages.EnsureSucceeded(result, page, "discard the draft of");
    }

    private static void EnsureDiscarded(SiteBuilderOperationResult result, SiteBuilderChange change, GroupedSiteBuilderPage group)
    {
        if (result.Status == SiteBuilderOperationStatus.Invalid && group.Pages.All(x => x.Status != PageStatuses.Published))
        {
            throw new McpException($"Page '{group.Id}' was never published, so its draft is all there is and is not discarded. Edit it with edit_page_draft instead.");
        }

        EnsureNotChanged(result, change);
        SiteBuilderChanges.EnsureSucceeded(result, $"Page '{group.Id}'", PageLookup.ForbiddenPage(group));
    }
}
