using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Nodes;
using ModelContextProtocol;
using Newtonsoft.Json.Linq;
using VirtoCommerce.ContentModule.Core;
using VirtoCommerce.MCP.Core;
using VirtoCommerce.MCP.Core.Models;
using VirtoCommerce.SiteBuilder.Core.Models;
using VirtoCommerce.SiteBuilder.Core.Services;
using VirtoCommerce.SiteBuilder.Core.Theme;
using VirtoCommerce.SiteBuilder.Data.Extensions;
using VirtoCommerce.SiteBuilder.Data.Services;
using VirtoCommerce.SiteBuilder.Data.Theme;
using static VirtoCommerce.SiteBuilder.Core.ModuleConstants;

namespace VirtoCommerce.SiteBuilder.MCP.Services;

public static class ThemeFiles
{
    public const string CatalogHashKey = "hash";
    public const string PaletteTokensKey = "paletteTokens";

    private static readonly string[] ItemKinds = [SchemaKinds.Blocks, SchemaKinds.Sections];

    public static async Task<string> GetPathAsync(IThemeStorageFactory themeStorageFactory, string storeId, string fileInTheme) =>
        $"{await themeStorageFactory.GetThemeNameAsync(storeId)}/{fileInTheme}";

    public static string GetTemplateFile(string templateKey) => ThemeStorage.GetTemplateFile(templateKey);

    // Saved against the catalog the storefront sent last, as the designer saves against the one its preview sent.
    public static async Task<JsonObject> GetCatalogAsync(ISchemaCatalogService schemaCatalogService, string storeId, CancellationToken cancellationToken)
    {
        var catalog = await schemaCatalogService.GetAsync(storeId, hash: null, cancellationToken);
        if (string.IsNullOrEmpty(catalog))
        {
            return null;
        }

        try
        {
            return JsonNode.Parse(catalog) as JsonObject;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    // With the theme's custom section types, which the storefront's preview may not have seen yet. Each is a file to read, so with types only those
    // are read, and the ones their default blocks name.
    public static async Task<JObject> GetCatalogWithCustomSectionsAsync(ISchemaCatalogService schemaCatalogService, ICustomSectionService customSectionService,
        string storeId, IList<string> types, CancellationToken cancellationToken)
    {
        var catalog = await schemaCatalogService.GetCatalogObjectAsync(storeId, hash: null, cancellationToken);
        if (catalog == null)
        {
            return null;
        }

        var read = types == null ? null : WithDefaultBlockTypes(catalog, types).Where(ThemeStorage.IsCustomSectionType).ToList();
        var custom = read?.Count == 0
            ? new Dictionary<string, JToken>()
            : await customSectionService.GetTypesAsync(storeId, themeName: null, types: read, cancellationToken: cancellationToken);

        return ThemeCustomSections.AddToCatalog(catalog, custom);
    }

    // A custom type's schema has no default blocks, so the theme's own schemas name every type a new item's default blocks can hold.
    private static List<string> WithDefaultBlockTypes(JObject catalog, IList<string> types)
    {
        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var pending = new Queue<string>(types);
        while (pending.TryDequeue(out var type))
        {
            if (string.IsNullOrEmpty(type) || !seen.Add(type))
            {
                continue;
            }

            result.Add(type);
            foreach (var block in GetDefaultBlocks(catalog, type))
            {
                pending.Enqueue(ThemeJson.GetString(block, SiteBuilderPageItems.TypeKey));
            }
        }

        return result;
    }

    // The types mix sections and blocks, and one name can be both.
    private static IEnumerable<JObject> GetDefaultBlocks(JObject catalog, string type) =>
        ItemKinds
            .Select(kind => ((catalog[kind] as JObject)?[type] as JObject)?[SchemaDefaults.DefaultKey] as JObject)
            .SelectMany(x => x?[SiteBuilderPageItems.BlocksKey] as JArray ?? [])
            .OfType<JObject>();

    public static async Task<string> RequireCatalogHashAsync(ISchemaCatalogService schemaCatalogService, string storeId, CancellationToken cancellationToken) =>
        await schemaCatalogService.GetCurrentHashAsync(storeId, cancellationToken) ?? throw NoCatalog(storeId);

    [Obsolete("A catalog is stored under the SHA-256 of its text, whatever its hash property says. Use ISchemaCatalogService.GetCurrentHashAsync.")]
    public static string GetCatalogHash(JsonObject catalog) => catalog?[CatalogHashKey] is JsonValue value && value.TryGetValue<string>(out var hash) ? hash : null;

    public static McpException NoCatalog(string storeId) =>
        new($"The storefront of store '{storeId}' has not sent its schema catalog yet, so theme files cannot be checked and nothing was " +
            "saved. Open the store once in the designer (its preview sends the catalog), then repeat the call.");

    public static void AddSchemaWarnings(McpChangePreview change, PageDocumentEditor editor, string storeId)
    {
        if (editor.SchemasMissing)
        {
            change.AddWarning($"The storefront of store '{storeId}' has not sent its schema catalog yet, so the new sections and blocks start " +
                "without their defaults and default blocks. Open the store once in the designer (its preview sends the catalog), then replace them: " +
                "remove the sections and blocks this call added and add them again.");
        }

        var unknown = new List<string>();
        if (editor.UnknownSectionTypes.Count > 0)
        {
            unknown.Add($"no section type {Quote(editor.UnknownSectionTypes)}");
        }

        if (editor.UnknownBlockTypes.Count > 0)
        {
            unknown.Add($"no block type {Quote(editor.UnknownBlockTypes)}");
        }

        if (unknown.Count > 0)
        {
            change.AddWarning($"The schema catalog of store '{storeId}' has {string.Join(" and ", unknown)}, so the ones this call added start without defaults.");
        }

        static string Quote(IEnumerable<string> types) => string.Join(", ", types.Select(x => $"'{CustomSectionText.Quote(x)}'"));
    }

    public static ThemePaletteTokens GetPaletteTokens(JsonObject catalog)
    {
        var tokens = new ThemePaletteTokens();
        if (catalog?[PaletteTokensKey] is JsonObject announced)
        {
            tokens.Light = GetStrings(announced[Palette.Light]);
            tokens.Dark = GetStrings(announced[Palette.Dark]);
        }

        return tokens;
    }

    // The draft, else what is live; Content is null for a missing file.
    public static async Task<ThemeFileContent> ReadAsync(IDesignerOperationService designerOperationService, ClaimsPrincipal user, string storeId,
        string path, CancellationToken cancellationToken)
    {
        var result = await designerOperationService.ReadThemeFileAsync(new DesignerThemeFileRequest { StoreId = storeId, Path = path }, user, cancellationToken);
        switch (result.Status)
        {
            case SiteBuilderOperationStatus.Succeeded:
                return result.Value;
            case SiteBuilderOperationStatus.Forbidden:
                throw new McpForbiddenException($"You may not read the theme of store '{storeId}': it needs builder:read there.");
            default:
                throw new McpException($"'{path}' could not be read: {result.Error ?? "it is not a theme file of the store"}.");
        }
    }

    public static async Task<string> ReadLiveAsync(ISiteBuilderContentQueryService contentQueryService, ClaimsPrincipal user, string storeId,
        string path, CancellationToken cancellationToken)
    {
        var result = await contentQueryService.ReadFileAsync(new SiteBuilderFileReadRequest
        {
            StoreId = storeId,
            ContentType = ContentConstants.ContentTypes.Themes,
            Path = path,
            Draft = false,
        }, user, cancellationToken);

        switch (result.Status)
        {
            case SiteBuilderOperationStatus.Succeeded:
                if (result.Value.Stream == null)
                {
                    return result.Value.Text;
                }

                await using (var stream = result.Value.Stream)
                {
                    using var reader = new StreamReader(stream);
                    return await reader.ReadToEndAsync(cancellationToken);
                }
            case SiteBuilderOperationStatus.NotFound:
                return null;
            case SiteBuilderOperationStatus.Forbidden:
                throw new McpForbiddenException($"You may not read the theme of store '{storeId}': it needs builder:read there.");
            default:
                throw new McpException($"'{path}' could not be read: {result.Error}.");
        }
    }

    public static Task<SiteBuilderOperationResult<DesignerSaveResult>> SaveAsync(IDesignerOperationService designerOperationService, ClaimsPrincipal user,
        string storeId, string catalogHash, IList<DesignerSaveFile> files, bool dryRun, CancellationToken cancellationToken) =>
        designerOperationService.SaveAsync(new DesignerSaveOperationRequest
        {
            StoreId = storeId,
            CatalogHash = catalogHash,
            Changes = new DesignerSaveRequest { ThemeFiles = files },
            SaveId = Guid.NewGuid().ToString("N"),
            DryRun = dryRun,
        }, user, cancellationToken);

    // The save checks the file's own permission; the caller names it only for the refusal.
    public static void EnsureSaved(SiteBuilderOperationResult result, string subject, string permission, string storeId, string readAgain,
        string verb = "saved")
    {
        switch (result.Status)
        {
            case SiteBuilderOperationStatus.Succeeded:
                return;
            case SiteBuilderOperationStatus.Forbidden:
                throw new McpForbiddenException($"You may not change {subject}: it needs builder:update and {permission}, and builder:read in store '{storeId}'.");
            case SiteBuilderOperationStatus.Conflict:
            case SiteBuilderOperationStatus.VersionRequired:
                throw new McpException($"{subject} changed since you read it, so nothing was {verb}. {readAgain}");
            case SiteBuilderOperationStatus.NotFound:
                throw new McpException($"{subject} was not found.");
            default:
                var errors = result.Errors ?? (result.Error == null ? [] : [result.Error]);
                var details = errors.Count > 1 ? $" {string.Join("; ", errors)}" : string.Empty;
                throw new McpException($"{subject} was not {verb}: {result.Error}{details}");
        }
    }

    private static List<string> GetStrings(JsonNode node) =>
        (node as JsonArray)?.Select(x => x is JsonValue value && value.TryGetValue<string>(out var text) ? text : null).Where(x => x != null).ToList() ?? [];
}
