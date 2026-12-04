using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authorization;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Newtonsoft.Json.Linq;
using VirtoCommerce.MCP.Core;
using VirtoCommerce.MCP.Core.Attributes;
using VirtoCommerce.MCP.Core.Models;
using VirtoCommerce.Platform.Core.Common;
using VirtoCommerce.SiteBuilder.Core.Models;
using VirtoCommerce.SiteBuilder.Core.Services;
using VirtoCommerce.SiteBuilder.MCP.Extensions;
using VirtoCommerce.SiteBuilder.MCP.Services;
using static VirtoCommerce.SiteBuilder.Core.ModuleConstants;
using static VirtoCommerce.SiteBuilder.Core.ModuleConstants.Security.Permissions;

namespace VirtoCommerce.SiteBuilder.MCP.Tools;

[McpServerToolType]
[McpScope(McpScopes.Admin)]
public class SharedComponentWriteTools(
    IAuthorizationService authorizationService,
    IGroupedPageService groupedPageService,
    IGroupedPageContentService pageContentService,
    ISiteBuilderSharedComponentService sharedComponentService,
    ISiteBuilderSharedComponentContentService sharedComponentContentService,
    ISiteBuilderSharedComponentOperationService sharedComponentOperationService,
    PageEditSourcesFactory editSourcesFactory)
{
    public const string OperationsArgument = "operations";
    private const int MaxOperations = 100;
    private const string ComponentKeyPrefix = "shared_component:";
    private const string PageKeyPrefix = "page:";

    [SuppressMessage("Major Code Smell", "S107:Methods should not have too many parameters",
        Justification = "Each parameter is an argument of the MCP tool's input schema.")]
    [McpServerTool(Name = "create_shared_component", ReadOnly = false, Destructive = false, Idempotent = false)]
    [McpPermission(Read, SharedComponentsRead)]
    [Authorize(SharedComponentsCreate)]
    [Description("Create a Shared Component in a store: sections kept once, to place on many pages. It starts on no page, so " +
        "nobody sees it until it is placed with edit_page_draft (place_shared_component). Its content is the sections you " +
        "pass, or sections copied from a page (source_page_id, optionally section_ids), or both: the copied ones first. " +
        "Returns the new component's id and its sections. Call it with dryRun first to show the user the content. To change " +
        "a component later, use change_shared_component.")]
    public async Task<SharedComponentChange> CreateSharedComponent(
        RequestContext<CallToolRequestParams> context,
        [Description("Store id.")] string store_id,
        [Description("Name of the component, as the designer lists it.")] string name,
        [Description("New sections, in order: each with its type (for example 'hero-banner') and settings.")] NewSection[] sections = null,
        [Description("A page to copy sections from (search_site_pages); you need builder:read in its store.")] string source_page_id = null,
        [Description("With source_page_id: ids of the sections to copy. Omit it to copy every section of the page.")] string[] section_ids = null,
        [Description("true to check the component and return its content, without creating it.")] bool dryRun = false,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(store_id) || string.IsNullOrWhiteSpace(name))
        {
            throw new McpException("Pass store_id and name: a Shared Component belongs to one store.");
        }

        var storeId = store_id.Trim();
        await authorizationService.EnsureStoreAllowedAsync(context.User, storeId, SharedComponentsRead);

        var operations = BuildCreateOperations(sections, source_page_id, section_ids);

        var editor = PageDocumentEditor.Read(null, PageDocumentKind.SharedComponent);
        await editor.ApplyAsync(operations, CreateSources(context.User, storeId), cancellationToken);
        var content = JObject.Parse(editor.Write());

        var change = new SharedComponentChange
        {
            Action = "create_shared_component",
            ObjectType = ChangePreview.SharedComponent,
            ObjectName = name.Trim(),
            StoreId = storeId,
        };

        SharedComponentCreateOperationRequest Request(bool isDryRun) => new()
        {
            StoreId = storeId,
            Name = name.Trim(),
            Content = content,
            DryRun = isDryRun,
        };
        var subject = $"A Shared Component of store '{storeId}'";

        var check = await sharedComponentOperationService.CreateAsync(Request(true), context.User, cancellationToken);
        EnsureSucceeded(check, subject, storeId, SharedComponentsCreate);
        change.DryRun = true;
        change.AddChanges(check.Preview);
        change.Sections = SectionRow.From(editor.Sections);
        ThemeFiles.AddNoCatalogWarning(change, editor, storeId);
        if (dryRun)
        {
            return change;
        }

        var result = await sharedComponentOperationService.CreateAsync(Request(false), context.User, cancellationToken);
        EnsureSucceeded(result, subject, storeId, SharedComponentsCreate);
        change.DryRun = false;
        change.ObjectId = result.Value?.Id;
        change.SharedComponentId = result.Value?.Id;
        change.AddWarning("The component stands on no page yet: place it with edit_page_draft (place_shared_component).");

        return change;
    }

    [McpServerTool(Name = "change_shared_component", ReadOnly = false, Destructive = true, Idempotent = false)]
    [McpPermission(Read, SharedComponentsRead)]
    [Authorize(SharedComponentsUpdate)]
    [McpRequiresApproval(Condition = nameof(NeedsApproval))]
    [Description("Change a Shared Component: its content with operations (the operations of edit_page_draft, on the component's " +
        "sections), or its name. The content shows at once on every page the component stands on, published ones too, so a " +
        "call with operations waits for a second person's approval, who sees the change and the pages it reaches. A new name " +
        "shows nowhere on the storefront, so a call with name only runs at once. Read the component first with " +
        "search_shared_components (shared_component_id) for its section ids. Call it with dryRun first: it shows the user the " +
        "change and the pages, and answers expected_versions (the version of the component's content, of every page " +
        "copy_sections_from copies from, and of the schemas and store language new sections and blocks are made from). Then call it with operations and those expected_versions unchanged: it waits for " +
        "approval, and is refused if any of them changed since. To change one page only, detach the " +
        "component there with edit_page_draft instead.")]
    public async Task<SharedComponentChange> ChangeSharedComponent(
        RequestContext<CallToolRequestParams> context,
        [Description("Id of the component (search_shared_components).")] string shared_component_id,
        [Description("A new name. Omit it to keep the name.")] string name = null,
        [Description("Changes of the content, applied in order: add_section, duplicate_section, move_section, hide_section, " +
            "show_section, remove_section, set_section_settings, add_block, duplicate_block, move_block, hide_block, show_block, " +
            "remove_block, set_page_settings and copy_sections_from, as in edit_page_draft. Passing them makes the call wait for approval.")] PageEditOperation[] operations = null,
        [Description("With operations: the expected_versions of the dry run, unchanged. Required without dryRun, so that the approved " +
            "change runs on exactly the content that was reviewed.")] Dictionary<string, string> expected_versions = null,
        [Description("true to return what would change and the pages the component stands on, without changing it.")] bool dryRun = false,
        CancellationToken cancellationToken = default)
    {
        ValidateChangeArguments(shared_component_id, name, operations);

        var component = await GetAllowedComponentAsync(context.User, shared_component_id);

        var change = new SharedComponentChange
        {
            Action = "change_shared_component",
            ObjectType = ChangePreview.SharedComponent,
            ObjectId = component.Id,
            ObjectName = component.Name,
            SharedComponentId = component.Id,
            StoreId = component.StoreId,
            DryRun = true,
        };
        var subject = $"Shared Component '{component.Id}'";

        // Both parts are checked before either is written, so a refused part writes nothing of the other.
        var content = operations == null
            ? null
            : await CheckContentAsync(context.User, component, operations, new ReviewedCall(expected_versions, dryRun), change, cancellationToken);

        var newName = name?.Trim();
        var rename = await CheckRenameAsync(change, component, newName, subject, context.User, cancellationToken);

        if (content == null && !rename)
        {
            change.AddWarning("The call changes nothing, so nothing was written.");
            return change;
        }

        if (dryRun)
        {
            return change;
        }

        await WriteChangeAsync(change, component, content, rename ? newName : null, subject, context.User, cancellationToken);

        change.DryRun = false;
        return change;
    }

    private static void ValidateChangeArguments(string sharedComponentId, string name, PageEditOperation[] operations)
    {
        if (string.IsNullOrWhiteSpace(sharedComponentId))
        {
            throw new McpException("Pass shared_component_id; search_shared_components finds it.");
        }

        if (name == null && operations == null)
        {
            throw new McpException("Pass operations to change the content, name to rename the component, or both.");
        }
    }

    private async Task<SiteBuilderSharedComponent> GetAllowedComponentAsync(ClaimsPrincipal user, string sharedComponentId)
    {
        var component = await sharedComponentService.GetByIdAsync(sharedComponentId.Trim())
            ?? throw new McpException($"Shared Component '{sharedComponentId}' was not found. Call search_shared_components to find its id.");
        if (!await authorizationService.IsAllowedAsync(user, component, SharedComponentsRead))
        {
            throw new McpForbiddenException($"Your {SharedComponentsRead} permission does not cover the store of Shared Component '{component.Id}'.");
        }

        return component;
    }

    private async Task<bool> CheckRenameAsync(SharedComponentChange change, SiteBuilderSharedComponent component, string newName, string subject,
        ClaimsPrincipal user, CancellationToken cancellationToken)
    {
        var rename = newName != null && !string.Equals(newName, component.Name, StringComparison.Ordinal);
        if (rename)
        {
            var check = await sharedComponentOperationService.UpdateAsync(RenameRequest(component, newName, isDryRun: true), user, cancellationToken);
            EnsureSucceeded(check, subject, component.StoreId, SharedComponentsUpdate);
            change.AddChanges(check.Preview);
        }
        else if (newName != null)
        {
            change.AddWarning($"The component is already named '{component.Name}'.");
        }

        return rename;
    }

    private async Task WriteChangeAsync(SharedComponentChange change, SiteBuilderSharedComponent component, JObject content, string newName, string subject,
        ClaimsPrincipal user, CancellationToken cancellationToken)
    {
        if (content != null)
        {
            ReviewedVersions.EnsureUnchanged(change, await ReadVersionsAsync(component, change, cancellationToken));
            var result = await sharedComponentOperationService.SaveContentAsync(
                ContentRequest(component, content, isDryRun: false, ReviewedVersions.Of(change, ComponentKeyPrefix + component.Id)), user, cancellationToken);
            if (result.Status == SiteBuilderOperationStatus.Conflict)
            {
                throw ReviewedVersions.Changed(change);
            }

            EnsureSucceeded(result, subject, component.StoreId, SharedComponentsUpdate);
            change.AffectsPublished = result.AffectsPublished;
        }

        if (newName != null)
        {
            var result = await sharedComponentOperationService.UpdateAsync(RenameRequest(component, newName, isDryRun: false), user, cancellationToken);
            EnsureSucceeded(result, subject, component.StoreId, SharedComponentsUpdate);
            change.ObjectName = newName;
        }
    }

    private static List<PageEditOperation> BuildCreateOperations(NewSection[] sections, string sourcePageId, string[] sectionIds)
    {
        var operations = new List<PageEditOperation>();
        if (!string.IsNullOrWhiteSpace(sourcePageId))
        {
            operations.Add(new PageEditOperation { Op = "copy_sections_from", SourcePageId = sourcePageId.Trim(), SectionIds = sectionIds });
        }
        else if (sectionIds?.Length > 0)
        {
            throw new McpException("section_ids go with source_page_id, the page to copy them from.");
        }

        if (sections?.Length > MaxOperations)
        {
            throw new McpException($"Pass at most {MaxOperations} operations in sections.");
        }

        operations.AddRange((sections ?? []).Select(x => x?.ToOperation() ?? throw new McpException("A section is empty.")));
        if (operations.Count == 0)
        {
            throw new McpException("Pass sections, source_page_id or both: a Shared Component starts with sections.");
        }

        return operations;
    }

    // A rename shows nowhere on the storefront, and a content call without expected versions is refused before writing.
    public static bool NeedsApproval(IReadOnlyDictionary<string, JsonElement> arguments) =>
        arguments != null &&
        arguments.TryGetValue(OperationsArgument, out var value) &&
        value.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined) &&
        ReviewedVersions.AreGiven(arguments);

    private async Task<JObject> CheckContentAsync(ClaimsPrincipal user, SiteBuilderSharedComponent component, PageEditOperation[] operations, ReviewedCall call,
        SharedComponentChange change, CancellationToken cancellationToken)
    {
        var (content, versions) = await EditContentAsync(user, component, operations, change, cancellationToken);
        if (content == null)
        {
            return null;
        }

        var check = await sharedComponentOperationService.SaveContentAsync(ContentRequest(component, content, isDryRun: true, expectedContentVersion: null), user,
            cancellationToken);
        EnsureSucceeded(check, $"Shared Component '{component.Id}'", component.StoreId, SharedComponentsUpdate);
        change.AddChanges(check.Preview);
        change.AffectsPublished = check.AffectsPublished;
        change.PlacedOnPages = check.Preview?.Objects.Where(x => x.ObjectType == ChangePreview.Page).Select(x => x.ObjectId).ToList() ?? [];
        foreach (var warning in check.Preview?.Warnings ?? [])
        {
            change.AddWarning(warning);
        }

        ReviewedVersions.Pin(change, versions, call.ExpectedVersions, call.DryRun);
        return content;
    }

    private sealed record ReviewedCall(IDictionary<string, string> ExpectedVersions, bool DryRun);

    private async Task<IList<KeyValuePair<string, string>>> ReadVersionsAsync(SiteBuilderSharedComponent component, SharedComponentChange change,
        CancellationToken cancellationToken)
    {
        var keys = change.ExpectedVersions.Keys;
        var versions = new List<KeyValuePair<string, string>>
        {
            new(ComponentKeyPrefix + component.Id, VersionOf(await sharedComponentContentService.TryLoadContentAsync(component, cancellationToken))),
        };

        // The content to write was made from the schemas and the language a moment ago, and they matched the review then.
        versions.AddRange(keys.Where(x => x is PageEditSources.SchemasKey or PageEditSources.StoreLanguageKey)
            .Select(x => new KeyValuePair<string, string>(x, ReviewedVersions.Of(change, x))));

        foreach (var pageId in keys.Where(x => x.StartsWith(PageKeyPrefix, StringComparison.OrdinalIgnoreCase)).Select(x => x[PageKeyPrefix.Length..]))
        {
            var group = await groupedPageService.GetByIdAsync(pageId);
            var version = group == null ? null : (await PageEditSources.LoadDraftAsync(pageContentService, group, cancellationToken)).ETag;
            versions.Add(new(PageKeyPrefix + pageId, version));
        }

        return versions;
    }

    // Component content has no stored version, so its hash stands in for one.
    private static string VersionOf(string content) => SiteBuilderContentVersion.CreateForFileContent(content);

    private async Task<(JObject Content, IList<KeyValuePair<string, string>> Versions)> EditContentAsync(ClaimsPrincipal user,
        SiteBuilderSharedComponent component, PageEditOperation[] operations, SharedComponentChange change, CancellationToken cancellationToken)
    {
        if (operations.Length == 0)
        {
            throw new McpException("Pass the operations that change the content, or omit operations to rename only.");
        }

        if (operations.Length > MaxOperations)
        {
            throw new McpException($"Pass at most {MaxOperations} operations in one call.");
        }

        var current = await sharedComponentContentService.TryLoadContentAsync(component, cancellationToken);
        var editor = PageDocumentEditor.Read(current, PageDocumentKind.SharedComponent)
            ?? throw new McpException($"The content of Shared Component '{component.Id}' is not a page document, so it cannot be edited here. Open it in the designer.");
        var before = PageDocumentEditor.Read(current, PageDocumentKind.SharedComponent);

        var sources = CreateSources(user, component.StoreId);
        await editor.ApplyAsync(operations, sources, cancellationToken);
        change.Sections = SectionRow.From(editor.Sections);
        if (PageDocumentChanges.Compare(before, editor).Count == 0)
        {
            change.AddWarning("The operations change nothing in the content.");
            return (null, []);
        }

        ThemeFiles.AddNoCatalogWarning(change, editor, component.StoreId);

        var versions = new List<KeyValuePair<string, string>> { new(ComponentKeyPrefix + component.Id, VersionOf(current)) };
        versions.AddRange(sources.PageVersions.Select(x => new KeyValuePair<string, string>(PageKeyPrefix + x.Key, x.Value)));
        // New sections and blocks are made from the theme's schemas and the store's language, so a change to them changes what the approval writes.
        versions.AddRange(sources.InputVersions);

        return (JObject.Parse(editor.Write()), versions);
    }

    private PageEditSources CreateSources(ClaimsPrincipal user, string storeId) => editSourcesFactory.Create(user, storeId);

    private static SharedComponentContentSaveOperationRequest ContentRequest(SiteBuilderSharedComponent component, JObject content, bool isDryRun,
        string expectedContentVersion) =>
        new() { Id = component.Id, Content = content, DryRun = isDryRun, ReportImpact = true, ExpectedContentVersion = expectedContentVersion };

    private static SharedComponentUpdateOperationRequest RenameRequest(SiteBuilderSharedComponent component, string name, bool isDryRun) =>
        new() { Id = component.Id, Name = name, DryRun = isDryRun, ReportImpact = true };

    private static void EnsureSucceeded(SiteBuilderOperationResult result, string subject, string storeId, string permission)
    {
        switch (result.Status)
        {
            case SiteBuilderOperationStatus.Succeeded:
                return;
            case SiteBuilderOperationStatus.Forbidden:
                throw new McpForbiddenException($"You may not change {subject}: it needs {permission}, and builder:shared-components:read in store '{storeId}'.");
            case SiteBuilderOperationStatus.NotFound:
                throw new McpException($"{subject} was not found, or was deleted meanwhile. Call search_shared_components to find it.");
            default:
                var details = result.Errors?.Count > 1 ? $" {string.Join(" ", result.Errors)}" : string.Empty;
                throw new McpException($"{subject} was not changed: {result.Error}{details}");
        }
    }
}

public sealed class NewSection
{
    [JsonPropertyName("type")]
    [Description("Section type, for example 'hero-banner'. Use the types the store's pages already use.")]
    public string Type { get; set; }

    [JsonPropertyName("settings")]
    [Description("Values of the section's settings, as in add_section of edit_page_draft.")]
    public Dictionary<string, JsonNode> Settings { get; set; }

    [JsonPropertyName("language")]
    [Description("For settings that hold a text per language: the language the values are in.")]
    public string Language { get; set; }

    public PageEditOperation ToOperation() => new() { Op = "add_section", Type = Type, Settings = Settings, Language = Language };
}

public sealed class SharedComponentChange : McpChangePreview, IReviewedChange
{
    [JsonPropertyName("shared_component_id")]
    public string SharedComponentId { get; set; }

    [JsonPropertyName("store_id")]
    public string StoreId { get; set; }

    [JsonPropertyName("affects_published")]
    public bool AffectsPublished { get; set; }

    [JsonPropertyName("placed_on_pages")]
    public IList<string> PlacedOnPages { get; set; }

    [JsonPropertyName("sections")]
    public IList<SectionRow> Sections { get; set; }

    [JsonPropertyName("expected_versions")]
    public IDictionary<string, string> ExpectedVersions { get; set; }
}
