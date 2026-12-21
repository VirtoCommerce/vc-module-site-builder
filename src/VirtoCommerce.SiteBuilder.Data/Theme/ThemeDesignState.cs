using Newtonsoft.Json;
using Newtonsoft.Json.Serialization;
using VirtoCommerce.SiteBuilder.Core.Theme;
using VirtoCommerce.Platform.Core.Common;

namespace VirtoCommerce.SiteBuilder.Data.Theme;

/// <summary>
/// The design of a theme as its storage holds it, read file by file: each file of <see cref="ThemeDesignFiles.SourcesFolder"/> and
/// <see cref="ThemeDesignFiles.BuildFolder"/> is live, and its draft, the "-draft" sibling, replaces it until a publication puts it live; a
/// draft that is <see cref="ThemeTemplateDeletion.Tombstone"/> deletes it.
/// </summary>
public sealed class ThemeDesignState
{
    private static readonly JsonSerializerSettings SerializerSettings = new()
    {
        ContractResolver = new DefaultContractResolver { NamingStrategy = new CamelCaseNamingStrategy() },
        NullValueHandling = NullValueHandling.Ignore,
    };

    /// <summary>The design's name; null without a design.</summary>
    public string Name { get; private set; }

    /// <summary>The sources as the designer edits them, by their path in the design's folder: the drafts over the live files, the deleted left out.</summary>
    public IDictionary<string, string> Files { get; } = new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>Each draft of the design, deletions included, by the path in the theme folder of the live file it replaces.</summary>
    public IDictionary<string, string> Drafts { get; } = new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>The CSS built from the sources, its draft over the live file; null before the designer builds it.</summary>
    public string Css { get; private set; }

    public ThemeDesignBuild Build { get; private set; }

    public bool HasDesign => Files.Count > 0;

    public string SourcesHash => HasDesign ? ThemeDesignFiles.ComputeSourcesHash(Files) : null;

    /// <summary>The CSS is there and was built from the sources as they are.</summary>
    public bool IsBuilt =>
        HasDesign && Css != null && Build != null &&
        string.Equals(Build.SourcesHash, SourcesHash, StringComparison.Ordinal) &&
        string.Equals(Build.CssHash, ThemeDesignFiles.ComputeHash(Css), StringComparison.Ordinal);

    /// <param name="includeDrafts">False reads the live files only, as a storefront gets them.</param>
    public static async Task<ThemeDesignState> ReadAsync(IThemeStorage storage, bool includeDrafts)
    {
        ArgumentNullException.ThrowIfNull(storage);

        var result = new ThemeDesignState();
        foreach (var path in await ListSourcesAsync(storage))
        {
            if (await result.ReadFileAsync(storage, ThemeDesignFiles.GetStoragePath(path), includeDrafts) is { } content)
            {
                result.Files[path] = content;
            }
        }

        result.Name = ThemeDesignFiles.GetName(result.Files.Keys);
        result.Css = await result.ReadFileAsync(storage, ThemeDesignFiles.BuildCssFile, includeDrafts);
        result.Build = ParseBuild(await result.ReadFileAsync(storage, ThemeDesignFiles.BuildInfoFile, includeDrafts));

        return result;
    }

    /// <summary>
    /// Writes a design file as a draft: none when it is as live, the deletion of the live file for null content, and no draft at all when
    /// there is neither.
    /// </summary>
    /// <returns>Whether the draft changed.</returns>
    public static async Task<bool> WriteDraftAsync(IThemeStorage storage, string file, string content)
    {
        var draftFile = storage.GetDraftPath(file);
        var live = await storage.ReadAsync(file);
        var draft = await storage.ReadAsync(draftFile);

        string expected;
        if (content == null)
        {
            expected = live == null ? null : ThemeTemplateDeletion.Tombstone;
        }
        else
        {
            expected = string.Equals(live, content, StringComparison.Ordinal) ? null : content;
        }

        if (string.Equals(draft, expected, StringComparison.Ordinal))
        {
            return false;
        }

        if (expected == null)
        {
            await storage.RemoveAsync([draftFile]);
        }
        else
        {
            await storage.WriteAsync(draftFile, expected);
        }

        return true;
    }

    /// <summary>The design's files that have a draft, by their path in the theme folder, without reading them.</summary>
    public static async Task<IList<string>> ListDraftsAsync(IThemeStorage storage)
    {
        ArgumentNullException.ThrowIfNull(storage);

        var files = (await ListSourcesAsync(storage))
            .Select(ThemeDesignFiles.GetStoragePath)
            .Concat([ThemeDesignFiles.BuildCssFile, ThemeDesignFiles.BuildInfoFile]);

        var result = new List<string>();
        foreach (var file in files)
        {
            if (await storage.ExistsAsync(storage.GetDraftPath(file)))
            {
                result.Add(file);
            }
        }

        return result;
    }

    public static string SerializeBuild(ThemeDesignBuild build) => JsonConvert.SerializeObject(build, SerializerSettings);

    /// <summary>A design file's draft that deletes it: the publication removes the live file.</summary>
    public static bool IsDeletion(string file, string content) =>
        ThemeDesignFiles.IsDesignFile(file) && ThemeTemplateDeletion.IsTombstone(content);

    /// <summary>The sources the folder holds, live or as a draft, by their path in the design's folder; of every design the presets name.</summary>
    private static async Task<IList<string>> ListSourcesAsync(IThemeStorage storage)
    {
        var presets = await storage.ListFilesAsync(ThemeDesignFiles.GetStoragePath(ThemeDesignFiles.PresetsFolder));
        var names = presets
            .Select(x => ThemeDesignFiles.GetPresetName(storage.GetLivePath(x)))
            .Where(x => x != null)
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToList();

        var paths = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var name in names)
        {
            foreach (var folder in ThemeDesignFiles.GetSourceFolders(name))
            {
                foreach (var fileName in await storage.ListFilesAsync(ThemeDesignFiles.GetStoragePath(folder)))
                {
                    var path = $"{folder}/{storage.GetLivePath(fileName)}";
                    if (ThemeDesignFiles.IsSourcePath(name, path))
                    {
                        paths.Add(path);
                    }
                }
            }
        }

        return paths.ToList();
    }

    // the draft, when drafts are read and there is one, else the live file; null for none or a deletion
    private async Task<string> ReadFileAsync(IThemeStorage storage, string file, bool includeDrafts)
    {
        var draft = includeDrafts ? await storage.ReadAsync(storage.GetDraftPath(file)) : null;
        if (draft != null)
        {
            Drafts[file] = draft;
        }

        var content = draft ?? await storage.ReadAsync(file);

        return ThemeTemplateDeletion.IsTombstone(content) ? null : content;
    }

    private static ThemeDesignBuild ParseBuild(string content)
    {
        if (content == null)
        {
            return null;
        }

        try
        {
            var result = AbstractTypeFactory<ThemeDesignBuild>.TryCreateInstance();
            JsonConvert.PopulateObject(content, result, SerializerSettings);

            return result;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
