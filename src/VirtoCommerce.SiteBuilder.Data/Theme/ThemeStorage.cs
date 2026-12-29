using System.Globalization;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Serialization;
using VirtoCommerce.ContentModule.Core;
using VirtoCommerce.ContentModule.Core.Services;
using VirtoCommerce.SiteBuilder.Core;
using VirtoCommerce.SiteBuilder.Core.Theme;
using VirtoCommerce.SiteBuilder.Data.Validation;
using VirtoCommerce.Platform.Core.Common;

namespace VirtoCommerce.SiteBuilder.Data.Theme;

/// <param name="provider">The storage the theme's folder is in: the builder's root, or the theme folder the package is deployed to.</param>
public class ThemeStorage(IBlobContentStorageProvider provider, IPublishingService publishingService, string themeName) : IThemeStorage
{
    public const string TemplatesFolder = "templates";
    public const string TemplateRulesFile = "config/template_rules.json";
    public const string SectionsFolder = "sections";
    public const string HeaderGroupFile = SectionsFolder + "/header-group.json";
    public const string FooterGroupFile = SectionsFolder + "/footer-group.json";
    public const string BrandFile = "config/brand.json";
    public const string SettingsDataFile = "config/settings_data.json";
    public const string PaletteFile = "config/palette.json";
    public const string DarkPaletteFile = "config/palette.dark.json";
    public const string StylesFile = "config/styles.json";
    public const string CustomSectionsFolder = "custom-sections";
    public const string SnapshotsFolder = "snapshots";
    public const string CurrentPublicationFile = SnapshotsFolder + "/current.json";
    public const string PublicationRecordFileName = "publication.json";
    public const string CatalogsFolder = "catalogs";
    public const string CurrentCatalogFile = CatalogsFolder + "/current.json";

    /// <summary>The folder of the theme's design: its sources, the CSS built from them and the CSS published (<see cref="ThemeDesignFiles"/>).</summary>
    public const string DesignFolder = "design";
    public const int CustomSectionTypeMaxLength = 64;
    public const string CustomSectionTypePrefix = "custom-";
    public const string CustomSectionTypePattern = $"^{CustomSectionTypeName}$";

    private const string CustomSectionTypeName = $"{CustomSectionTypePrefix}[a-z0-9]+(?:-[a-z0-9]+)*";
    private const string FolderType = "folder";
    private const string JsonExtension = ".json";

    private static readonly Regex TemplateKeyPattern = new("\\A(product|category|page)(\\.[a-z0-9]+(?:-[a-z0-9]+)*)?\\z", RegexOptions.None, TimeSpan.FromSeconds(1));

    // .NET's $ also matches before a final line feed
    private static readonly Regex CustomSectionTypeRegex = new($"\\A{CustomSectionTypeName}\\z", RegexOptions.None, TimeSpan.FromSeconds(1));

    private static readonly JsonSerializerSettings SerializerSettings = new()
    {
        ContractResolver = new DefaultContractResolver { NamingStrategy = new CamelCaseNamingStrategy() },
    };

    /// <summary>
    /// The theme's files other than its templates and custom section types. With those, they are all the status lists and a publication reads,
    /// so <see cref="IsThemeFile"/> is the whole set the builder saves: a publisher that reads another file names it here.
    /// </summary>
    public static IReadOnlyList<string> PartFiles { get; } =
        [TemplateRulesFile, HeaderGroupFile, FooterGroupFile, BrandFile, SettingsDataFile, PaletteFile, DarkPaletteFile, StylesFile];

    /// <summary>
    /// The folders the builder keeps under its own root. Of the templates folder, which the theme ships its own templates in, only the JSON files
    /// right in it are the builder's; of the config folder only <see cref="PartFiles"/>.
    /// </summary>
    internal static IReadOnlyList<string> BuilderFolders { get; } = [TemplatesFolder, SectionsFolder, CustomSectionsFolder, SnapshotsFolder, CatalogsFolder, DesignFolder];

    /// <summary>
    /// The templates the storefront has whatever the theme holds: a rule or a page that names one gets it with no theme file, and its built-in
    /// one when the theme's own is deleted.
    /// </summary>
    public static IReadOnlyList<string> BuiltInTemplates { get; } = ["product", "product.b2c", "category", "page"];

    public string ThemeName { get; } = themeName;

    /// <summary>
    /// A file the theme's status lists and a publication reads, by the name they list it under: a part, a template or a custom section type,
    /// valid or not; only such a file is saved, restored or discarded by the builder.
    /// </summary>
    /// <param name="file">The path relative to the theme folder.</param>
    public static bool IsThemeFile(string file) =>
        file != null && (PartFiles.Contains(file, StringComparer.Ordinal) || IsTemplateFile(file) || IsCustomSectionFile(file));

    /// <summary>A file the builder writes, or a draft of one, or a folder of <see cref="BuilderFolders"/>, by its path inside the theme folder.</summary>
    internal static bool IsBuilderPath(string pathInTheme)
    {
        if (pathInTheme == null)
        {
            return false;
        }

        var path = pathInTheme.Trim('/');
        if (path.EndsWith(ModuleConstants.DraftSuffix, StringComparison.Ordinal))
        {
            path = path[..^ModuleConstants.DraftSuffix.Length];
        }

        if (path.StartsWith(TemplatesFolder + "/", StringComparison.Ordinal))
        {
            return GetFileName(path, TemplatesFolder) is { } templateFile && templateFile.EndsWith(JsonExtension, StringComparison.OrdinalIgnoreCase);
        }

        return PartFiles.Contains(path, StringComparer.Ordinal) ||
               BuilderFolders.Any(folder => path == folder || path.StartsWith(folder + "/", StringComparison.Ordinal));
    }

    /// <summary>A file or folder of the content module's themes type that the builder keeps under its own root, as "default/templates/product.json".</summary>
    public static bool IsBuilderContent(string contentType, string path) =>
        string.Equals(contentType, ContentConstants.ContentTypes.Themes, StringComparison.OrdinalIgnoreCase) &&
        SiteBuilderContentPaths.IsInsideAThemeFolder(path ?? string.Empty) &&
        IsBuilderPath(SiteBuilderContentPaths.GetPathInTheme(path));

    /// <summary>One lock per store whatever the case of the id asked for, as a store is found so too.</summary>
    public static string GetLockResource(string storeId) => $"SiteBuilder:Theme:{storeId?.ToLowerInvariant()}";

    /// <summary>The lock's token is cancelled by either a lost lock or a cancelled request.</summary>
    public static bool IsLockLost(CancellationToken lockToken, CancellationToken requestToken) =>
        lockToken.IsCancellationRequested && !requestToken.IsCancellationRequested;

    /// <summary>A file as the designer edits it: its draft, else the live file; null for neither.</summary>
    internal static async Task<string> ReadDraftOrLiveAsync(IThemeStorage storage, string file) =>
        await storage.ReadAsync(storage.GetDraftPath(file)) ?? await storage.ReadAsync(file);

    public static bool IsTemplateKey(string key) => TemplateKeyPattern.IsMatch(key);

    public static bool IsBuiltInTemplate(string key) => BuiltInTemplates.Contains(key, StringComparer.Ordinal);

    public static string GetTemplateFile(string key) => $"{TemplatesFolder}/{key}{JsonExtension}";

    /// <summary>Returns null for a file name that does not name a template.</summary>
    public static string GetTemplateKey(string fileName)
    {
        if (!fileName.EndsWith(JsonExtension, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var key = fileName[..^JsonExtension.Length];

        return IsTemplateKey(key) ? key : null;
    }

    public static bool IsCustomSectionType(string type) =>
        type.Length <= CustomSectionTypeMaxLength && CustomSectionTypeRegex.IsMatch(type);

    /// <summary>
    /// A type meant as a custom section type, valid or not (<see cref="IsCustomSectionType"/> tells which): the catalog leaves the prefix to the
    /// theme's types, so no other section has it.
    /// </summary>
    public static bool HasCustomSectionTypePrefix(string type) =>
        type.StartsWith(CustomSectionTypePrefix, StringComparison.Ordinal);

    public static string GetCustomSectionFile(string type) => $"{CustomSectionsFolder}/{type}{JsonExtension}";

    /// <summary>The file name without .json, valid type or not; null for a file that is not JSON.</summary>
    public static string GetCustomSectionType(string fileName) =>
        fileName.EndsWith(JsonExtension, StringComparison.OrdinalIgnoreCase) ? fileName[..^JsonExtension.Length] : null;

    public virtual string GetPath(string file) => $"{ThemeName}/{file}";

    public virtual string GetDraftPath(string file) => publishingService.GetRelativeDraftUrl(file, true);

    public virtual string GetLivePath(string draftFile) => publishingService.GetRelativeDraftUrl(draftFile, false);

    public virtual async Task<bool> ExistsAsync(string file)
    {
        return await provider.GetBlobInfoAsync(GetPath(file)) != null;
    }

    public virtual async Task<string> ReadAsync(string file)
    {
        if (!await ExistsAsync(file))
        {
            return null;
        }

        await using var stream = await provider.OpenReadAsync(GetPath(file));
        using var reader = new StreamReader(stream);

        return await reader.ReadToEndAsync();
    }

    public virtual async Task WriteAsync(string file, string content)
    {
        await using var stream = await provider.OpenWriteAsync(GetPath(file));
        await using var writer = new StreamWriter(stream);
        await writer.WriteAsync(content);
    }

    public virtual async Task<T> ReadJsonAsync<T>(string file) where T : class
    {
        return DeserializeJson<T>(await ReadAsync(file));
    }

    public virtual Task WriteJsonAsync<T>(string file, T value) where T : class
    {
        return WriteAsync(file, JsonConvert.SerializeObject(value, SerializerSettings));
    }

    public virtual async Task RemoveAsync(IEnumerable<string> files)
    {
        var paths = new List<string>();
        foreach (var file in files)
        {
            // the file system provider throws for a file that is not there, as a live file of a design never published
            if (await ExistsAsync(file))
            {
                paths.Add(GetPath(file));
            }
        }

        if (paths.Count > 0)
        {
            await provider.RemoveAsync([.. paths]);
        }
    }

    public virtual async Task<IList<string>> ListFilesAsync(string folder)
    {
        var result = await provider.SearchAsync(GetPath(folder), null);

        return result.Results.Where(x => x.Type != FolderType).Select(x => x.Name).ToList();
    }

    public virtual async Task<int?> GetCurrentPublicationAsync()
    {
        var pointer = await ReadAsync(CurrentPublicationFile);
        if (pointer == null)
        {
            return null;
        }

        if (GetPublication(DeserializeJson<ThemePublicationPointer>(pointer)) is { } publication)
        {
            return publication;
        }

        foreach (var candidate in (await GetPublicationsAsync()).OrderDescending())
        {
            if (await GetPublicationRecordAsync(candidate) != null)
            {
                return candidate;
            }
        }

        return null;
    }

    public virtual Task SetCurrentPublicationAsync(int publication)
    {
        var pointer = AbstractTypeFactory<ThemePublicationPointer>.TryCreateInstance();
        pointer.Publication = publication;

        return WriteJsonAsync(CurrentPublicationFile, pointer);
    }

    public virtual async Task<int> GetNextPublicationAsync()
    {
        var publications = await GetPublicationsAsync();
        var current = GetPublication(await ReadJsonAsync<ThemePublicationPointer>(CurrentPublicationFile)) ?? 0;

        return publications.Append(current).Max() + 1;
    }

    public virtual async Task<ThemePublicationRecord> GetPublicationRecordAsync(int publication)
    {
        var record = await ReadJsonAsync<ThemePublicationRecord>(GetPublicationRecordPath(publication));

        return string.IsNullOrEmpty(record?.DefaultLanguage) ? null : record;
    }

    public virtual Task WritePublicationRecordAsync(int publication, ThemePublicationRecord record)
    {
        return WriteJsonAsync(GetPublicationRecordPath(publication), record);
    }

    public virtual Task<string> ReadSnapshotAsync(int publication, string language)
    {
        return ReadAsync(GetSnapshotPath(publication, language));
    }

    public virtual Task WriteSnapshotAsync(int publication, string language, string content)
    {
        return WriteAsync(GetSnapshotPath(publication, language), content);
    }

    public virtual async Task RemovePublicationAsync(int publication)
    {
        var folder = GetPublicationFolder(publication);
        var files = await ListFilesAsync(folder);

        // exact files only: removing a folder by its path also takes "220" with "22" on some blob providers
        await RemoveAsync(files.OrderBy(x => x != PublicationRecordFileName).Select(x => $"{folder}/{x}"));
    }

    protected virtual string GetPublicationFolder(int publication) =>
        $"{SnapshotsFolder}/{publication.ToString(CultureInfo.InvariantCulture)}";

    protected virtual string GetSnapshotPath(int publication, string language) => $"{GetPublicationFolder(publication)}/{language}.json";

    protected virtual string GetPublicationRecordPath(int publication) => $"{GetPublicationFolder(publication)}/{PublicationRecordFileName}";

    public virtual async Task<IList<string>> ListFoldersAsync(string folder)
    {
        var result = await provider.SearchAsync(GetPath(folder), null);

        return result.Results.Where(x => x.Type == FolderType).Select(x => x.Name).ToList();
    }

    protected virtual async Task<IList<int>> GetPublicationsAsync()
    {
        var folders = await ListFoldersAsync(SnapshotsFolder);

        return folders
            .Select(x => int.TryParse(x, NumberStyles.None, CultureInfo.InvariantCulture, out var publication) ? publication : 0)
            .Where(x => x > 0)
            .ToList();
    }

    protected virtual T DeserializeJson<T>(string content) where T : class
    {
        if (content == null)
        {
            return null;
        }

        try
        {
            var result = AbstractTypeFactory<T>.TryCreateInstance();
            JsonConvert.PopulateObject(content, result, SerializerSettings);

            return result;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static bool IsTemplateFile(string file) =>
        GetFileName(file, TemplatesFolder) is { } fileName && GetTemplateKey(fileName) is { } key && GetTemplateFile(key) == file;

    private static bool IsCustomSectionFile(string file) =>
        GetFileName(file, CustomSectionsFolder) is { } fileName && GetCustomSectionType(fileName) is { } type && GetCustomSectionFile(type) == file;

    /// <summary>The name of a file right in the folder, as the folder's listing gives it; null for a file anywhere else.</summary>
    private static string GetFileName(string file, string folder)
    {
        var prefix = folder + "/";

        return file.StartsWith(prefix, StringComparison.Ordinal) && file.IndexOf('/', prefix.Length) < 0 ? file[prefix.Length..] : null;
    }

    private static int? GetPublication(ThemePublicationPointer pointer) => pointer?.Publication > 0 ? pointer.Publication : null;
}
