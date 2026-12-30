using VirtoCommerce.SiteBuilder.Core.Theme;

namespace VirtoCommerce.SiteBuilder.Data.Theme;

/// <summary>
/// The designs of a theme as its storage holds them: each own design in its folder (<see cref="ThemeDesignState"/>), and the design the store
/// shows in <see cref="ThemeDesignFiles.ChoiceFile"/>, its draft over the live file.
/// </summary>
public sealed class ThemeDesigns
{
    private ThemeDesigns()
    {
    }

    /// <summary>
    /// The design the store is to show, its draft over the live file: a built-in design, as "soft", or an own one; null for the storefront's
    /// default, which the store shows until a design is chosen, whatever own designs it has.
    /// </summary>
    public string Choice { get; private set; }

    /// <summary>The design the store shows by the live file alone; null for the storefront's default.</summary>
    public string LiveChoice { get; private set; }

    /// <summary>The theme's own designs, deleted ones too, the oldest first.</summary>
    public IList<ThemeDesignState> Designs { get; } = new List<ThemeDesignState>();

    /// <summary>The drafts of the choice and of every own design, by the path in the theme folder of the live file each replaces.</summary>
    public IDictionary<string, string> Drafts { get; } = new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>The choice when it is not what it should be, by its path in the theme folder.</summary>
    public IList<string> DamagedFiles { get; } = new List<string>();

    /// <summary>The files whose drafts a call changed, by their path in the theme folder: its event names them once the theme lock is released.</summary>
    internal IList<string> ChangedFiles { get; } = new List<string>();

    /// <summary>The own designs the store can show and the designer edit.</summary>
    public IEnumerable<ThemeDesignState> Active => Designs.Where(x => x.IsActive);

    /// <summary>The own design the store shows; null when it shows a built-in one or the storefront's default.</summary>
    public ThemeDesignState Shown => Find(Choice) is { IsActive: true } chosen ? chosen : null;

    /// <summary>
    /// The built-in design the store shows; null when it shows an own one or the storefront's default. A deleted design chosen shows its base
    /// until another is chosen.
    /// </summary>
    public string ShownBuiltIn
    {
        get
        {
            if (ThemeDesignFiles.IsBuiltInName(Choice))
            {
                return Choice;
            }

            return Choice != null && Find(Choice) is { IsActive: false } chosen && ThemeDesignFiles.IsBuiltInName(chosen.Base) ? chosen.Base : null;
        }
    }

    /// <summary>The design the store shows, a built-in one, as "soft", or an own one by its name; null for the storefront's default.</summary>
    public string ShownName => ShownBuiltIn ?? Shown?.Name;

    /// <summary>The own design chosen and deleted since; null when the one chosen stands.</summary>
    public string DeletedChoice => Find(Choice) is { IsDeleted: true } chosen ? chosen.Name : null;

    /// <summary>
    /// The design the store shows now, by the live files alone: a built-in one, as "soft", or an own one by its name; null for the storefront's
    /// default. A publication removes deleted designs, so a live one is never deleted.
    /// </summary>
    public string LiveShown
    {
        get
        {
            if (ThemeDesignFiles.IsBuiltInName(LiveChoice))
            {
                return LiveChoice;
            }

            return Find(LiveChoice) is { IsLive: true } live ? live.Name : null;
        }
    }

    /// <summary>The own design a request that names none is of: the one the store shows, else the only one there is; null for neither.</summary>
    public ThemeDesignState Default => Shown ?? Only;

    /// <summary>The theme's own design when it has one only; null for none or several.</summary>
    public ThemeDesignState Only
    {
        get
        {
            var active = Active.ToList();

            return active.Count == 1 ? active[0] : null;
        }
    }

    /// <summary><see cref="ShownName"/> once the own design of <paramref name="name"/> can be shown, as after a save, a reset or a restore.</summary>
    internal string GetShownWith(string name) => string.Equals(Choice, name, StringComparison.Ordinal) ? name : ShownName;

    public ThemeDesignState Find(string name) => name == null ? null : Designs.FirstOrDefault(x => string.Equals(x.Name, name, StringComparison.Ordinal));

    /// <param name="includeDrafts">False reads the live files only, as a storefront gets them.</param>
    public static Task<ThemeDesigns> ReadAsync(IThemeStorage storage, bool includeDrafts)
    {
        ArgumentNullException.ThrowIfNull(storage);

        return ReadCoreAsync(storage, includeDrafts);
    }

    private static async Task<ThemeDesigns> ReadCoreAsync(IThemeStorage storage, bool includeDrafts)
    {
        var result = await ReadChoiceAsync(storage, includeDrafts);
        result.AddDesigns(await ReadDesignsAsync(storage, await ListNamesAsync(storage), includeDrafts));

        return result;
    }

    /// <summary>
    /// The choice with only the designs an answer about one of them needs: the one of <paramref name="name"/> and the one chosen. For null and
    /// a choice that shows no own design, the answer depends on which others there are, so it reads all of them.
    /// </summary>
    /// <param name="name">Null for <see cref="Default"/>.</param>
    public static Task<ThemeDesigns> ReadForAsync(IThemeStorage storage, string name)
    {
        ArgumentNullException.ThrowIfNull(storage);

        return ReadForCoreAsync(storage, name);
    }

    private static async Task<ThemeDesigns> ReadForCoreAsync(IThemeStorage storage, string name)
    {
        var result = await ReadChoiceAsync(storage, includeDrafts: true);
        var names = new[] { name, result.Choice }.Where(ThemeDesignFiles.IsName).Distinct(StringComparer.Ordinal);
        result.AddDesigns(await ReadDesignsAsync(storage, names, includeDrafts: true));

        return name != null || result.Shown != null ? result : await ReadCoreAsync(storage, includeDrafts: true);
    }

    /// <summary>What <see cref="ShownName"/> needs and no more: the choice and the own design it names.</summary>
    public static Task<ThemeDesigns> ReadForShownNameAsync(IThemeStorage storage)
    {
        ArgumentNullException.ThrowIfNull(storage);

        return ReadForShownNameCoreAsync(storage);
    }

    private static async Task<ThemeDesigns> ReadForShownNameCoreAsync(IThemeStorage storage)
    {
        var result = await ReadChoiceAsync(storage, includeDrafts: true);
        if (ThemeDesignFiles.IsName(result.Choice))
        {
            result.AddDesigns(await ReadDesignsAsync(storage, [result.Choice], includeDrafts: true));
        }

        return result;
    }

    /// <summary>The own design of <paramref name="name"/> alone; null when the theme has none.</summary>
    /// <param name="includeDrafts">False reads the live files only, as a storefront gets them.</param>
    public static Task<ThemeDesignState> ReadOneAsync(IThemeStorage storage, string name, bool includeDrafts)
    {
        ArgumentNullException.ThrowIfNull(storage);

        return ReadOneCoreAsync(storage, name, includeDrafts);
    }

    private static async Task<ThemeDesignState> ReadOneCoreAsync(IThemeStorage storage, string name, bool includeDrafts) =>
        ThemeDesignFiles.IsName(name) ? (await ReadDesignsAsync(storage, [name], includeDrafts)).FirstOrDefault() : null;

    /// <summary>The designs after a write of <paramref name="files"/>: those are read again with their drafts, the other designs stay as read.</summary>
    /// <param name="files">The files written, by the path in the theme folder of the live file.</param>
    public Task<ThemeDesigns> ReadAgainAsync(IThemeStorage storage, IEnumerable<string> files)
    {
        ArgumentNullException.ThrowIfNull(storage);
        ArgumentNullException.ThrowIfNull(files);

        return ReadAgainCoreAsync(storage, files);
    }

    private async Task<ThemeDesigns> ReadAgainCoreAsync(IThemeStorage storage, IEnumerable<string> files)
    {
        var names = files.Select(ThemeDesignFiles.GetNameOfFile).Where(x => x != null).ToHashSet(StringComparer.Ordinal);
        var result = await ReadChoiceAsync(storage, includeDrafts: true);
        var written = await ReadDesignsAsync(storage, names, includeDrafts: true);
        result.AddDesigns(Designs.Where(x => !names.Contains(x.Name)).Concat(written));

        return result;
    }

    /// <summary>The designs as they are once <paramref name="design"/> is deleted, for a dry run.</summary>
    internal ThemeDesigns WithDeleted(ThemeDesignState design)
    {
        var result = new ThemeDesigns { Choice = Choice, LiveChoice = LiveChoice };
        result.AddDesigns(Designs.Select(x => x == design ? x.AsDeleted() : x));

        return result;
    }

    /// <summary>The designs as they are once the design of <paramref name="name"/> is chosen, for a dry run.</summary>
    /// <param name="name">Null for the storefront's default.</param>
    internal ThemeDesigns WithChoice(string name)
    {
        var result = new ThemeDesigns { Choice = name, LiveChoice = LiveChoice };
        result.AddDesigns(Designs);

        return result;
    }

    private static async Task<ThemeDesigns> ReadChoiceAsync(IThemeStorage storage, bool includeDrafts)
    {
        var result = new ThemeDesigns();
        result.ReadChoice(includeDrafts ? await storage.ReadAsync(storage.GetDraftPath(ThemeDesignFiles.ChoiceFile)) : null,
            await storage.ReadAsync(ThemeDesignFiles.ChoiceFile));

        return result;
    }

    private static async Task<List<string>> ListNamesAsync(IThemeStorage storage) =>
        (await storage.ListFoldersAsync(ThemeStorage.DesignFolder)).Where(ThemeDesignFiles.IsName).Distinct(StringComparer.Ordinal).ToList();

    private static async Task<List<ThemeDesignState>> ReadDesignsAsync(IThemeStorage storage, IEnumerable<string> names, bool includeDrafts)
    {
        // each design is a few reads: the designs are read at once
        var designs = await Task.WhenAll(names.Select(name =>
            ThemeDesignState.ReadAsync(name, includeDrafts, (file, draft) => storage.ReadAsync(draft ? storage.GetDraftPath(file) : file))));

        // a folder a publication emptied, as a file system keeps it, holds no design
        return designs.Where(x => x.StoredFiles.Any()).ToList();
    }

    private void AddDesigns(IEnumerable<ThemeDesignState> designs)
    {
        foreach (var design in designs.OrderBy(x => x.Created ?? string.Empty, StringComparer.Ordinal).ThenBy(x => x.Name, StringComparer.Ordinal))
        {
            Designs.Add(design);
            foreach (var (file, draft) in design.Drafts)
            {
                Drafts[file] = draft;
            }
        }
    }

    /// <summary>The design files that have a draft, by the path in the theme folder of the live file each replaces, reading as few as it can.</summary>
    public static Task<IList<string>> ListDraftsAsync(IThemeStorage storage)
    {
        ArgumentNullException.ThrowIfNull(storage);

        return ListDraftsCoreAsync(storage);
    }

    private static async Task<IList<string>> ListDraftsCoreAsync(IThemeStorage storage)
    {
        var result = new List<string>();
        var files = (await storage.ListFilesAsync(ThemeStorage.DesignFolder)).ToHashSet(StringComparer.Ordinal);
        if (files.Contains(GetFileName(storage.GetDraftPath(ThemeDesignFiles.ChoiceFile))))
        {
            result.Add(ThemeDesignFiles.ChoiceFile);
        }

        // the folders are listed at once
        var names = (await ListNamesAsync(storage)).Order(StringComparer.Ordinal);
        var drafts = await Task.WhenAll(names.Select(x => ListDraftsOfAsync(storage, x)));
        result.AddRange(drafts.SelectMany(x => x));

        return result;
    }

    private static async Task<IEnumerable<string>> ListDraftsOfAsync(IThemeStorage storage, string name)
    {
        var files = (await storage.ListFilesAsync(ThemeDesignFiles.GetFolder(name))).ToHashSet(StringComparer.Ordinal);

        return ThemeDesignFiles.GetFolderFiles(name).Where(x => files.Contains(GetFileName(storage.GetDraftPath(x))));
    }

    private static string GetFileName(string path) => path[(path.LastIndexOf('/') + 1)..];

    private void ReadChoice(string draft, string live)
    {
        if (draft != null)
        {
            Drafts[ThemeDesignFiles.ChoiceFile] = draft;
        }

        Choice = ThemeDesignState.ReadChoice(draft ?? live, out var damaged);
        LiveChoice = ThemeDesignState.ReadChoice(live, out _);
        if (damaged)
        {
            DamagedFiles.Add(ThemeDesignFiles.ChoiceFile);
        }
    }
}
