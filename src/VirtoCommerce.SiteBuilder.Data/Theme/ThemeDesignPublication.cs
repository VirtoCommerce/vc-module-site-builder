using Microsoft.Extensions.Logging;
using Newtonsoft.Json.Linq;
using VirtoCommerce.Platform.Core.Common;
using VirtoCommerce.SiteBuilder.Core.Theme;

namespace VirtoCommerce.SiteBuilder.Data.Theme;

/// <summary>
/// The designs' part in the publication of a theme, which <see cref="ThemePublisher"/> runs under the theme's lock: which of their drafts go
/// live, which design the snapshot gets, what that one must pass, and the file its CSS is served from.
/// </summary>
internal static class ThemeDesignPublication
{
    /// <summary>
    /// The drafts of the designs join the source's, so the publication checks their versions and puts them live with the rest: a deleted
    /// design's files go, and the store stops choosing it. Only the design the store shows is checked and put in the snapshot; the others' drafts
    /// go live as they are, or stay drafts when they do not read as JSON.
    /// </summary>
    public static void AddTo(ThemeSource source, string storeId, ThemeDesigns designs)
    {
        foreach (var (file, draft) in designs.Drafts)
        {
            source.Drafts[file] = draft;
        }

        foreach (var file in designs.DamagedFiles)
        {
            source.InvalidFiles.Add(file);
        }

        LeaveOutDamagedDesigns(source, designs);
        AddDeletions(source, designs);
        AddShownDesign(source, storeId, designs);
        source.ShownPresetChanged = IsShownPresetChanged(source, designs);
    }

    private static bool IsShownPresetChanged(ThemeSource source, ThemeDesigns designs)
    {
        var shown = source.Design?.Name;
        var live = ThemeDesignFiles.IsBuiltInName(designs.LiveShown) ? null : designs.LiveShown;

        return !string.Equals(shown, live, StringComparison.Ordinal) ||
               (shown != null && source.Drafts.ContainsKey(ThemeDesignFiles.GetSourcesFile(shown)));
    }

    /// <summary>
    /// The design must be the sources' and built from them, by the storefront the catalog is of: the server cannot build its CSS, so it checks
    /// the CSS the designer saved.
    /// </summary>
    /// <param name="paletteTokens">The color tokens the catalog announces; empty when it names none.</param>
    public static IList<string> Validate(ThemeDesignSource design, string storeId, JObject catalog, ISet<string> paletteTokens,
        CustomSectionUrlPolicy urlPolicy, ThemeCssValidator cssValidator)
    {
        var errors = ThemeDesignValidator.Validate(design.Name, design.Files, urlPolicy.IsAssetUrl).Select(x => $"design: {x}").ToList();
        if (errors.Count > 0)
        {
            return errors;
        }

        if (GetBuildError(design) is { } buildError)
        {
            // together with what a change of the sources mends, so that the CSS is built once
            return [buildError, .. ValidateStyles(design, catalog, paletteTokens, urlPolicy)];
        }

        errors.AddRange(ValidateStyles(design, catalog, paletteTokens, urlPolicy));
        errors.AddRange(cssValidator.Validate(design.Css, design.Name).Select(x => $"design: the theme's CSS: {x}"));

        CheckFrontendVersion(design, ThemeDesignCatalog.GetFrontendVersion(catalog), errors);

        if (design.CssUrl == null)
        {
            errors.Add($"design: the store id \"{storeId}\" cannot be in the address the storefront loads the theme's CSS from");
        }

        return errors;
    }

    public static IList<string> ValidateBuiltIn(string name, JObject catalog) =>
        ThemeDesignCatalog.GetDesigns(catalog).Contains(name, StringComparer.Ordinal)
            ? []
            : [$"design: the storefront has no built-in design \"{name}\": update it, or choose another design"];

    /// <summary>Stores the CSS the snapshot names, in a file no publication changes, as its name is the hash of its content.</summary>
    /// <param name="design">With none, or one without an address of its CSS, there is nothing to store.</param>
    public static async Task WriteCssAsync(IThemeStorage storage, ThemeDesignSource design, ILogger logger, CancellationToken cancellationToken)
    {
        if (design?.CssUrl == null)
        {
            return;
        }

        var file = ThemeDesignFiles.GetPublishedCssFile(design.Build.CssHash);
        cancellationToken.ThrowIfCancellationRequested();

        // a file a failed write cut short is written again: the endpoint serves it only when its content has its hash
        var published = ThemeDesignState.ReadPublishedCss(await storage.ReadAsync(file));
        if (published == null || !string.Equals(ThemeDesignFiles.ComputeHash(published), design.Build.CssHash, StringComparison.Ordinal))
        {
            await ThemeFileExtensions.WriteAsync(storage, file, ThemeDesignState.SerializePublishedCss(design.Css), logger);
        }
    }

    /// <summary>
    /// Sources or a title a write cut short are not published, nor taken for the deletion of the design: they are saved again. A build cut short
    /// reads as none, which the design the store shows is refused for by <see cref="Validate"/>.
    /// </summary>
    private static void LeaveOutDamagedDesigns(ThemeSource source, ThemeDesigns designs)
    {
        foreach (var design in designs.Designs.Where(x => !x.IsDeleted))
        {
            var damaged = design.DamagedFiles
                .Where(file => file == ThemeDesignFiles.GetSourcesFile(design.Name) || file == ThemeDesignFiles.GetMetaFile(design.Name))
                .ToList();
            if (damaged.Count > 0)
            {
                LeaveOutDamagedDesign(source, designs, design, damaged);
            }
        }
    }

    /// <summary>A damaged design the store is to show refuses the publication; another one keeps its drafts, and the rest goes live.</summary>
    /// <param name="damaged">The design's files that do not read, by their path in the theme folder.</param>
    private static void LeaveOutDamagedDesign(ThemeSource source, ThemeDesigns designs, ThemeDesignState design, IList<string> damaged)
    {
        if (string.Equals(designs.Choice, design.Name, StringComparison.Ordinal))
        {
            foreach (var file in damaged)
            {
                source.InvalidFiles.Add(file);
            }

            return;
        }

        foreach (var file in design.Drafts.Keys)
        {
            source.Drafts.Remove(file);
        }

        if (design.Drafts.Count > 0)
        {
            source.DesignsLeftOut.Add(design.Title ?? design.Name);
        }
    }

    /// <summary>
    /// The files of the deleted designs go. One of them chosen leaves the choice to the design it shows meanwhile: its base, or the storefront's
    /// default, which is a theme without a choice.
    /// </summary>
    private static void AddDeletions(ThemeSource source, ThemeDesigns designs)
    {
        foreach (var file in designs.Designs.Where(x => x.IsDeleted).SelectMany(x => x.StoredFiles))
        {
            source.Drafts[file] = ThemeTemplateDeletion.Tombstone;
        }

        if (designs.Find(designs.Choice) is { IsActive: false })
        {
            source.Drafts[ThemeDesignFiles.ChoiceFile] = designs.ShownBuiltIn is { } shown
                ? ThemeDesignState.SerializeChoice(shown)
                : ThemeTemplateDeletion.Tombstone;
        }
    }

    /// <summary>
    /// The design the snapshot gets. A built-in one leaves the own ones out of it: they are neither shown nor checked, though their drafts go live.
    /// </summary>
    private static void AddShownDesign(ThemeSource source, string storeId, ThemeDesigns designs)
    {
        if (designs.ShownBuiltIn is { } builtIn)
        {
            source.BuiltInDesign = builtIn;
            return;
        }

        if (designs.Shown is not { } state)
        {
            return;
        }

        var shownDesign = AbstractTypeFactory<ThemeDesignSource>.TryCreateInstance();
        shownDesign.Name = state.Name;
        shownDesign.Title = state.Title;
        shownDesign.Files = new Dictionary<string, string>(state.Files, StringComparer.Ordinal);
        shownDesign.SourcesHash = state.SourcesHash;
        shownDesign.Css = state.Css;
        shownDesign.Build = state.Build;
        shownDesign.CssUrl = state.Build == null ? null : ThemeDesignFiles.GetCssUrl(storeId, state.Build.CssHash);
        source.Design = shownDesign;
    }

    /// <summary>The styles stand for the theme's while the design is shown, so they pass the checks the theme's pass.</summary>
    private static IEnumerable<string> ValidateStyles(ThemeDesignSource design, JObject catalog, ISet<string> paletteTokens,
        CustomSectionUrlPolicy urlPolicy)
    {
        return ThemeDesignValidator.ValidateStyles(design.Name, design.Files, catalog, paletteTokens.Count > 0 ? paletteTokens : null, urlPolicy.IsAssetUrl)
            .Select(x => $"design: {x}");
    }

    /// <summary>
    /// The server cannot build the CSS: a design chosen unbuilt, or changed since its build, would go live without its look. Null when the CSS is
    /// built from the design's sources.
    /// </summary>
    private static string GetBuildError(ThemeDesignSource design)
    {
        var shown = design.Title ?? design.Name;
        if (design.Css == null || design.Build == null)
        {
            return $"design: the design \"{shown}\" the store is to show is not built: {ThemeDesignFiles.OpenDesignerHint} and open the design " +
                   "there, whose preview builds its CSS from its sources and saves it; then publish again";
        }

        if (!string.Equals(design.Build.SourcesHash, design.SourcesHash, StringComparison.Ordinal) ||
            !string.Equals(design.Build.CssHash, ThemeDesignFiles.ComputeHash(design.Css), StringComparison.Ordinal))
        {
            return $"design: the design \"{shown}\" the store is to show changed since its CSS was built: {ThemeDesignFiles.OpenDesignerHint} " +
                   "and open the design there to build it again; then publish again";
        }

        return null;
    }

    private static void CheckFrontendVersion(ThemeDesignSource design, string frontendVersion, List<string> errors)
    {
        if (frontendVersion == null)
        {
            errors.Add("design: the storefront does not say its version, so it may not know theme designs: update it, or delete the design");
        }
        else if (!string.Equals(design.Build.BuiltWith, frontendVersion, StringComparison.Ordinal))
        {
            errors.Add($"design: rebuild needed: the CSS was built by storefront {design.Build.BuiltWith}, the storefront is {frontendVersion}: " +
                       $"{ThemeDesignFiles.OpenDesignerHint} to build it again");
        }
    }
}
