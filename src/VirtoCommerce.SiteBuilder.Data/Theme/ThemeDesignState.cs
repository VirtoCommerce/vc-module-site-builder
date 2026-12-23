using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Newtonsoft.Json.Serialization;
using VirtoCommerce.SiteBuilder.Core.Theme;
using VirtoCommerce.Platform.Core.Common;

namespace VirtoCommerce.SiteBuilder.Data.Theme;

/// <summary>
/// The design of a theme as its storage holds it, in three files: <see cref="ThemeDesignFiles.SourcesFile"/>, the whole folder,
/// <see cref="ThemeDesignFiles.BuildFile"/>, the CSS built from it, and <see cref="ThemeDesignFiles.ChoiceFile"/>, the design the store shows.
/// Each is live, and its draft, the "-draft" sibling, replaces it until a publication puts it live; a draft that is
/// <see cref="ThemeTemplateDeletion.Tombstone"/> deletes it. A file that is not the JSON it should be, as a write cut short leaves it, reads as
/// none: the sources are saved, or the CSS built, again.
/// </summary>
public sealed class ThemeDesignState
{
    private const string NameKey = "name";
    private const string TitleKey = "title";
    private const string BaseKey = "base";
    private const string FilesKey = "files";
    private const string CssKey = "css";
    private const string SourcesKey = "sources";
    private const string BuildKey = "build";

    private static readonly JsonSerializerSettings SerializerSettings = new()
    {
        ContractResolver = new DefaultContractResolver { NamingStrategy = new CamelCaseNamingStrategy() },
        NullValueHandling = NullValueHandling.Ignore,
        // a version that looks like a date stays the text it is
        DateParseHandling = DateParseHandling.None,
    };

    /// <summary>The design's name; null without a design.</summary>
    public string Name { get; private set; }

    /// <summary>The name the owner gave the design, as "Acme spring"; null when it has none, as a design an agent made.</summary>
    public string Title { get; private set; }

    /// <summary>The built-in design the design was made from, as "soft"; null when it is not known.</summary>
    public string Base { get; private set; }

    /// <summary>The name in <see cref="ThemeDesignFiles.ChoiceFile"/>, its draft over the live file; null without the file.</summary>
    public string Choice { get; private set; }

    /// <summary>The design the store shows instead of its own: the built-in one chosen; null when the own design shows, or the storefront's default.</summary>
    public string BuiltInChoice => ThemeDesignFiles.IsBuiltInName(Choice) ? Choice : null;

    /// <summary>The own design deleted since the last publication, which can be brought back; null for none.</summary>
    public ThemeDesignState Deleted { get; private set; }

    /// <summary>The content of <see cref="ThemeDesignFiles.DeletedFile"/>; null without the file.</summary>
    public string DeletedContent { get; private set; }

    /// <summary>The content of the sources and the build as they are read, draft or live, which a deletion keeps to bring them back.</summary>
    public string SourcesContent { get; private set; }

    public string BuildContent { get; private set; }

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
        HasDesign && Css != null && Build != null &&
        string.Equals(Build.SourcesHash, SourcesHash, StringComparison.Ordinal) &&
        string.Equals(Build.CssHash, ThemeDesignFiles.ComputeHash(Css), StringComparison.Ordinal);

    /// <param name="includeDrafts">False reads the live files only, as a storefront gets them.</param>
    public static async Task<ThemeDesignState> ReadAsync(IThemeStorage storage, bool includeDrafts)
    {
        ArgumentNullException.ThrowIfNull(storage);

        var result = new ThemeDesignState();
        result.ReadSources(await result.ReadFileAsync(storage, ThemeDesignFiles.SourcesFile, includeDrafts));
        result.ReadBuild(await result.ReadFileAsync(storage, ThemeDesignFiles.BuildFile, includeDrafts));
        result.ReadChoice(await result.ReadFileAsync(storage, ThemeDesignFiles.ChoiceFile, includeDrafts));
        if (result.HasDesign)
        {
            result.SourcesContent = SerializeSources(result.Name, result.Files, result.Title, result.Base);
            result.BuildContent = result.Css == null ? null : SerializeBuild(result.Css, result.Build);
        }

        // only the designer brings a deleted design back
        if (includeDrafts)
        {
            result.DeletedContent = await storage.ReadAsync(ThemeDesignFiles.DeletedFile);
            result.Deleted = ReadDeleted(result.DeletedContent);
        }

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
    public static async Task<IList<string>> ListDraftsAsync(IThemeStorage storage)
    {
        ArgumentNullException.ThrowIfNull(storage);

        var result = new List<string>();
        foreach (var file in new[] { ThemeDesignFiles.SourcesFile, ThemeDesignFiles.BuildFile, ThemeDesignFiles.ChoiceFile })
        {
            if (await storage.ExistsAsync(storage.GetDraftPath(file)))
            {
                result.Add(file);
            }
        }

        return result;
    }

    /// <summary>
    /// The content of <see cref="ThemeDesignFiles.SourcesFile"/>: the files in the ordinal order of their paths, so the same folder is the same
    /// text; a title and a base only when the design has them.
    /// </summary>
    public static string SerializeSources(string name, IDictionary<string, string> files, string title = null, string baseDesign = null)
    {
        ArgumentNullException.ThrowIfNull(files);

        var content = new JObject { [NameKey] = name };
        if (title != null)
        {
            content[TitleKey] = title;
        }

        if (baseDesign != null)
        {
            content[BaseKey] = baseDesign;
        }

        content[FilesKey] = new JObject(files.OrderBy(x => x.Key, StringComparer.Ordinal).Select(x => new JProperty(x.Key, x.Value)));

        return content.ToString(Formatting.None);
    }

    /// <summary>The content of <see cref="ThemeDesignFiles.ChoiceFile"/>.</summary>
    public static string SerializeChoice(string name) => new JObject { [NameKey] = name }.ToString(Formatting.None);

    /// <summary>The content of <see cref="ThemeDesignFiles.DeletedFile"/>: the design's two files as they were; a build only when it was built.</summary>
    public static string SerializeDeleted(string sources, string build)
    {
        var content = new JObject { [SourcesKey] = sources };
        if (build != null)
        {
            content[BuildKey] = build;
        }

        return content.ToString(Formatting.None);
    }

    /// <summary>The content of the sources and the build a deletion kept; nulls for a file that is not what it should be.</summary>
    public static (string Sources, string Build) ReadDeletedFiles(string content) =>
        ParseObject(content) is { } deleted ? (ThemeJson.GetString(deleted, SourcesKey), ThemeJson.GetString(deleted, BuildKey)) : (null, null);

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
        Title = ThemeJson.GetString(sources, TitleKey);
        Base = ThemeJson.GetString(sources, BaseKey);
        foreach (var file in files.Properties())
        {
            Files[file.Name] = (string)file.Value;
        }

        if (Files.Count == 0)
        {
            Name = null;
            Title = null;
            Base = null;
        }
    }

    // the design kept by a deletion, read as the files it kept; null when it is not one
    private static ThemeDesignState ReadDeleted(string content)
    {
        var (sources, build) = ReadDeletedFiles(content);
        if (sources == null)
        {
            return null;
        }

        var result = new ThemeDesignState();
        result.ReadSources(ParseObject(sources));
        result.ReadBuild(ParseObject(build));

        return result.HasDesign ? result : null;
    }

    private void ReadChoice(JObject choice)
    {
        var name = choice == null ? null : ThemeJson.GetString(choice, NameKey);
        if (choice != null && !ThemeDesignFiles.IsBuiltInName(name) && !ThemeDesignFiles.IsName(name))
        {
            DamagedFiles.Add(ThemeDesignFiles.ChoiceFile);
            return;
        }

        Choice = name;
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
