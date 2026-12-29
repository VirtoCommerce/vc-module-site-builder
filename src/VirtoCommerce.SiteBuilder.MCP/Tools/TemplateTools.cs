using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Security.Claims;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Authorization;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Newtonsoft.Json.Linq;
using VirtoCommerce.MCP.Core;
using VirtoCommerce.MCP.Core.Attributes;
using VirtoCommerce.MCP.Core.Extensions;
using VirtoCommerce.MCP.Core.Models;
using VirtoCommerce.MCP.Core.Services;
using VirtoCommerce.SiteBuilder.Core.Models;
using VirtoCommerce.SiteBuilder.Core.Services;
using VirtoCommerce.SiteBuilder.Core.Theme;
using VirtoCommerce.SiteBuilder.Data.Services;
using VirtoCommerce.SiteBuilder.Data.Theme;
using VirtoCommerce.SiteBuilder.MCP.Extensions;
using VirtoCommerce.SiteBuilder.MCP.Services;
using static VirtoCommerce.SiteBuilder.Core.ModuleConstants.Security.Permissions;
using static VirtoCommerce.SiteBuilder.Data.Services.SiteBuilderPageItems;

namespace VirtoCommerce.SiteBuilder.MCP.Tools;

[SuppressMessage("Major Code Smell", "S107:Methods should not have too many parameters",
    Justification = "The services come from dependency injection; a parameter object would only hide them and change the constructor that subclasses call.")]
[McpServerToolType]
[McpScope(McpScopes.Admin)]
public class TemplateTools(
    IAuthorizationService authorizationService,
    ISiteBuilderContentQueryService contentQueryService,
    IDesignerOperationService designerOperationService,
    IThemeOperationService themeOperationService,
    ISiteBuilderSectionScanner sectionScanner,
    IThemeStorageFactory themeStorageFactory,
    ISchemaCatalogService schemaCatalogService,
    PageEditSourcesFactory editSourcesFactory,
    IThemeTemplateService themeTemplateService)
{
    private const int MaxOperations = 100;

    private static readonly string[] Layouts = ["full", "minimal", "blank"];

    [SuppressMessage("Major Code Smell", "S107:Methods should not have too many parameters",
        Justification = "Each parameter is an argument of the MCP tool's input schema.")]
    [McpServerTool(Name = "search_templates", ReadOnly = true, Destructive = false, Idempotent = true)]
    [McpPermission(Read)]
    [Description("List the templates of a store's theme: key, page type (product, category, page), whether it is the type's " +
        "default or an alternate one, whether it is published, whether it has an unpublished draft, whether the draft deletes it " +
        "(deleted: the live site keeps it until publish_theme, and discard_draft brings it back), and the template rules that " +
        "give it pages. The answer also lists every rule in the order the storefront tries them, with rules_version_token for " +
        "edit_template_rules. Pass section_type to find the templates that use a section. Pass template_key to read one " +
        "template: its settings (layout), its sections with their ids and settings, and the version_token edit_template needs. " +
        "For pages use search_site_pages; for which template a page gets, get_preview.")]
    public async Task<TemplateSearch> SearchTemplates(
        RequestContext<CallToolRequestParams> context,
        IMcpPageSizeResolver pageSizeResolver,
        [Description("Store id.")] string store_id,
        [Description("Read one template, for example 'product' or 'product.bicycles'.")] string template_key = null,
        [Description("Only templates of this page type: product, category or page.")] string page_type = null,
        [Description("Only templates that hold a section of this type, for example 'product-reviews'.")] string section_type = null,
        [Description("With template_key or section_type: 'draft' (default) for the templates as the designer edits them, " +
            "'published' for what customers see.")] string version = null,
        [Description("Rows to skip, from 0. Use next_skip of the previous page.")] int? skip = null,
        [Description("Rows to return. Omit it for the default page size.")] int? take = null,
        CancellationToken cancellationToken = default)
    {
        await EnsureStoreAsync(context.User, store_id);
        var published = SitePageFilters.ParseVersion(version);
        var type = ParsePageType(page_type);

        var templates = await ThemeTemplates.ListAsync(contentQueryService, context.User, store_id, cancellationToken);
        var (rules, rulesFile) = await ThemeTemplates.ReadRulesAsync(designerOperationService, themeStorageFactory, context.User, store_id, cancellationToken);
        var status = await themeOperationService.GetStatusAsync(new ThemeStatusOperationRequest { StoreId = store_id, IncludeDraftVersions = false }, context.User, cancellationToken);
        var rows = templates
            .Where(x => type == null || x.Type == type)
            .Select(x => TemplateRow.From(x, rules))
            .ToList();

        var answer = new TemplateSearch
        {
            StoreId = store_id,
            Rules = TemplateRuleRow.From(rules),
            RulesVersionToken = rulesFile.ETag,
            RulesHaveDraft = status.Value?.Drafts.Contains(ThemeStorage.TemplateRulesFile, StringComparer.OrdinalIgnoreCase) == true,
        };
        if (rules.Unreadable > 0)
        {
            answer.Notes.Add($"The rules file holds {rules.Unreadable} rule(s) the storefront cannot read; they are left out here and dropped by the next rules edit.");
        }

        if (!string.IsNullOrWhiteSpace(template_key))
        {
            var key = template_key.Trim();
            var row = rows.FirstOrDefault(x => x.Key == key)
                ?? throw new McpException($"The theme of store '{store_id}' has no template '{key}'. Call search_templates without template_key for its templates.");
            answer.Template = await ReadTemplateAsync(context.User, store_id, row, published, cancellationToken);
            rows = [row];
        }

        if (!string.IsNullOrWhiteSpace(section_type))
        {
            var scan = await sectionScanner.ScanTemplatesAsync(new SiteBuilderTemplateSectionScanCriteria
            {
                StoreId = store_id,
                Published = published,
                SectionType = section_type.Trim(),
            }, cancellationToken);

            var matches = scan.Templates.ToDictionary(x => x.Key, StringComparer.Ordinal);
            rows = rows.Where(x => matches.ContainsKey(x.Key)).ToList();
            foreach (var row in rows)
            {
                row.Sections = matches[row.Key].Sections.Select(SectionMatchRow.From).ToList();
            }

            answer.Notes.Add($"Every one of the theme's {scan.TemplateCount} templates was read ({(published ? "published" : "drafts, else published")}).");
            answer.UnreadTemplateKeys = scan.UnreadTemplateKeys;
        }

        var paging = await pageSizeResolver.GetPagingAsync(skip, take);
        var page = McpPage<TemplateRow>.FromList(rows, paging);
        answer.Items = page.Items;
        answer.TotalCount = page.TotalCount;
        answer.Skip = page.Skip;
        answer.Take = page.Take;
        answer.NextSkip = page.NextSkip;

        return answer;
    }

    [SuppressMessage("Major Code Smell", "S107:Methods should not have too many parameters",
        Justification = "Each parameter is an argument of the MCP tool's input schema.")]
    [McpServerTool(Name = "edit_template", ReadOnly = false, Destructive = true, Idempotent = false)]
    [McpPermission(Read)]
    [Authorize(Update)]
    [Authorize(Templates)]
    [Description("Edit the draft of a template of a store's theme, or create a template as a copy of another one. Sections and " +
        "blocks are edited with the operations of edit_page_draft (add, duplicate, move, hide, show, remove, set settings); " +
        "layout sets what surrounds the pages of a page template. Read the template first with search_templates (template_key) " +
        "and pass its version_token. To create an alternate template, pass a new key such as 'product.bicycles' and copy_of, the " +
        "template to start from; then give it pages with edit_template_rules. The template's main section (product-info, " +
        "category-listing, page-content) cannot be removed or hidden. Customers see the change only when the theme is published " +
        "(publish_theme). Returns the changes section by section, the new version token and the sections. Call it with dryRun " +
        "first to show the change: the answer lists the errors that refuse the edit, such as a section of a custom section type the " +
        "theme does not hold (create it with create_section_type first; one the theme holds as a draft is published with the " +
        "template), the warnings and the changes.")]
    public async Task<ThemeFileChange> EditTemplate(
        RequestContext<CallToolRequestParams> context,
        [Description("Store id.")] string store_id,
        [Description("The template, for example 'product' or 'product.bicycles'. A key the theme does not have creates the template: from copy_of, or, for a default template such as 'product', from the storefront's built-in one.")] string template_key,
        [Description("version_token of the template as search_templates (template_key) returned it. Not used when the template is created.")] string version_token = null,
        [Description("When the template is created: the template of the same page type to copy, for example 'product'.")] string copy_of = null,
        [Description("The changes of sections and blocks, applied in order, as in edit_page_draft. set_page_settings sets the template's settings.")] PageEditOperation[] operations = null,
        [Description("Page templates only: 'full' (the site's header and footer), 'minimal' (the logo only) or 'blank' (nothing around the page).")] string layout = null,
        [Description("true to check the edit and return its errors, its warnings and what it would change, without saving it.")] bool dryRun = false,
        CancellationToken cancellationToken = default)
    {
        await EnsureStoreAsync(context.User, store_id);
        var key = template_key?.Trim();
        var type = TemplateRulesDocument.PageTypeOf(key);
        ValidateEdit(key, type, operations, layout);

        var templates = await ThemeTemplates.ListAsync(contentQueryService, context.User, store_id, cancellationToken);
        var path = await ThemeFiles.GetPathAsync(themeStorageFactory, store_id, ThemeFiles.GetTemplateFile(key));
        var current = await ThemeFiles.ReadAsync(designerOperationService, context.User, store_id, path, cancellationToken);
        // a template the draft deletes is created again, from copy_of
        var exists = templates.Any(x => x.Key == key && !x.Deleted);
        var created = !exists;

        var editor = exists
            ? ReadExisting(key, current, version_token, copy_of)
            : await CreateAsync(context.User, store_id, key, type, templates, copy_of, cancellationToken);

        await ApplyEditsAsync(editor, operations, layout, created, context.User, store_id, cancellationToken);

        var change = new ThemeFileChange
        {
            Action = created ? "create_template" : "edit_template",
            ObjectType = "template",
            ObjectId = path,
            ObjectName = $"Template '{key}'",
            StoreId = store_id,
        };

        var catalogHash = await ThemeFiles.RequireCatalogHashAsync(schemaCatalogService, store_id, cancellationToken);
        await ThemeFileEdits.SaveAsync(change, designerOperationService, context.User,
            new ThemeFileSaveTarget(store_id, catalogHash, dryRun, Templates, $"Read it again with search_templates (template_key '{key}') and repeat the edit on that version."),
            [new ThemeFileEdit(path, current, editor.Write())], cancellationToken);

        change.Sections = SectionRow.From(editor.Sections);
        if (created && !ThemeStorage.BuiltInTemplates.Contains(key))
        {
            change.AddWarning($"Template '{key}' gets pages only through a template rule: add one with edit_template_rules (template '{key}').");
        }

        return change;
    }

    [McpServerTool(Name = "delete_template", ReadOnly = false, Destructive = true, Idempotent = false)]
    [McpPermission(Read)]
    [Authorize(Update)]
    [Authorize(Templates)]
    [McpRequiresConfirmation("Delete template {template_key} from the theme draft of store {store_id}?", Fallback = McpConfirmationFallback.Refuse)]
    [Description("Delete an alternate template, such as 'product.bicycles', from a store's theme draft. The live site keeps it " +
        "until the theme is published (publish_theme), and until then discard_draft (theme_file, the template's path) brings back its " +
        "published version; its unpublished changes are lost. " +
        "A template never published has no other copy, so its deletion cannot be undone. product, category and page cannot be " +
        "deleted. A template that a template rule or a page names is not deleted: the dry run lists them in errors; give those rules " +
        "(edit_template_rules) and pages (edit_page_draft, set_page_settings template; a published page then publish_page) another " +
        "template first. product.b2c is deleted whatever names it: the storefront has a product.b2c of its own. Call it with " +
        "dryRun first, show the user its warnings (the confirmation names only the call's arguments), and delete with the " +
        "version_token it returns. The user confirms the deletion in the chat; a client that cannot ask refuses it, and the " +
        "user deletes the template in the designer instead. Returns the deletion, with the template's path.")]
    public async Task<ThemeFileChange> DeleteTemplate(
        RequestContext<CallToolRequestParams> context,
        [Description("Store id.")] string store_id,
        [Description("The template to delete, for example 'product.bicycles'.")] string template_key,
        [Description("version_token of the template as delete_template with dryRun or search_templates (template_key) returned it; a call without it is refused, and a template changed since is not deleted.")] string version_token = null,
        [Description("true to check the deletion and return what refuses it and what it deletes, without deleting.")] bool dryRun = false,
        CancellationToken cancellationToken = default)
    {
        await EnsureStoreAsync(context.User, store_id);
        var key = template_key?.Trim();
        ValidateDeletion(key);

        var templates = await ThemeTemplates.ListAsync(contentQueryService, context.User, store_id, cancellationToken);
        var template = templates.FirstOrDefault(x => x.Key == key && !x.Deleted)
            ?? throw new McpException($"The theme draft of store '{store_id}' has no template '{key}'. Call search_templates for its templates.");
        var path = await ThemeFiles.GetPathAsync(themeStorageFactory, store_id, ThemeFiles.GetTemplateFile(key));

        var change = new ThemeFileChange
        {
            Action = "delete_template",
            ObjectType = "template",
            ObjectId = path,
            ObjectName = $"Template '{key}'",
            StoreId = store_id,
            DryRun = dryRun,
        };
        change.AddChange("template", key, null);
        if (!template.Published)
        {
            change.AddWarning($"Template '{key}' was never published: the deletion removes its only copy, and discard_draft cannot bring it back.");
        }
        else if (template.HasDraft)
        {
            change.AddWarning($"Template '{key}' has changes that are not published: the deletion drops them, and discard_draft brings back only the published version.");
        }

        if (dryRun)
        {
            await CheckDeletionAsync(change, context.User, key, version_token, cancellationToken);
        }
        else
        {
            await DeleteAsync(change, context.User, key, version_token, cancellationToken);
        }

        if (change.Errors == null && template.Published)
        {
            change.NextStep = $"Customers see template '{key}' until the theme is published (publish_theme), which a second person approves; discard_draft (theme_file '{path}') brings it back until then.";
        }

        return change;
    }

    private static void ValidateDeletion(string key)
    {
        if (string.IsNullOrEmpty(key))
        {
            throw new McpException("Pass template_key, the template to delete, for example 'product.bicycles'.");
        }

        if (!ThemeStorage.IsTemplateKey(key))
        {
            throw new McpException("template_key must be a template key: product, category or page with an alternate name, such as 'product.bicycles'.");
        }

        if (!ThemeTemplateDeletion.IsDeletable(key))
        {
            throw new McpException(ThemeTemplateService.NotDeletableMessage);
        }
    }

    private async Task CheckDeletionAsync(ThemeFileChange change, ClaimsPrincipal user, string key, string versionToken, CancellationToken cancellationToken)
    {
        var path = change.ObjectId;
        var errors = (await themeTemplateService.FindReferencesAsync(change.StoreId, key, cancellationToken)).Select(ThemeTemplateDeletion.Describe).ToList();
        if (ThemeStorage.IsBuiltInTemplate(key))
        {
            foreach (var reference in errors)
            {
                change.AddWarning($"{reference} gets the storefront's own '{key}' after publish_theme, without this theme's changes to it.");
            }

            errors.Clear();
        }
        var current = await ThemeFiles.ReadAsync(designerOperationService, user, change.StoreId, path, cancellationToken);
        change.VersionTokens[path] = current.ETag;
        if (!string.IsNullOrWhiteSpace(versionToken) && versionToken.Trim() != current.ETag)
        {
            errors.Insert(0, $"Template '{key}' changed since you read it: read it again with search_templates (template_key '{key}').");
        }

        change.Errors = errors.Count > 0 ? errors : null;
    }

    private async Task DeleteAsync(ThemeFileChange change, ClaimsPrincipal user, string key, string versionToken, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(versionToken))
        {
            throw new McpException($"Template '{key}' was not deleted: pass version_token, as delete_template with dryRun or search_templates " +
                $"(template_key '{key}') returns it, so that the version reviewed is the one deleted.");
        }

        var result = await themeOperationService.DeleteTemplateAsync(
            new ThemeTemplateDeleteRequest { StoreId = change.StoreId, Key = key, ETag = versionToken }, user, cancellationToken);
        if (result.Status == SiteBuilderOperationStatus.Invalid && result.Value?.References.Count > 0)
        {
            throw new McpException($"{result.Error} Named by: {string.Join("; ", result.Errors)}.");
        }

        ThemeFiles.EnsureSaved(result, change.ObjectName, Templates, change.StoreId,
            $"Read it again with search_templates (template_key '{key}') and delete that version.", "deleted");
    }

    private static void ValidateEdit(string key, string type, PageEditOperation[] operations, string layout)
    {
        if (key == null || type == null || !ThemeStorage.IsTemplateKey(key))
        {
            throw new McpException("template_key must be a template key: product, category or page, or one of them with an alternate name such as 'product.bicycles'.");
        }

        if ((operations?.Length ?? 0) > MaxOperations)
        {
            throw new McpException($"Pass at most {MaxOperations} operations in one call.");
        }

        ValidateLayout(type, layout);
    }

    private static void ValidateLayout(string type, string layout)
    {
        if (layout != null && (type != "page" || !Layouts.Contains(layout)))
        {
            throw new McpException(type == "page"
                ? $"layout must be one of {string.Join(", ", Layouts)}."
                : "layout applies to page templates only: product and category pages always show the site's header and footer.");
        }
    }

    private async Task ApplyEditsAsync(PageDocumentEditor editor, PageEditOperation[] operations, string layout, bool created, ClaimsPrincipal user,
        string storeId, CancellationToken cancellationToken)
    {
        if (operations?.Length > 0)
        {
            await editor.ApplyAsync(operations, editSourcesFactory.Create(user, storeId), cancellationToken);
        }

        if (layout != null)
        {
            editor.Settings["layout"] = layout;
        }

        if (!created && (operations?.Length ?? 0) == 0 && layout == null)
        {
            throw new McpException("Pass operations or layout: the changes to make.");
        }
    }

    private static PageDocumentEditor ReadExisting(string key, ThemeFileContent current, string versionToken, string copyOf)
    {
        if (!string.IsNullOrWhiteSpace(copyOf))
        {
            throw new McpException($"Template '{key}' exists already; copy_of creates a template. Edit it without copy_of, or pass a new key.");
        }

        var editor = PageDocumentEditor.Read(current.Content, PageDocumentKind.Template);
        if (string.IsNullOrWhiteSpace(versionToken) || versionToken.Trim() != current.ETag)
        {
            throw new McpException($"Template '{key}' changed since you read it, or version_token is not its version. Read it again with " +
                $"search_templates (template_key '{key}') and make the edit on that content with its version_token." +
                (editor == null ? string.Empty : StaleVersions.Describe(current.ETag, editor.Sections)));
        }

        return editor ?? throw new McpException($"Template '{key}' is not a template document, so it cannot be edited here. Open it in the designer.");
    }

    // As the designer does, a template the theme lacks starts from the storefront's built-in one; a copy drops its source's version, and its
    // name, which would list it as the source.
    private async Task<PageDocumentEditor> CreateAsync(ClaimsPrincipal user, string storeId, string key, string type, IList<ThemeTemplate> templates,
        string copyOf, CancellationToken cancellationToken)
    {
        var main = ThemeTemplateMainSections.GetMainSection(key);
        var schemas = await editSourcesFactory.Create(user, storeId).GetSchemasAsync([main], cancellationToken);
        var builtIn = ThemeTemplateSections.GetBuiltInDocument(schemas == null ? null : JObject.Parse(schemas.ToJsonString()), type);
        var content = string.IsNullOrWhiteSpace(copyOf)
            ? GetBuiltInStart(key, type, builtIn)
            : await ReadCopySourceAsync(user, storeId, key, type, templates, copyOf, builtIn, cancellationToken);

        var root = JsonNode.Parse(content ?? ThemeFileEdits.EmptyDocument(PageDocumentKind.Template)) as JsonObject;
        root?.Remove("version");
        var editor = PageDocumentEditor.Read(root?.ToJsonString(), PageDocumentKind.Template)
            ?? throw new McpException($"Template '{copyOf}' is not a template document, so it cannot be copied here.");
        editor.Settings.Remove("name");

        if (!editor.Sections.OfType<JsonObject>().Any(x => GetItemType(x) == main))
        {
            editor.Sections.Add(SchemaDefaults.CreateItem(schemas, main, block: false, CollectIds(editor.Sections)));
        }

        if (type == "page" && editor.Settings["layout"] == null)
        {
            editor.Settings["layout"] = "full";
        }

        return editor;
    }

    private static string GetBuiltInStart(string key, string type, string builtIn) =>
        ThemeStorage.IsBuiltInTemplate(key)
            ? builtIn
            : throw new McpException($"The theme has no template '{key}'. To create it, pass copy_of, the {type} template to start from; to edit a " +
                "template, pass a key search_templates lists.");

    private async Task<string> ReadCopySourceAsync(ClaimsPrincipal user, string storeId, string key, string type, IList<ThemeTemplate> templates,
        string copyOf, string builtIn, CancellationToken cancellationToken)
    {
        var source = copyOf.Trim();
        if (TemplateRulesDocument.PageTypeOf(source) != type)
        {
            throw new McpException($"copy_of must be a {type} template, as '{key}' lays out {type} pages.");
        }

        if (!templates.Any(x => x.Key == source && !x.Deleted))
        {
            return source == type && builtIn != null
                ? builtIn
                : throw new McpException($"The theme has no template '{source}' to copy. Call search_templates for its templates.");
        }

        var sourcePath = await ThemeFiles.GetPathAsync(themeStorageFactory, storeId, ThemeFiles.GetTemplateFile(source));
        return (await ThemeFiles.ReadAsync(designerOperationService, user, storeId, sourcePath, cancellationToken)).Content ?? builtIn;
    }

    private async Task<TemplateDetails> ReadTemplateAsync(ClaimsPrincipal user, string storeId, TemplateRow row, bool published, CancellationToken cancellationToken)
    {
        var path = await ThemeFiles.GetPathAsync(themeStorageFactory, storeId, ThemeFiles.GetTemplateFile(row.Key));
        string content;
        string versionToken = null;
        if (published)
        {
            content = await ThemeFiles.ReadLiveAsync(contentQueryService, user, storeId, path, cancellationToken);
        }
        else
        {
            var file = await ThemeFiles.ReadAsync(designerOperationService, user, storeId, path, cancellationToken);
            content = file.Content;
            versionToken = file.ETag;
        }

        var document = SiteBuilderPageDocument.Read(content);
        var main = ThemeTemplateMainSections.GetMainSection(row.Key);
        var note = !published && row.Deleted == true
            ? $"The theme draft deletes template '{row.Key}'. Read version 'published' for what customers see until publish_theme; discard_draft brings it back."
            : GetNote(content, document);

        return new TemplateDetails
        {
            Key = row.Key,
            Path = path,
            Version = published ? SitePageFilters.PublishedVersion : SitePageFilters.DraftVersion,
            VersionToken = versionToken,
            Settings = document?.Settings,
            Sections = document?.Sections,
            MainSection = main,
            MainSectionState = document == null ? null : ThemeTemplateMainSections.GetState(Newtonsoft.Json.Linq.JToken.Parse(content), main)?.ToString(),
            Note = note,
        };
    }

    private static string GetNote(string content, SiteBuilderPageDocument document)
    {
        if (content == null)
        {
            return "The template has no file in this version.";
        }

        return document == null ? "The stored template is not a template document." : null;
    }

    private Task EnsureStoreAsync(ClaimsPrincipal user, string storeId)
    {
        if (string.IsNullOrWhiteSpace(storeId))
        {
            throw new McpException("Pass store_id: templates belong to a store's theme.");
        }

        return authorizationService.EnsureStoreAllowedAsync(user, storeId);
    }

    private static string ParsePageType(string pageType)
    {
        if (string.IsNullOrWhiteSpace(pageType))
        {
            return null;
        }

        return TemplateRulesDocument.PageTypes.FirstOrDefault(x => string.Equals(x, pageType.Trim(), StringComparison.OrdinalIgnoreCase))
            ?? throw new McpException("page_type must be product, category or page.");
    }
}

public static class ThemeTemplates
{
    public static async Task<IList<ThemeTemplate>> ListAsync(ISiteBuilderContentQueryService contentQueryService, ClaimsPrincipal user, string storeId,
        CancellationToken cancellationToken)
    {
        var result = await contentQueryService.ListTemplatesAsync(new SiteBuilderThemeQueryRequest { StoreId = storeId }, user, cancellationToken);

        return result.Status switch
        {
            SiteBuilderOperationStatus.Succeeded => result.Value,
            SiteBuilderOperationStatus.Forbidden => throw new McpForbiddenException($"Your builder:read permission does not cover store '{storeId}'."),
            _ => throw new McpException($"The templates of store '{storeId}' could not be read: {result.Error}"),
        };
    }

    public static async Task<(TemplateRulesDocument Rules, ThemeFileContent File)> ReadRulesAsync(IDesignerOperationService designerOperationService,
        IThemeStorageFactory themeStorageFactory, ClaimsPrincipal user, string storeId, CancellationToken cancellationToken)
    {
        var path = await ThemeFiles.GetPathAsync(themeStorageFactory, storeId, ThemeStorage.TemplateRulesFile);
        var file = await ThemeFiles.ReadAsync(designerOperationService, user, storeId, path, cancellationToken);
        var rules = TemplateRulesDocument.Read(file.Content)
            ?? throw new McpException($"The template rules of store '{storeId}' ({path}) are not a JSON object, so they cannot be read here. Fix them in the designer's rules panel.");

        return (rules, file);
    }
}

public sealed class TemplateSearch
{
    public string StoreId { get; init; }

    public IList<TemplateRow> Items { get; set; } = [];

    public int TotalCount { get; set; }

    public int Skip { get; set; }

    public int Take { get; set; }

    public int? NextSkip { get; set; }

    public bool HasMore => NextSkip != null;

    public IList<TemplateRuleRow> Rules { get; init; } = [];

    public string RulesVersionToken { get; init; }

    public bool RulesHaveDraft { get; init; }

    public TemplateDetails Template { get; set; }

    public IList<string> UnreadTemplateKeys { get; set; }

    public IList<string> Notes { get; set; } = [];
}

public sealed class TemplateRow
{
    public string Key { get; init; }

    public string PageType { get; init; }

    public bool IsDefault { get; init; }

    public bool Published { get; init; }

    public bool HasDraft { get; init; }

    public bool? Deleted { get; init; }

    public IList<string> Rules { get; init; } = [];

    public IList<SectionMatchRow> Sections { get; set; }

    public static TemplateRow From(ThemeTemplate template, TemplateRulesDocument rules) => new()
    {
        Key = template.Key,
        PageType = template.Type,
        IsDefault = template.IsDefault,
        Published = template.Published,
        HasDraft = template.HasDraft,
        Deleted = template.Deleted ? true : null,
        Rules = rules.RulesOf(template.Type)
            .Where(x => TemplateRulesDocument.GetTemplate(x) == template.Key)
            .Select(x => TemplateRulesDocument.IsDisabled(x) ? $"{GetId(x)} (disabled)" : GetId(x))
            .ToList(),
    };
}

public sealed class TemplateDetails
{
    public string Key { get; init; }

    public string Path { get; init; }

    public string Version { get; init; }

    public string VersionToken { get; init; }

    public JsonObject Settings { get; init; }

    public JsonArray Sections { get; init; }

    public string MainSection { get; init; }

    public string MainSectionState { get; init; }

    public string Note { get; init; }
}
