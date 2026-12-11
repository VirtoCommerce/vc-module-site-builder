using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using ModelContextProtocol;
using VirtoCommerce.AssetsModule.Core.Assets;
using VirtoCommerce.MCP.Core.Models;
using VirtoCommerce.Platform.Core.DistributedLock;
using VirtoCommerce.Platform.Core.Exceptions;
using VirtoCommerce.SiteBuilder.Core.Models;
using VirtoCommerce.SiteBuilder.Core.Services;
using VirtoCommerce.SiteBuilder.MCP.Tools;

namespace VirtoCommerce.SiteBuilder.MCP.Services;

/// <summary>
/// Puts a file into a store's asset library without changing what customers see: never over a file it finds, nor under a name a page or
/// a Shared Component of the store names. The theme, file pages and other stores' pages are not indexed, so a missing file they name
/// shows at once. Blob storage holds no lock over a file, and the back office and the Assets API do not take this one: a file one of them
/// writes at the moment of an upload is not covered.
/// </summary>
public class AssetUploads(
    IBlobStorageProvider blobStorageProvider,
    IBlobUrlResolver blobUrlResolver,
    ISiteBuilderAssetReferenceService assetReferenceService,
    IDistributedLock distributedLock,
    IOptions<McpOptions> mcpOptions)
{
    private const int Kilobyte = 1024;
    private const int Megabyte = Kilobyte * Kilobyte;

    private const int Base64Chars = 4;
    private const int Base64Bytes = 3;

    /// <summary>Of the decoded file.</summary>
    public const int MaxFileBytes = 10 * Megabyte;

    // What a call adds to the file's base64: the JSON-RPC envelope and the other arguments.
    public const int RequestOverheadBytes = 4 * Kilobyte;

    public const string Added = "added";
    public const string Unchanged = "unchanged";

    private const int HashLength = 8;

    private const int MaxFileNameLength = 100;
    private const int MaxFolderDepth = 5;
    private const int MaxFolderLength = 100;

    private static readonly byte[] JpegStart = [0xFF, 0xD8, 0xFF];
    private static readonly byte[] PngStart = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
    private static readonly byte[] IcoStart = [0x00, 0x00, 0x01, 0x00];
    private static readonly byte[] TrueTypeStart = [0x00, 0x01, 0x00, 0x00];

    // Each type by the file's first bytes, with the extensions its name may carry and whether a font file names it.
    private static readonly FileKind[] Kinds =
    [
        new("JPEG", ["jpg", "jpeg"], Font: false, x => x.StartsWith(JpegStart)),
        new("PNG", ["png"], Font: false, x => x.StartsWith(PngStart)),
        new("GIF", ["gif"], Font: false, x => x.StartsWith("GIF87a"u8) || x.StartsWith("GIF89a"u8)),
        new("WebP", ["webp"], Font: false, x => x.Length >= 12 && x.StartsWith("RIFF"u8) && x[8..12].SequenceEqual("WEBP"u8)),
        new("ICO", ["ico"], Font: false, x => x.StartsWith(IcoStart)),
        new("WOFF2", ["woff2"], Font: true, x => x.StartsWith("wOF2"u8)),
        new("WOFF", ["woff"], Font: true, x => x.StartsWith("wOFF"u8)),
        // TrueType outlines: a .ttf file, or an OpenType font named .otf
        new("TTF", ["ttf", "otf"], Font: true, x => x.StartsWith(TrueTypeStart) || x.StartsWith("true"u8)),
        new("OTF", ["otf"], Font: true, x => x.StartsWith("OTTO"u8)),
    ];

    /// <summary>
    /// The platform's MCP:MaxRequestBodySize, the largest call in bytes, or null when it sets none. A bigger call is answered with
    /// 413 before it reaches a tool, so the tool cannot refuse it itself: its answers say the limit instead.
    /// </summary>
    public virtual long? MaxRequestBytes => mcpOptions.Value.MaxRequestBodySize > 0 ? mcpOptions.Value.MaxRequestBodySize : null;

    /// <summary>The largest file one call carries: 10 MB, or less when the request limit leaves less room for its base64.</summary>
    public virtual long MaxCallFileBytes => MaxRequestBytes is { } limit
        ? Math.Clamp((limit - RequestOverheadBytes) / Base64Chars * Base64Bytes, 0, MaxFileBytes)
        : MaxFileBytes;

    /// <summary>The folder of a store's asset library, the one the designer's Assets Library opens.</summary>
    public static string GetLibraryFolder(string storeId) => $"/stores/{storeId}/Page Builder";

    /// <summary>Checks the file and keeps it, unless <paramref name="dryRun"/>; the answer says where it is and its public link.</summary>
    public virtual async Task<AssetUpload> UploadAsync(string storeId, string folder, string fileName, byte[] file, bool dryRun,
        CancellationToken cancellationToken = default)
    {
        CheckNotEmpty(file);
        var folderUrl = GetFolderUrl(storeId, folder);
        var name = GetFileName(fileName);
        var kind = GetCheckedKind(file, name);

        // A store's uploads take turns, so two calls never both find a name free and write it.
        var (path, outcome, note) = dryRun
            ? await GetTargetAsync(storeId, folderUrl, name, file, cancellationToken)
            : await distributedLock.ExecuteAsync(GetLockResource(storeId),
                lockToken => KeepAsync(storeId, folderUrl, name, file, lockToken), cancellationToken: cancellationToken);

        var upload = new AssetUpload
        {
            Action = AssetTools.UploadAction,
            ObjectType = "asset",
            ObjectId = path,
            ObjectName = Path.GetFileName(path),
            DryRun = dryRun,
            StoreId = storeId,
            FolderUrl = folderUrl,
            FileName = Path.GetFileName(path),
            Url = await GetUrlAsync(path),
            Type = kind.Name,
            IsFont = kind.Font,
            SizeBytes = file.Length,
            Outcome = outcome,
            MaxRequestBytes = MaxRequestBytes,
            MaxCallFileBytes = MaxCallFileBytes,
        };

        if (outcome == Added)
        {
            upload.AddChange("file", null, upload.Url);
        }

        if (note != null)
        {
            upload.Note = note;
        }
        else if (fileName.AsSpan().IndexOfAny('/', '\\') >= 0)
        {
            upload.Note = $"Kept as '{name}' in '{folderUrl}': file_name is a name only, and a folder is given as folder.";
        }
        else if (name != fileName.Trim())
        {
            upload.Note = $"Kept as '{name}': a name keeps Latin letters, digits, '-', '_' and '.'.";
        }

        return upload;
    }

    /// <summary>The store's library folder, or a folder in it; each name of the path keeps Latin letters, digits, '-' and '_'.</summary>
    public virtual string GetFolderUrl(string storeId, string folder)
    {
        var root = GetLibraryFolder(storeId);
        if (string.IsNullOrWhiteSpace(folder))
        {
            return root;
        }

        var names = folder.Trim().Trim('/').Split('/');
        var path = string.Join('/', names);
        if (names.Length > MaxFolderDepth || path.Length > MaxFolderLength || names.Any(x => x.Length == 0 || x.Any(c => !IsNameCharacter(c) || c == '.')))
        {
            throw new McpException($"folder '{folder}' is not a folder of the store's library: name it with Latin letters, digits, '-' and '_', " +
                $"with '/' between folders, at most {MaxFolderDepth} folders and {MaxFolderLength} characters, such as brand or fonts/headings.");
        }

        return root + "/" + path;
    }

    /// <summary>The name a file is kept under: other characters than Latin letters, digits, '-', '_' and '.' become '-'.</summary>
    public virtual string GetFileName(string fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName))
        {
            throw new McpException("file_name is required: the name to keep the file under, such as logo.png or acme-sans-700.woff2.");
        }

        var name = Path.GetFileName(fileName.Trim().Replace('\\', '/'));
        var cleaned = new StringBuilder(name.Length);
        foreach (var character in name)
        {
            cleaned.Append(IsNameCharacter(character) ? character : '-');
        }

        var result = cleaned.ToString().Trim('-', '.');
        var stem = Path.GetFileNameWithoutExtension(result);
        if (stem.Length == 0 || !stem.Any(char.IsAsciiLetterOrDigit) || Path.GetExtension(result).Length < 2)
        {
            throw new McpException($"file_name '{fileName}' needs a Latin letter or digit and an extension, such as logo.png: a name keeps " +
                "Latin letters, digits, '-', '_' and '.'.");
        }

        if (result.Length > MaxFileNameLength)
        {
            throw new McpException($"file_name '{fileName}' is longer than {MaxFileNameLength} characters: give a shorter name, such as logo.png.");
        }

        return result;
    }

    /// <summary>The largest file a call carries here, and why: the request limit, when it is what sets it.</summary>
    public virtual string DescribeLimit()
    {
        return MaxRequestBytes is { } limit
            ? string.Create(CultureInfo.InvariantCulture, $"This platform takes calls of up to {limit:N0} bytes (MCP:MaxRequestBodySize), ") +
              $"so a call carries a file of up to {FormatSize(MaxCallFileBytes)}; a bigger call is answered with 413."
            : $"This platform sets no limit on a call, so a call carries a file of up to {FormatSize(MaxCallFileBytes)}.";
    }

    // 12 bytes, 245.5 KB, 3.2 MB.
    public static string FormatSize(long bytes)
    {
        return bytes switch
        {
            1 => "1 byte",
            < Kilobyte => $"{bytes} bytes",
            < Megabyte => string.Create(CultureInfo.InvariantCulture, $"{(double)bytes / Kilobyte:0.#} KB"),
            _ => string.Create(CultureInfo.InvariantCulture, $"{(double)bytes / Megabyte:0.#} MB"),
        };
    }

    // The type by the file's first bytes, which its name's extension must match. SVG is never taken: it can carry scripts.
    protected virtual FileKind GetCheckedKind(byte[] file, string name)
    {
        CheckNotEmpty(file);
        if (file.Length > MaxFileBytes)
        {
            throw new McpException(string.Create(CultureInfo.InvariantCulture,
                $"The file has {file.Length:N0} bytes ({FormatSize(file.Length)}); upload_asset takes at most {MaxFileBytes:N0} (10 MB)."));
        }

        var extension = Path.GetExtension(name).TrimStart('.');
        if (extension.Equals("svg", StringComparison.OrdinalIgnoreCase) || extension.Equals("svgz", StringComparison.OrdinalIgnoreCase))
        {
            throw new McpException("SVG files are not taken: an SVG file can carry scripts. Send the image as PNG or WebP.");
        }

        var kind = Kinds.FirstOrDefault(x => x.Matches(file))
            ?? throw new McpException($"'{name}' is not a JPEG, PNG, GIF, WebP or ICO image, nor a WOFF2, WOFF, TTF or OTF font, by its first " +
                "bytes; only these types are taken.");

        if (!kind.Extensions.Contains(extension, StringComparer.OrdinalIgnoreCase))
        {
            throw new McpException($"'{name}' holds a {kind.Name} file by its first bytes: name it .{string.Join(" or .", kind.Extensions)}.");
        }

        return kind;
    }

    private void CheckNotEmpty(byte[] file)
    {
        if (file == null || file.Length == 0)
        {
            throw new McpException("file is empty: send the file's bytes in base64 as file, or its local path as file_path with the client's hook " +
                $"(Site Builder's README, AI agents). {DescribeLimit()}");
        }
    }

    private static string GetLockResource(string storeId) => $"SiteBuilder:Assets:{storeId}";

    private async Task<(string Path, string Outcome, string Note)> KeepAsync(string storeId, string folderUrl, string name, byte[] file,
        CancellationToken cancellationToken)
    {
        var target = await GetTargetAsync(storeId, folderUrl, name, file, cancellationToken);
        if (target.Outcome == Added)
        {
            await SaveAsync(target.Path, file);
        }

        return target;
    }

    /// <summary>
    /// The path to keep the file under. A name that holds other content, or that a page or a Shared Component of the store names, gets
    /// a hash of the content, and the note says why.
    /// </summary>
    protected virtual async Task<(string Path, string Outcome, string Note)> GetTargetAsync(string storeId, string folderUrl, string name, byte[] file,
        CancellationToken cancellationToken)
    {
        var path = $"{folderUrl}/{name}";
        var stored = await GetStoredAsync(path, file, cancellationToken);
        if (stored == true)
        {
            return (path, Unchanged, null);
        }

        if (stored == null && !await IsNamedAsync(storeId, path, cancellationToken))
        {
            return (path, Added, null);
        }

        var (hashedPath, outcome) = await GetHashedTargetAsync(storeId, folderUrl, name, file, cancellationToken);
        var hashedName = Path.GetFileName(hashedPath);
        var note = stored == false
            ? $"A file named '{name}' in this folder holds other content, so this one is kept as '{hashedName}': an upload writes over no file it finds."
            : $"A page or a Shared Component of the store names '{name}' of this folder, which holds no such file, so this one is kept as " +
              $"'{hashedName}': an upload changes nothing a customer sees.";

        return (hashedPath, outcome, note);
    }

    private async Task<(string Path, string Outcome)> GetHashedTargetAsync(string storeId, string folderUrl, string name, byte[] file,
        CancellationToken cancellationToken)
    {
        var hash = Convert.ToHexStringLower(SHA256.HashData(file))[..HashLength];
        var path = $"{folderUrl}/{Path.GetFileNameWithoutExtension(name)}-{hash}{Path.GetExtension(name)}";
        var stored = await GetStoredAsync(path, file, cancellationToken);

        return stored switch
        {
            null when !await IsNamedAsync(storeId, path, cancellationToken) => (path, Added),
            true => (path, Unchanged),
            _ => throw new McpException($"'{name}' and '{Path.GetFileName(path)}' in '{folderUrl}' are both taken, by other files or by " +
                "names a page or a Shared Component gives: upload it under another file_name."),
        };
    }

    // Whether a page or a Shared Component of the store, a draft or a published one, names the file.
    private async Task<bool> IsNamedAsync(string storeId, string path, CancellationToken cancellationToken)
    {
        var result = await assetReferenceService.SearchReferencesAsync(new SiteBuilderAssetReferencesSearchCriteria
        {
            StoreId = storeId,
            AssetUrls = [path],
        }, cancellationToken);

        return result.Results.Any(x => x.ReferencesCount > 0);
    }

    // null when no file is there; whether the file there has this content otherwise.
    private async Task<bool?> GetStoredAsync(string path, byte[] file, CancellationToken cancellationToken)
    {
        var existing = await blobStorageProvider.GetBlobInfoAsync(path);
        if (existing == null)
        {
            return null;
        }

        if (existing.Size != 0 && existing.Size != file.Length)
        {
            return false;
        }

        await using var stream = await blobStorageProvider.OpenReadAsync(path);
        using var content = new MemoryStream();
        await stream.CopyToAsync(content, cancellationToken);

        return content.ToArray().AsSpan().SequenceEqual(file);
    }

    private async Task SaveAsync(string path, byte[] file)
    {
        try
        {
            await using var stream = await blobStorageProvider.OpenWriteAsync(path);
            await stream.WriteAsync(file);
        }
        catch (PlatformException ex)
        {
            // The platform's lists of file extensions (IFileExtensionService), which the asset library checks on write.
            throw new McpException($"The asset library refused the file: {ex.Message}", ex);
        }
    }

    // The link the library gives a stored file, as search_assets and the designer show it. Before the file is written the
    // resolver gives it, escaped; a library path holds no other escaped character than the space of 'Page Builder'.
    private async Task<string> GetUrlAsync(string path)
    {
        var info = await blobStorageProvider.GetBlobInfoAsync(path);

        return string.IsNullOrEmpty(info?.Url) ? blobUrlResolver.GetAbsoluteUrl(path)?.Replace("%20", " ", StringComparison.Ordinal) : info.Url;
    }

    private static bool IsNameCharacter(char character) => char.IsAsciiLetterOrDigit(character) || character is '-' or '_' or '.';

    protected sealed record FileKind(string Name, string[] Extensions, bool Font, FileKind.Check Matches)
    {
        public delegate bool Check(ReadOnlySpan<byte> bytes);
    }
}
