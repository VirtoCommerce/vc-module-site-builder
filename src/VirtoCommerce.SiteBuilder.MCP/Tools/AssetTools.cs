using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authorization;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using VirtoCommerce.AssetsModule.Core.Assets;
using VirtoCommerce.MCP.Core;
using VirtoCommerce.MCP.Core.Attributes;
using VirtoCommerce.MCP.Core.Extensions;
using VirtoCommerce.MCP.Core.Models;
using VirtoCommerce.MCP.Core.Services;
using VirtoCommerce.Platform.Core;
using VirtoCommerce.Platform.Core.Common;
using VirtoCommerce.SiteBuilder.Core.Models;
using VirtoCommerce.SiteBuilder.Core.Services;
using VirtoCommerce.SiteBuilder.Data.Services;
using VirtoCommerce.SiteBuilder.MCP.Extensions;
using VirtoCommerce.SiteBuilder.MCP.Services;
using VirtoCommerce.StoreModule.Core.Services;
using static VirtoCommerce.SiteBuilder.Core.ModuleConstants.Security.Permissions;

namespace VirtoCommerce.SiteBuilder.MCP.Tools;

[McpServerToolType]
[McpScope(McpScopes.Admin)]
public class AssetTools(
    IAuthorizationService authorizationService,
    ISiteBuilderAssetSearchService assetSearchService,
    ISiteBuilderAssetReferenceService assetReferenceService,
    IStoreService storeService,
    AssetUploads uploads)
{
    public const string UploadAction = "upload_asset";

    private const int MaxPagesPerAsset = 10;

    [SuppressMessage("Major Code Smell", "S107:Methods should not have too many parameters",
        Justification = "Each parameter is an argument of the MCP tool's input schema.")]
    [McpServerTool(Name = "search_assets", ReadOnly = true, Destructive = false, Idempotent = true)]
    [McpPermission(Read)]
    [Authorize(PlatformConstants.Security.Permissions.AssetRead)]
    [Description("List the folders and files of one folder of the asset library, folders first, with type, size and " +
        "change date. With store_id, each file also says how many pages and Shared Components of that store use it " +
        "and names the pages (Shared Components only with builder:shared-components:read in the store). The library " +
        "of a store opens at '/stores/{store_id}/Page Builder'; open a subfolder with the url of its row. The url of a file " +
        "is its public link, the one to put in a page, a template or the theme.")]
    public async Task<McpPage<AssetRow>> SearchAssets(
        RequestContext<CallToolRequestParams> context,
        IMcpPageSizeResolver pageSizeResolver,
        [Description("The folder to list, for example '/stores/B2B-store/Page Builder'.")] string folder_url,
        [Description("Text in the file or folder name.")] string keyword = null,
        [Description("Only files of this kind: a MIME type such as 'image/*' or 'application/pdf', or an extension such as '.svg'. Folders are always listed.")] string type = null,
        [Description("Store whose pages and Shared Components are checked for the files. Omit it to list the files without their use.")] string store_id = null,
        [Description("Rows to skip, from 0. Use next_skip of the previous page.")] int? skip = null,
        [Description("Rows to return. Omit it for the default page size.")] int? take = null,
        CancellationToken cancellationToken = default)
    {
        var canReadSharedComponents = false;
        if (!string.IsNullOrEmpty(store_id))
        {
            await authorizationService.EnsureStoreAllowedAsync(context.User, store_id);
            canReadSharedComponents = await authorizationService.IsStoreAllowedAsync(context.User, store_id, SharedComponentsRead);
        }

        if (string.IsNullOrWhiteSpace(folder_url))
        {
            throw new McpException("Pass folder_url, for example '/stores/{store_id}/Page Builder'.");
        }

        var paging = await pageSizeResolver.GetPagingAsync(skip, take);
        var criteria = new SiteBuilderAssetSearchCriteria
        {
            FolderUrl = folder_url,
            Keyword = keyword,
            AcceptedTypes = string.IsNullOrWhiteSpace(type) ? [] : [type],
        }.WithPaging(paging);

        var result = await assetSearchService.SearchAsync(criteria, cancellationToken);
        var references = string.IsNullOrEmpty(store_id)
            ? null
            : await GetReferencesAsync(store_id, result.Results, canReadSharedComponents, cancellationToken);

        // The service clamps a skip past the end, so report the skip it used.
        return McpPage<AssetRow>.Create(
            result.Results.Select(x => AssetRow.From(x, references)),
            result.TotalCount,
            new McpPaging(result.Skip, paging.Take));
    }

    // It only adds a file, never over another one, and platform:asset:create, which it needs, already writes any file of the
    // library through the platform's asset API: an approval per logo or font would add a step and guard nothing.
    [SuppressMessage("Major Code Smell", "S107:Methods should not have too many parameters",
        Justification = "Each parameter is an argument of the MCP tool's input schema.")]
    [McpServerTool(Name = UploadAction, ReadOnly = false, Destructive = false, Idempotent = true)]
    [McpPermission(Read)]
    [Authorize(Update)]
    [Authorize(PlatformConstants.Security.Permissions.AssetCreate)]
    [Description("Upload one file to a store's asset library for the theme or a page: a logo, a favicon, a banner or a picture of a " +
        "section, or a font file. JPEG, PNG, GIF, WebP and ICO images, WOFF2, WOFF, TTF and OTF fonts, by the file's first bytes; SVG " +
        "is refused, it can carry scripts. At most 10 MB, and no more than max_file_bytes in one call: about 765 KB with the platform's " +
        "default 1 MB MCP:MaxRequestBodySize. The file goes to the store's library, '/stores/{store_id}/Page Builder', or a folder " +
        "in it, where the designer's Assets Library shows it. It never writes over a file: the same name with the same content " +
        "changes nothing, and other content under a name already taken, or under the name of a missing file that a page or a Shared " +
        "Component names, is kept under that name with a hash of the content. It changes no page and no theme, and needs no " +
        "approval: customers see the file once a page or the theme names its url and is published, or at once when the live theme, a file " +
        "page or another store's page already names a missing file of that name. The answer's url is the link to " +
        "pass as logo_url, secondary_logo_url or favicon_url, as a font file's url in the styles, or as an image setting of a section. " +
        "With the client's file hook (Site Builder's README), give the file's local path as file_path, or its public web address as " +
        "file_url, which the hook downloads on the user's computer; otherwise send its bytes in base64 as file. The platform downloads " +
        "nothing. The platform's MCP:MaxRequestBodySize limits a call, and a bigger call is answered with 413 before it reaches this " +
        "tool. Every answer gives that limit as max_request_bytes and the largest file a call carries as max_file_bytes, and a " +
        "call without file says them in its error.")]
    public async Task<AssetUpload> UploadAsset(
        RequestContext<CallToolRequestParams> context,
        [Description("Store id: the file goes to this store's asset library.")] string store_id,
        [Description("The name to keep the file under, such as logo.png or acme-sans-700.woff2; its extension names its type. With " +
            "file_path, the file's own name when left out.")] string file_name = null,
        [Description("The file's bytes in base64. Left out when file_path or file_url is given.")][McpSensitive] byte[] file = null,
        [Description("The file's path on the user's computer, for the client's file hook, which reads the file and sends its bytes " +
            "as file. Without the hook, send file instead.")][McpSensitive] string file_path = null,
        [Description("The file's public http or https address, for the client's file hook, which downloads it on the user's computer " +
            "and sends its bytes as file; it refuses an address of the computer or a local network. The platform downloads nothing. " +
            "Without the hook, send file instead.")][McpSensitive] string file_url = null,
        [Description("A folder in the store's library, such as brand or fonts; omit it for the library's own folder. Latin letters, " +
            "digits, '-' and '_', with '/' between folders.")] string folder = null,
        bool dryRun = false)
    {
        if (string.IsNullOrWhiteSpace(store_id))
        {
            throw new McpException("Pass store_id: the store whose asset library takes the file.");
        }

        var storeId = store_id.Trim();
        await authorizationService.EnsureStoreAllowedAsync(context.User, storeId);
        var store = await storeService.GetNoCloneAsync(storeId) ?? throw new McpException($"Store '{storeId}' was not found.");

        if (file_path != null || file_url != null)
        {
            throw new McpException($"{(file_path != null ? "file_path" : "file_url")} reached the server, so the client's file hook is not " +
                "installed: install it (Site Builder's README, AI agents), or send the file's bytes in base64 as file. The platform reads " +
                $"no file of the user's computer and downloads nothing. {uploads.DescribeLimit()}");
        }

        var upload = await uploads.UploadAsync(store.Id, folder, file_name, file, dryRun);
        var size = AssetUploads.FormatSize(upload.SizeBytes);
        var where = $"'{upload.FolderUrl}' of store '{upload.StoreId}'";

        upload.Summary = (upload.Outcome, dryRun) switch
        {
            (AssetUploads.Unchanged, _) => $"'{upload.FileName}' in {where} already has this content: nothing changed.",
            (_, true) => $"Would upload '{upload.FileName}' ({upload.Type}, {size}) to {where}.",
            _ => $"Uploaded '{upload.FileName}' ({upload.Type}, {size}) to {where}.",
        };

        upload.NextStep = (upload.Outcome, dryRun, upload.IsFont) switch
        {
            (AssetUploads.Added, true, _) => $"Call {UploadAction} again without dryRun to upload the file.",
            (_, _, true) => "Name the url in the files of a font of source 'file' with edit_theme_draft, part 'styles', then publish the theme with publish_theme.",
            _ => "Pass the url as logo_url, secondary_logo_url or favicon_url of edit_theme_draft (part 'brand'), or as an image setting of a " +
                 "section with edit_page_draft; customers see it once the theme or the page is published.",
        };

        return upload;
    }

    private async Task<IDictionary<string, AssetReferencesRow>> GetReferencesAsync(string storeId, IEnumerable<BlobEntry> entries,
        bool canReadSharedComponents, CancellationToken cancellationToken)
    {
        var assetUrls = entries.Where(x => x.Type != AssetRow.FolderType).Select(AssetRow.GetUrl).Where(x => !string.IsNullOrEmpty(x)).ToList();
        if (assetUrls.Count == 0)
        {
            return new Dictionary<string, AssetReferencesRow>();
        }

        var result = await assetReferenceService.SearchReferencesAsync(new SiteBuilderAssetReferencesSearchCriteria
        {
            StoreId = storeId,
            AssetUrls = assetUrls,
            IncludePages = true,
        }, cancellationToken);

        return result.Results
            .Where(x => !string.IsNullOrEmpty(x.NormalizedAssetUrl))
            .ToDictionary(
                x => x.NormalizedAssetUrl,
                x => AssetReferencesRow.From(x, canReadSharedComponents, MaxPagesPerAsset),
                StringComparer.OrdinalIgnoreCase);
    }
}

public sealed class AssetUpload : McpChangePreview
{
    [JsonPropertyName("store_id")]
    public string StoreId { get; set; }

    // The folder of the library the file is in, as search_assets opens it.
    [JsonPropertyName("folder_url")]
    public string FolderUrl { get; set; }

    [JsonPropertyName("file_name")]
    public string FileName { get; set; }

    // The file's public link, the one to put in a page or the theme.
    [JsonPropertyName("url")]
    public string Url { get; set; }

    // By the file's first bytes.
    [JsonPropertyName("type")]
    public string Type { get; set; }

    [JsonPropertyName("is_font")]
    public bool IsFont { get; set; }

    [JsonPropertyName("size_bytes")]
    public long SizeBytes { get; set; }

    // The platform's MCP:MaxRequestBodySize, the largest call in bytes; null when it sets none. A file hook that checks a file's size
    // before the call is told this number (MCP_MAX_REQUEST_BYTES).
    [JsonPropertyName("max_request_bytes")]
    public long? MaxRequestBytes { get; set; }

    // The largest file one call carries: 10 MB, or less when max_request_bytes leaves less room for its base64.
    [JsonPropertyName("max_file_bytes")]
    public long MaxFileBytes { get; set; }

    // added, or unchanged when the file is already there with this content.
    [JsonPropertyName("outcome")]
    public string Outcome { get; set; }

    [JsonPropertyName("summary")]
    public string Summary { get; set; }

    // Why the name differs from file_name.
    [JsonPropertyName("note")]
    public string Note { get; set; }

    [JsonPropertyName("next_step")]
    public string NextStep { get; set; }
}

public sealed class AssetRow
{
    public const string FolderType = "folder";

    public string Name { get; init; }

    public string Url { get; init; }

    public string Type { get; init; }

    public string ContentType { get; init; }

    public long? Size { get; init; }

    public DateTime? ModifiedDate { get; init; }

    public AssetReferencesRow References { get; init; }

    public static string GetUrl(BlobEntry entry) => string.IsNullOrEmpty(entry.RelativeUrl) ? entry.Url : entry.RelativeUrl;

    public static AssetRow From(BlobEntry entry, IDictionary<string, AssetReferencesRow> references)
    {
        var url = GetUrl(entry);
        var blob = entry as BlobInfo;
        var normalizedUrl = entry.Type == FolderType ? null : SiteBuilderAssetReferenceMatcher.NormalizeAssetUrl(url);

        return new AssetRow
        {
            Name = entry.Name,
            // a page or the theme holds a file's public link, as the designer saves it; a folder is opened by its library path
            Url = entry.Type == FolderType || string.IsNullOrEmpty(entry.Url) ? url : entry.Url,
            Type = entry.Type,
            ContentType = blob?.ContentType,
            Size = blob?.Size,
            ModifiedDate = entry.ModifiedDate,
            References = GetReferences(references, normalizedUrl),
        };
    }

    private static AssetReferencesRow GetReferences(IDictionary<string, AssetReferencesRow> references, string normalizedUrl)
    {
        if (references == null || string.IsNullOrEmpty(normalizedUrl))
        {
            return null;
        }

        return references.TryGetValue(normalizedUrl, out var row) ? row : new AssetReferencesRow { Pages = [] };
    }
}

public sealed class AssetReferencesRow
{
    public int Count { get; init; }

    public int PageCount { get; init; }

    public int? SharedComponentCount { get; init; }

    public IList<SiteBuilderAssetReferencePage> Pages { get; init; }

    public IList<SiteBuilderAssetReferenceSharedComponent> SharedComponents { get; init; }

    public static AssetReferencesRow From(SiteBuilderAssetReference reference, bool canReadSharedComponents, int maxPages)
    {
        // The total counts Shared Components even without their permission, so a file in use never reads as unused.
        return new AssetReferencesRow
        {
            Count = reference.ReferencesCount,
            PageCount = reference.PageReferencesCount,
            SharedComponentCount = canReadSharedComponents ? reference.SharedComponentReferencesCount : null,
            Pages = reference.Pages.Take(maxPages).ToList(),
            SharedComponents = canReadSharedComponents ? reference.SharedComponents : null,
        };
    }
}
