using System.ComponentModel;
using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authorization;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using VirtoCommerce.MCP.Core;
using VirtoCommerce.MCP.Core.Attributes;
using VirtoCommerce.MCP.Core.Models;
using VirtoCommerce.SiteBuilder.Core.Models;
using VirtoCommerce.SiteBuilder.Core.Theme;
using VirtoCommerce.SiteBuilder.Data.Theme;
using VirtoCommerce.SiteBuilder.MCP.Extensions;
using static VirtoCommerce.SiteBuilder.Core.ModuleConstants.Security.Permissions;

namespace VirtoCommerce.SiteBuilder.MCP.Tools;

// The design of a store's theme: a folder of sources in the storefront's format. The server cannot build its CSS: the storefront's preview
// in the designer does, so these tools edit the sources only, and the readiness of a publication says when the CSS is still to be built.
[McpServerToolType]
[McpScope(McpScopes.Admin)]
public class ThemeDesignTools(
    IAuthorizationService authorizationService,
    IThemeDesignService themeDesignService,
    ISchemaCatalogService schemaCatalogService)
{
    private const string BuildStep = "Open the store's theme in the designer: its preview builds the CSS from the sources and saves it. " +
        "Then check get_publish_readiness and publish the theme (publish_theme), which a second person approves.";

    [McpServerTool(Name = "get_theme_design", ReadOnly = true, Destructive = false, Idempotent = true)]
    [McpPermission(Read)]
    [Authorize(Theme)]
    [Description("Read the design of a store's theme: its files in the storefront's format (presets, the design's index, tokens, blocks and " +
        "dark styles), sources_hash, which edit_theme_design takes as base_hash, and whether its CSS is built from them. When the theme has " +
        "no design yet, the answer carries the storefront's example design (sb-example) to start from. It also lists what the storefront's " +
        "version takes: its layers, blocks and tokens.")]
    public async Task<ThemeDesignView> GetThemeDesign(
        RequestContext<CallToolRequestParams> context,
        [Description("Store id.")] string store_id,
        CancellationToken cancellationToken = default)
    {
        RequireStore(store_id);
        await authorizationService.EnsureStoreAllowedAsync(context.User, store_id);
        await authorizationService.EnsureStoreAllowedAsync(context.User, store_id, Theme);

        var sources = await themeDesignService.GetSourcesAsync(store_id, cancellationToken);
        var storefront = await ReadCatalogThemeAsync(store_id, cancellationToken);
        var hasDesign = sources.Theme != null;
        var frontendVersion = GetString(storefront?[ThemeDesignFiles.CatalogFrontendVersionKey]);

        var view = new ThemeDesignView
        {
            StoreId = store_id,
            Theme = sources.Theme,
            Files = sources.Files,
            SourcesHash = sources.SourcesHash ?? string.Empty,
            BuiltWith = sources.Build?.BuiltWith,
            Stale = sources.Stale,
            FrontendVersion = frontendVersion,
            Layers = ReadCatalogPart(storefront, "layers"),
            Blocks = ReadCatalogPart(storefront, "blocks"),
            Tokens = ReadCatalogPart(storefront, "tokens"),
            Example = hasDesign ? null : ReadExample(storefront),
        };
        view.RebuildNeeded = hasDesign && !sources.Stale && frontendVersion != null && !string.Equals(view.BuiltWith, frontendVersion, StringComparison.Ordinal);
        view.NextStep = GetNextStep(view, storefront != null);

        return view;
    }

    [McpServerTool(Name = "edit_theme_design", ReadOnly = false, Destructive = true, Idempotent = false)]
    [McpPermission(Read)]
    [Authorize(Update)]
    [Authorize(Theme)]
    [Description("Save the design of a store's theme as a draft: every file of its folder, which replaces the folder. delete_design deletes the " +
        "design instead: customers see it until the theme is published, but no tool brings it back, before or after, so keep the files of " +
        "get_theme_design to save them again. Read it first with get_theme_design and pass its sources_hash as base_hash; a save over sources changed since is refused. " +
        "The files are checked (paths, sizes, the theme name, the presets and the fonts of design.json); the CSS is not built here: the " +
        "storefront's preview in the designer builds it, and the theme cannot be published before. Returns the changed files; call it with " +
        "dryRun first to show them.")]
    public async Task<ThemeDesignChange> EditThemeDesign(
        RequestContext<CallToolRequestParams> context,
        [Description("Store id.")] string store_id,
        [Description("sources_hash of the last get_theme_design or edit_theme_design answer; an empty text when the theme has no design.")] string base_hash,
        [Description("Every file of the design by its path in the folder, for example { \"designs/sb-acme/index.scss\": \"...\" }: " +
            "assets/presets/<theme>.json, <theme>.dark.json and <theme>.scss, and designs/<theme>/index.scss, design.json, _tokens.scss, " +
            "blocks/*.scss and dark/*.scss. A file left out is deleted; an empty object is refused. Omit it with delete_design.")] Dictionary<string, string> files = null,
        [Description("The design's name, \"sb-\" and lowercase letters, digits and hyphens; taken from designs/<theme>/index.scss when left out.")] string theme = null,
        [Description("true to delete the design with all its files; pass it without files.")] bool delete_design = false,
        [Description("true to check the files and return what the save would change, without saving it.")] bool dryRun = false,
        CancellationToken cancellationToken = default)
    {
        RequireStore(store_id);
        files = GetFilesToSave(files, delete_design);

        if (base_hash == null)
        {
            throw new McpException("Pass base_hash: sources_hash of get_theme_design, or an empty text when the theme has no design.");
        }

        await EnsureCanEditAsync(context.User, store_id);

        var name = string.IsNullOrWhiteSpace(theme) ? ThemeDesignFiles.GetName(files.Keys) : theme.Trim();
        var current = await themeDesignService.GetSourcesAsync(store_id, cancellationToken);
        var change = new ThemeDesignChange
        {
            Action = "edit_theme_design",
            ObjectType = "theme-design",
            ObjectId = store_id,
            ObjectName = $"The design of the theme of store '{store_id}'",
            StoreId = store_id,
            Theme = delete_design ? null : name,
            DryRun = dryRun,
        };
        AddChanges(change, current.Files, files);

        if (dryRun)
        {
            return DescribeDryRun(change, current, name, files, base_hash);
        }

        var request = new ThemeDesignSourcesSaveRequest { Theme = name, Files = files, BaseHash = base_hash };
        ThemeDesignSources saved;
        try
        {
            saved = await themeDesignService.SaveSourcesAsync(store_id, request, cancellationToken);
        }
        catch (ThemeValidationException ex)
        {
            throw new McpException($"The design of store '{store_id}' was not saved: {string.Join("; ", ex.Errors)}. Do what each error says, then dry-run again.");
        }
        catch (SiteBuilderContentConflictException ex)
        {
            throw new McpException($"The design of store '{store_id}' was not saved: {ex.Message}");
        }

        change.Theme = saved.Theme;
        change.SourcesHash = saved.SourcesHash ?? string.Empty;
        change.Stale = saved.Stale;
        change.NextStep = saved.Theme == null
            ? "The design is deleted in the draft and no tool brings it back: to have it again, save its files with edit_theme_design. " +
                "Customers see the theme without it only after the theme is published (publish_theme), which a second person approves."
            : BuildStep;

        return change;
    }

    private ThemeDesignChange DescribeDryRun(ThemeDesignChange change, ThemeDesignSources current, string name, Dictionary<string, string> files,
        string baseHash)
    {
        var errors = new List<string>();
        if (!ThemeDesignFiles.CanReplaceSources(baseHash, current.SourcesHash, files))
        {
            errors.Add("The theme's sources changed since base_hash: read them again with get_theme_design and apply the changes to them.");
        }

        if (files.Count > 0)
        {
            errors.AddRange(themeDesignService.ValidateSources(name, files));
        }

        change.Errors = errors.Count > 0 ? errors : null;
        change.SourcesHash = current.SourcesHash ?? string.Empty;
        change.NextStep = GetDryRunNextStep(errors.Count > 0, isDeletion: files.Count == 0);

        return change;
    }

    private static string GetDryRunNextStep(bool hasErrors, bool isDeletion)
    {
        if (hasErrors)
        {
            return null;
        }

        return isDeletion
            ? "Keep the files of get_theme_design, as no tool brings a deleted design back. Call edit_theme_design again without dryRun to delete the design."
            : "Call edit_theme_design again without dryRun to save the files.";
    }

    // no files is a deletion to the service, so an empty object sent by mistake must not reach it
    private static Dictionary<string, string> GetFilesToSave(Dictionary<string, string> files, bool deleteDesign)
    {
        var hasFiles = files is { Count: > 0 };
        if (deleteDesign && hasFiles)
        {
            throw new McpException("Pass delete_design without files: it deletes the design with all its files.");
        }

        if (!deleteDesign && !hasFiles)
        {
            throw new McpException("Pass files: every file of the design by its path. Nothing was changed; to delete the design, pass delete_design true without files.");
        }

        return files ?? [];
    }

    private static void RequireStore(string storeId)
    {
        if (string.IsNullOrWhiteSpace(storeId))
        {
            throw new McpException("Pass store_id: the theme belongs to a store.");
        }
    }

    private async Task EnsureCanEditAsync(ClaimsPrincipal user, string storeId)
    {
        await authorizationService.EnsureStoreAllowedAsync(user, storeId);
        await authorizationService.EnsureStoreAllowedAsync(user, storeId, Update);
        await authorizationService.EnsureStoreAllowedAsync(user, storeId, Theme);
    }

    // The catalog's optional "theme": what the storefront's version takes. Null when the storefront sent no catalog, or one without it.
    private async Task<JsonObject> ReadCatalogThemeAsync(string storeId, CancellationToken cancellationToken)
    {
        var catalog = await schemaCatalogService.GetAsync(storeId, null, cancellationToken);
        if (string.IsNullOrEmpty(catalog))
        {
            return null;
        }

        try
        {
            return JsonNode.Parse(catalog)?[ThemeDesignFiles.CatalogThemeKey] as JsonObject;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static JsonNode ReadCatalogPart(JsonObject storefront, string key) => storefront?[key]?.DeepClone();

    private static Dictionary<string, string> ReadExample(JsonObject storefront)
    {
        if (storefront?[ThemeDesignFiles.CatalogExampleKey] is not JsonObject example)
        {
            return null;
        }

        var files = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (path, content) in example)
        {
            if (GetString(content) is { } text)
            {
                files[path] = text;
            }
        }

        return files;
    }

    private static string GetString(JsonNode node) =>
        node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    private static void AddChanges(ThemeDesignChange change, IDictionary<string, string> before, IDictionary<string, string> after)
    {
        var changed = false;
        foreach (var path in before.Keys.Union(after.Keys, StringComparer.Ordinal).Order(StringComparer.Ordinal))
        {
            var from = before.TryGetValue(path, out var oldContent) ? oldContent : null;
            var to = after.TryGetValue(path, out var newContent) ? newContent : null;
            if (!string.Equals(from, to, StringComparison.Ordinal))
            {
                change.AddChange(path, Describe(from), Describe(to));
                changed = true;
            }
        }

        if (!changed)
        {
            change.AddWarning("The call changes nothing.");
        }
    }

    private static string Describe(string content) =>
        content == null ? null : $"{ThemeDesignFiles.GetSize(content)} bytes";

    private static string GetNextStep(ThemeDesignView view, bool hasCatalogTheme)
    {
        if (!hasCatalogTheme)
        {
            return "The storefront does not take theme designs: its catalog has no theme. Open the store in the designer once with a newer storefront.";
        }

        if (view.Theme == null)
        {
            return "Start from example: rename sb-example in its paths and files to the new design's name, change it, and save it with edit_theme_design.";
        }

        return view.Stale || view.RebuildNeeded ? BuildStep : null;
    }
}

public sealed class ThemeDesignView
{
    [JsonPropertyName("store_id")]
    public string StoreId { get; set; }

    // null when the theme has no design
    [JsonPropertyName("theme")]
    public string Theme { get; set; }

    [JsonPropertyName("files")]
    public IDictionary<string, string> Files { get; set; }

    // an empty text when the theme has no design
    [JsonPropertyName("sources_hash")]
    public string SourcesHash { get; set; }

    // the storefront version that built the CSS; null before it is built
    [JsonPropertyName("built_with")]
    public string BuiltWith { get; set; }

    // the CSS is missing or was built from other sources
    [JsonPropertyName("stale")]
    public bool Stale { get; set; }

    // the CSS was built by another storefront version than the store's
    [JsonPropertyName("rebuild_needed")]
    public bool RebuildNeeded { get; set; }

    [JsonPropertyName("frontend_version")]
    public string FrontendVersion { get; set; }

    [JsonPropertyName("layers")]
    public JsonNode Layers { get; set; }

    [JsonPropertyName("blocks")]
    public JsonNode Blocks { get; set; }

    [JsonPropertyName("tokens")]
    public JsonNode Tokens { get; set; }

    // only when the theme has no design: the storefront's example, named sb-example
    [JsonPropertyName("example")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IDictionary<string, string> Example { get; set; }

    [JsonPropertyName("next_step")]
    public string NextStep { get; set; }
}

public sealed class ThemeDesignChange : McpChangePreview
{
    [JsonPropertyName("store_id")]
    public string StoreId { get; set; }

    [JsonPropertyName("theme")]
    public string Theme { get; set; }

    // after a save, the base_hash of the next one; on a dry run, that of the sources as they are
    [JsonPropertyName("sources_hash")]
    public string SourcesHash { get; set; }

    // after a save: the CSS is to be built from the saved sources
    [JsonPropertyName("stale")]
    public bool Stale { get; set; }

    // Only on a dry run: what refuses the save.
    [JsonPropertyName("errors")]
    public IList<string> Errors { get; set; }

    [JsonPropertyName("next_step")]
    public string NextStep { get; set; }
}
