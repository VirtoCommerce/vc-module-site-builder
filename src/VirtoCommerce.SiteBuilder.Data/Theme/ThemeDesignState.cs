using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Newtonsoft.Json.Serialization;
using VirtoCommerce.SiteBuilder.Core.Theme;
using VirtoCommerce.Platform.Core.Common;

namespace VirtoCommerce.SiteBuilder.Data.Theme;

/// <summary>
/// The design of a theme as its storage holds it, in two files: <see cref="ThemeDesignFiles.SourcesFile"/>, the whole folder, and
/// <see cref="ThemeDesignFiles.BuildFile"/>, the CSS built from it. Each is live, and its draft, the "-draft" sibling, replaces it until a
/// publication puts it live; a draft that is <see cref="ThemeTemplateDeletion.Tombstone"/> deletes it. A file that is not the JSON it should
/// be, as a write cut short leaves it, reads as none: the sources are saved, or the CSS built, again.
/// </summary>
public sealed class ThemeDesignState
{
    private const string NameKey = "name";
    private const string FilesKey = "files";
    private const string CssKey = "css";

    private static readonly JsonSerializerSettings SerializerSettings = new()
    {
        ContractResolver = new DefaultContractResolver { NamingStrategy = new CamelCaseNamingStrategy() },
        NullValueHandling = NullValueHandling.Ignore,
        // a version that looks like a date stays the text it is
        DateParseHandling = DateParseHandling.None,
    };

    /// <summary>The design's name; null without a design.</summary>
    public string Name { get; private set; }

    /// <summary>The sources as the designer edits them, by their path in the design's folder: the draft over the live folder.</summary>
    public IDictionary<string, string> Files { get; } = new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>Each draft of the design, deletions included, by the path in the theme folder of the live file it replaces.</summary>
    public IDictionary<string, string> Drafts { get; } = new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>The design's files read that are not what they should be, by their path in the theme folder.</summary>
    public IList<string> DamagedFiles { get; } = new List<string>();

    /// <summary>The CSS built from the sources, its draft over the live file; null before the designer builds it.</summary>
    public string Css { get; private set; }

    public ThemeDesignBuild Build { get; private set; }

    public bool HasDesign => Files.Count > 0;

    public string SourcesHash => HasDesign ? ThemeDesignFiles.ComputeSourcesHash(Files) : null;

    /// <summary>The CSS is there and was built from the sources as they are.</summary>
    public bool IsBuilt =>
        HasDesign && Css != null && Build != null && IsBuildOfSources();

    /// <param name="includeDrafts">False reads the live files only, as a storefront gets them.</param>
    public static Task<ThemeDesignState> ReadAsync(IThemeStorage storage, bool includeDrafts)
    {
        ArgumentNullException.ThrowIfNull(storage);

        return ReadFilesAsync(storage, includeDrafts);
    }

    private static async Task<ThemeDesignState> ReadFilesAsync(IThemeStorage storage, bool includeDrafts)
    {
        var result = new ThemeDesignState();
        result.ReadSources(await result.ReadFileAsync(storage, ThemeDesignFiles.SourcesFile, includeDrafts));
        result.ReadBuild(await result.ReadFileAsync(storage, ThemeDesignFiles.BuildFile, includeDrafts));

        return result;
    }

    /// <summary>
    /// Writes a design file as a draft: none when it is as live, the deletion of the live file for null content, and no draft at all when
    /// there is neither.
    /// </summary>
    /// <returns>Whether the draft changed.</returns>
    /// <exception cref="ThemeValidationException">The storage refused the file.</exception>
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
            await ThemeFileExtensions.WriteAsync(storage, draftFile, expected);
        }

        return true;
    }

    /// <summary>The design's files that have a draft, by their path in the theme folder, without reading them.</summary>
    public static Task<IList<string>> ListDraftsAsync(IThemeStorage storage)
    {
        ArgumentNullException.ThrowIfNull(storage);

        return FindDraftsAsync(storage);
    }

    private static async Task<IList<string>> FindDraftsAsync(IThemeStorage storage)
    {
        var result = new List<string>();
        foreach (var file in new[] { ThemeDesignFiles.SourcesFile, ThemeDesignFiles.BuildFile })
        {
            if (await storage.ExistsAsync(storage.GetDraftPath(file)))
            {
                result.Add(file);
            }
        }

        return result;
    }

    /// <summary>The content of <see cref="ThemeDesignFiles.SourcesFile"/>: the files in the ordinal order of their paths, so the same folder is the same text.</summary>
    public static string SerializeSources(string name, IDictionary<string, string> files)
    {
        ArgumentNullException.ThrowIfNull(files);

        var content = new JObject
        {
            [NameKey] = name,
            [FilesKey] = new JObject(files.OrderBy(x => x.Key, StringComparer.Ordinal).Select(x => new JProperty(x.Key, x.Value))),
        };

        return content.ToString(Formatting.None);
    }

    /// <summary>The content of <see cref="ThemeDesignFiles.BuildFile"/>: the CSS with what it was built from.</summary>
    public static string SerializeBuild(string css, ThemeDesignBuild build)
    {
        ArgumentNullException.ThrowIfNull(build);

        var content = JObject.FromObject(build, JsonSerializer.Create(SerializerSettings));
        content.AddFirst(new JProperty(CssKey, css));

        return content.ToString(Formatting.None);
    }

    /// <summary>The content of a file of <see cref="ThemeDesignFiles.PublishedFolder"/>.</summary>
    public static string SerializePublishedCss(string css) => new JObject { [CssKey] = css }.ToString(Formatting.None);

    /// <summary>The CSS of a file of <see cref="ThemeDesignFiles.PublishedFolder"/>; null for none, or one that is not what it should be.</summary>
    public static string ReadPublishedCss(string content) => ParseObject(content) is { } published ? ThemeJson.GetString(published, CssKey) : null;

    /// <summary>A design file's draft that deletes it: the publication removes the live file.</summary>
    public static bool IsDeletion(string file, string content) =>
        ThemeDesignFiles.IsDesignFile(file) && ThemeTemplateDeletion.IsTombstone(content);

    // the draft, when drafts are read and there is one, else the live file; null for none, a deletion or a file that is not a JSON object
    private async Task<JObject> ReadFileAsync(IThemeStorage storage, string file, bool includeDrafts)
    {
        var draft = includeDrafts ? await storage.ReadAsync(storage.GetDraftPath(file)) : null;
        if (draft != null)
        {
            Drafts[file] = draft;
        }

        var content = draft ?? await storage.ReadAsync(file);
        if (content == null || ThemeTemplateDeletion.IsTombstone(content))
        {
            return null;
        }

        var result = ParseObject(content);
        if (result == null)
        {
            DamagedFiles.Add(file);
        }

        return result;
    }

    private bool IsBuildOfSources() =>
        string.Equals(Build.SourcesHash, SourcesHash, StringComparison.Ordinal) &&
        string.Equals(Build.CssHash, ThemeDesignFiles.ComputeHash(Css), StringComparison.Ordinal);

    private void ReadSources(JObject sources)
    {
        if (sources == null)
        {
            return;
        }

        if (sources[FilesKey] is not JObject files || files.Properties().Any(x => x.Value.Type != JTokenType.String))
        {
            DamagedFiles.Add(ThemeDesignFiles.SourcesFile);
            return;
        }

        Name = ThemeJson.GetString(sources, NameKey);
        foreach (var file in files.Properties())
        {
            Files[file.Name] = (string)file.Value;
        }

        if (Files.Count == 0)
        {
            Name = null;
        }
    }

    private void ReadBuild(JObject build)
    {
        if (build == null)
        {
            return;
        }

        var css = ThemeJson.GetString(build, CssKey);
        var result = AbstractTypeFactory<ThemeDesignBuild>.TryCreateInstance();
        try
        {
            using var reader = build.CreateReader();
            JsonSerializer.Create(SerializerSettings).Populate(reader, result);
        }
        catch (JsonException)
        {
            css = null;
        }

        if (css == null)
        {
            DamagedFiles.Add(ThemeDesignFiles.BuildFile);
            return;
        }

        Css = css;
        Build = result;
    }

    private static JObject ParseObject(string content)
    {
        try
        {
            return content == null ? null : ThemeJson.Parse(content) as JObject;
        }
        catch (JsonReaderException)
        {
            return null;
        }
    }
}
