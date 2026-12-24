using System.Diagnostics.CodeAnalysis;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Newtonsoft.Json.Serialization;
using VirtoCommerce.SiteBuilder.Core.Theme;
using VirtoCommerce.Platform.Core.Common;

namespace VirtoCommerce.SiteBuilder.Data.Theme;

/// <summary>
/// One own design of a theme as its storage holds it, in the three files of its folder: <see cref="ThemeDesignFiles.MetaFileName"/>, what the
/// owner calls it, <see cref="ThemeDesignFiles.SourcesFileName"/>, the whole folder, and <see cref="ThemeDesignFiles.BuildFileName"/>, the CSS
/// built from it. Each is live, and its draft, the "-draft" sibling, replaces it until a publication puts it live; a draft that is
/// <see cref="ThemeTemplateDeletion.Tombstone"/> deletes it. A file that is not the JSON it should be, as a write cut short leaves it, reads as
/// none: the sources are saved, or the CSS built, again.
/// </summary>
public sealed class ThemeDesignState
{
    private const string NameKey = "name";
    private const string DefaultKey = "default";
    private const string TitleKey = "title";
    private const string BaseKey = "base";
    private const string CreatedKey = "created";
    private const string DeletedKey = "deleted";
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

    private ThemeDesignState(string name)
    {
        Name = name;
    }

    /// <summary>The design's name, its folder's: it never changes, as the design's CSS is scoped to it.</summary>
    public string Name { get; }

    /// <summary>The name the owner gave the design, as "Acme spring"; null when it has none, as a design an agent made.</summary>
    public string Title { get; private set; }

    /// <summary>The built-in design the design was made from, as "soft"; null when it is not known.</summary>
    public string Base { get; private set; }

    /// <summary>When the design was made, in ISO 8601 UTC; null when it is not known.</summary>
    public string Created { get; private set; }

    /// <summary>Deleted since the last publication, which removes the folder; until then it can be brought back.</summary>
    public bool IsDeleted { get; private set; }

    /// <summary>The sources as the designer edits them, by their path in the design's folder: the draft over the live folder.</summary>
    public IDictionary<string, string> Files { get; } = new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>Each draft of the design, deletions included, by the path in the theme folder of the live file it replaces.</summary>
    public IDictionary<string, string> Drafts { get; } = new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>The design's files that are live, by their path in the theme folder.</summary>
    public ISet<string> LiveFiles { get; } = new HashSet<string>(StringComparer.Ordinal);

    /// <summary>The design's files read that are not what they should be, by their path in the theme folder.</summary>
    public IList<string> DamagedFiles { get; } = new List<string>();

    /// <summary>The CSS built from the sources, its draft over the live file; null before the designer builds it.</summary>
    public string Css { get; private set; }

    public ThemeDesignBuild Build { get; private set; }

    public bool HasDesign => Files.Count > 0;

    /// <summary>A design the store can show and the designer edit: one with sources, not deleted.</summary>
    public bool IsActive => HasDesign && !IsDeleted;

    /// <summary>Its sources are cut short or missing, so there is nothing of it to show: it can only be deleted, or its sources saved again.</summary>
    public bool IsBroken => !HasDesign && !IsDeleted;

    /// <summary>A publication put the design's sources live.</summary>
    public bool IsLive => LiveFiles.Contains(ThemeDesignFiles.GetSourcesFile(Name));

    public bool HasDraft => Drafts.Count > 0;

    /// <summary>Each file the folder holds, live or as a draft, by its path in the theme folder: what a publication removes with the design.</summary>
    public IEnumerable<string> StoredFiles => LiveFiles.Union(Drafts.Keys, StringComparer.Ordinal);

    public string SourcesHash => HasDesign ? ThemeDesignFiles.ComputeSourcesHash(Files) : null;

    /// <summary>The CSS is there and was built from the sources as they are.</summary>
    public bool IsBuilt => IsBuiltFrom(SourcesHash);

    /// <summary>The CSS is there and was built from the sources of <paramref name="sourcesHash"/>.</summary>
    public bool IsBuiltFrom(string sourcesHash) =>
        HasDesign && Css != null && Build != null && IsBuildOf(sourcesHash);

    /// <summary>The content of the design's <see cref="ThemeDesignFiles.MetaFileName"/> with another title, or deleted or not.</summary>
    public string SerializeMeta(string title = null, bool? deleted = null) =>
        SerializeMeta(title ?? Title, Base, Created, deleted ?? IsDeleted);

    /// <param name="includeDrafts">False reads the live files only, as a storefront gets them.</param>
    /// <param name="read">Reads a file by its path in the theme folder, its draft when the second argument is true; null for none.</param>
    public static Task<ThemeDesignState> ReadAsync(string name, bool includeDrafts, Func<string, bool, Task<string>> read)
    {
        ArgumentNullException.ThrowIfNull(read);

        return ReadFilesAsync(name, includeDrafts, read);
    }

    private static async Task<ThemeDesignState> ReadFilesAsync(string name, bool includeDrafts, Func<string, bool, Task<string>> read)
    {
        var result = new ThemeDesignState(name);
        result.ReadMeta(await result.ReadFileAsync(read, ThemeDesignFiles.GetMetaFile(name), includeDrafts));
        result.ReadSources(await result.ReadFileAsync(read, ThemeDesignFiles.GetSourcesFile(name), includeDrafts));
        result.ReadBuild(await result.ReadFileAsync(read, ThemeDesignFiles.GetBuildFile(name), includeDrafts));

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

        var expected = GetDraft(live, content);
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

    /// <summary>The draft that makes <paramref name="content"/> of a file live as <paramref name="live"/>: none when they are the same.</summary>
    public static string GetDraft(string live, string content)
    {
        if (content == null)
        {
            return live == null ? null : ThemeTemplateDeletion.Tombstone;
        }

        return string.Equals(live, content, StringComparison.Ordinal) ? null : content;
    }

    /// <summary>The content of <see cref="ThemeDesignFiles.MetaFileName"/>: only what the design has, "deleted" only when it is.</summary>
    public static string SerializeMeta(string title, string baseDesign, string created, bool deleted = false)
    {
        var content = new JObject();
        if (title != null)
        {
            content[TitleKey] = title;
        }

        if (baseDesign != null)
        {
            content[BaseKey] = baseDesign;
        }

        if (created != null)
        {
            content[CreatedKey] = created;
        }

        if (deleted)
        {
            content[DeletedKey] = true;
        }

        return content.ToString(Formatting.None);
    }

    /// <summary>
    /// The content of <see cref="ThemeDesignFiles.SourcesFileName"/>: the files in the ordinal order of their paths, so the same folder is the
    /// same text.
    /// </summary>
    public static string SerializeSources(IDictionary<string, string> files)
    {
        ArgumentNullException.ThrowIfNull(files);

        return new JObject
        {
            [FilesKey] = new JObject(files.OrderBy(x => x.Key, StringComparer.Ordinal).Select(x => new JProperty(x.Key, x.Value))),
        }.ToString(Formatting.None);
    }

    /// <summary>The content of <see cref="ThemeDesignFiles.ChoiceFile"/>.</summary>
    public static string SerializeChoice(string name) => new JObject { [NameKey] = name }.ToString(Formatting.None);

    /// <summary>The content of <see cref="ThemeDesignFiles.ChoiceFile"/> that chooses the storefront's default, which has no name.</summary>
    public static string SerializeDefaultChoice() => new JObject { [DefaultKey] = true }.ToString(Formatting.None);

    /// <summary>The name in the content of <see cref="ThemeDesignFiles.ChoiceFile"/>; null for none, the storefront's default or one that is not a design's name.</summary>
    /// <param name="isDefault">True when the content chooses the storefront's default.</param>
    public static string ReadChoice(string content, out bool isDefault, out bool damaged)
    {
        isDefault = false;
        damaged = false;
        if (content == null || ThemeTemplateDeletion.IsTombstone(content))
        {
            return null;
        }

        var choice = ParseObject(content);
        if (choice is { Count: 1 } && choice[DefaultKey] is JValue { Value: true })
        {
            isDefault = true;
            return null;
        }

        var name = choice == null ? null : ThemeJson.GetString(choice, NameKey);
        if (!ThemeDesignFiles.IsBuiltInName(name) && !ThemeDesignFiles.IsName(name))
        {
            damaged = true;
            return null;
        }

        return name;
    }

    /// <summary>The content of <see cref="ThemeDesignFiles.BuildFileName"/>: the CSS with what it was built from.</summary>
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

    /// <summary>The content of a design file is a deletion or the JSON object it should be, and not one a write cut short left.</summary>
    public static bool IsWhole(string content) => ThemeTemplateDeletion.IsTombstone(content) || ParseObject(content) != null;

    /// <summary>
    /// What <see cref="ThemeDesignFiles.LegacySourcesFile"/> held: <c>{ "name", "title", "base", "files" }</c>; null for none, a deletion or
    /// one that is not what it should be.
    /// </summary>
    public static (string Name, string Title, string Base, IDictionary<string, string> Files)? ReadLegacySources(string content)
    {
        if (content == null || ThemeTemplateDeletion.IsTombstone(content))
        {
            return null;
        }

        if (ParseObject(content) is not { } sources ||
            ReadFiles(sources) is not { Count: > 0 } files || ThemeJson.GetString(sources, NameKey) is not { } name || !ThemeDesignFiles.IsName(name))
        {
            return null;
        }

        return (name, ThemeJson.GetString(sources, TitleKey), ThemeJson.GetString(sources, BaseKey), files);
    }

    /// <summary>What <see cref="ThemeDesignFiles.LegacyDeletedFile"/> kept: the content of the two legacy files; nulls for none.</summary>
    public static (string Sources, string Build) ReadLegacyDeleted(string content) =>
        ParseObject(content) is { } deleted ? (ThemeJson.GetString(deleted, SourcesKey), ThemeJson.GetString(deleted, BuildKey)) : (null, null);

    // the draft, when drafts are read and there is one, else the live file; null for none, a deletion or a file that is not a JSON object
    private async Task<JObject> ReadFileAsync(Func<string, bool, Task<string>> read, string file, bool includeDrafts)
    {
        var draft = includeDrafts ? await read(file, true) : null;
        if (draft != null)
        {
            Drafts[file] = draft;
        }

        var live = await read(file, false);
        if (live != null)
        {
            LiveFiles.Add(file);
        }

        var content = draft ?? live;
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

    private void ReadMeta(JObject meta)
    {
        if (meta == null)
        {
            return;
        }

        Title = ThemeJson.GetString(meta, TitleKey);
        Base = ThemeJson.GetString(meta, BaseKey);
        Created = ThemeJson.GetString(meta, CreatedKey);
        IsDeleted = meta[DeletedKey] is JValue { Type: JTokenType.Boolean } deleted && (bool)deleted;
    }

    private bool IsBuildOf(string sourcesHash) =>
        string.Equals(Build.SourcesHash, sourcesHash, StringComparison.Ordinal) &&
        string.Equals(Build.CssHash, ThemeDesignFiles.ComputeHash(Css), StringComparison.Ordinal);

    private void ReadSources(JObject sources)
    {
        if (sources == null)
        {
            return;
        }

        if (ReadFiles(sources) is not { } files)
        {
            DamagedFiles.Add(ThemeDesignFiles.GetSourcesFile(Name));
            return;
        }

        foreach (var (path, content) in files)
        {
            Files[path] = content;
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
            DamagedFiles.Add(ThemeDesignFiles.GetBuildFile(Name));
            return;
        }

        Css = css;
        Build = result;
    }

    [SuppressMessage("Major Code Smell", "S1168:Empty arrays and collections should be returned instead of null",
        Justification = "null means the file holds no folder and is damaged; an empty folder is a design without sources.")]
    private static Dictionary<string, string> ReadFiles(JObject sources)
    {
        if (sources[FilesKey] is not JObject files || files.Properties().Any(x => x.Value.Type != JTokenType.String))
        {
            return null;
        }

        return files.Properties().ToDictionary(x => x.Name, x => (string)x.Value, StringComparer.Ordinal);
    }

    [SuppressMessage("Major Code Smell", "S1168:Empty arrays and collections should be returned instead of null",
        Justification = "null means there is no content or it is not a JSON object; an empty object is a valid, empty file.")]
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
