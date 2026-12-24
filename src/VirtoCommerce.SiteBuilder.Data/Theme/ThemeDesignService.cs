using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using VirtoCommerce.AssetsModule.Core.Services;
using VirtoCommerce.SiteBuilder.Core.Models;
using VirtoCommerce.SiteBuilder.Core.Theme;
using VirtoCommerce.Platform.Core.Caching;
using VirtoCommerce.Platform.Core.Common;
using VirtoCommerce.Platform.Core.DistributedLock;
using VirtoCommerce.Platform.Core.Settings;
using VirtoCommerce.StoreModule.Core.Services;

using StoreLevelSettings = VirtoCommerce.SiteBuilder.Core.ModuleConstants.Settings.StoreLevelSettings;

namespace VirtoCommerce.SiteBuilder.Data.Theme;

/// <summary>
/// The designs of a store's theme (<see cref="ThemeDesignFiles"/>): the sources of each own design, which the designer and the AI tools edit,
/// and the CSS the storefront's preview builds from them. The server cannot build the CSS, so it checks what it is sent: the sources by their
/// shape, the CSS by <see cref="ThemeCssValidator"/>, and that the CSS was built from the sources it holds. Each write is a draft of a file of a
/// design's folder (<see cref="ThemeDesignState"/>) or of the design the store shows, a built-in design of the storefront or an own one; a
/// request that names no design is of the one the store shows, or the only one there is (<see cref="ThemeDesigns.Default"/>).
/// </summary>
[SuppressMessage("Major Code Smell", "S107:Methods should not have too many parameters",
    Justification = "The services come from dependency injection; a parameter object would only hide them and change the constructor that subclasses call.")]
public class ThemeDesignService(
    IThemeStorageFactory themeStorageFactory,
    IDistributedLock distributedLock,
    IStoreService storeService,
    CustomSectionUrlPolicy urlPolicy,
    IPlatformMemoryCache platformMemoryCache,
    IOptions<ThemeSnapshotOptions> options,
    IFileExtensionService fileExtensionService,
    ILogger<ThemeDesignService> logger,
    ISchemaCatalogService schemaCatalogService = null) : IThemeDesignService
{
    private const string ConflictMessage =
        "The theme's sources were saved by someone else since they were read: read them again and apply the changes to them.";

    private const string VersionRequiredMessage =
        "The request names no version of the design: read it and send its sourcesHash as baseHash.";

    public virtual async Task<ThemeDesignList> ListAsync(string storeId, CancellationToken cancellationToken = default)
    {
        var storage = await themeStorageFactory.OpenAsync(storeId, cancellationToken);
        var designs = await ThemeDesigns.ReadAsync(storage, includeDrafts: true);

        var result = AbstractTypeFactory<ThemeDesignList>.TryCreateInstance();
        result.Choice = AbstractTypeFactory<ThemeDesignListChoice>.TryCreateInstance();
        result.Choice.Draft = designs.ShownBuiltIn ?? designs.Shown?.Name;
        result.Choice.Live = designs.LiveShown;
        result.Choice.Deleted = designs.DeletedChoice;
        result.Limit = await GetDesignLimitAsync(storeId);

        foreach (var name in await GetCatalogDesignsAsync(storeId, cancellationToken))
        {
            var builtIn = AbstractTypeFactory<ThemeDesignBuiltIn>.TryCreateInstance();
            builtIn.Name = name;
            result.BuiltIns.Add(builtIn);
        }

        foreach (var design in designs.Designs.Where(x => x.HasDesign || x.IsBroken))
        {
            result.Designs.Add(ToSummary(design));
        }

        return result;
    }

    public virtual Task<ThemeDesignSources> GetSourcesAsync(string storeId, CancellationToken cancellationToken = default) =>
        GetSourcesAsync(storeId, null, cancellationToken);

    public virtual async Task<ThemeDesignSources> GetSourcesAsync(string storeId, string theme, CancellationToken cancellationToken = default)
    {
        var storage = await themeStorageFactory.OpenAsync(storeId, cancellationToken);
        var designs = await ThemeDesigns.ReadAsync(storage, includeDrafts: true);

        return ToSources(designs, FindDesign(designs, theme));
    }

    public virtual Task<ThemeDesignSources> SaveSourcesAsync(string storeId, ThemeDesignSourcesSaveRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        return SaveSourcesCoreAsync(storeId, request, cancellationToken);
    }

    private async Task<ThemeDesignSources> SaveSourcesCoreAsync(string storeId, ThemeDesignSourcesSaveRequest request,
        CancellationToken cancellationToken)
    {
        if (request.BaseHash == null)
        {
            throw new SiteBuilderContentVersionRequiredException(
                "The save names no version of the sources it replaces: read them and send their sourcesHash as baseHash, or an empty text for a new design.");
        }

        // no files delete the design, so a body that leaves them out is not taken for that
        var files = request.Files ?? throw new ThemeValidationException(["files: missing; send every file of the design, or {} to delete it."]);
        var title = request.Title?.Trim();

        // the publication takes the same lock: the sources it checks are those it puts live
        return await ExecuteAsync(storeId, request.DryRun, cancellationToken, async (storage, designs, lockToken) =>
        {
            var design = FindDesign(designs, request.Theme);
            if (!ThemeDesignFiles.CanReplaceSources(request.BaseHash, design?.SourcesHash, files))
            {
                throw new SiteBuilderContentConflictException(ConflictMessage);
            }

            if (files.Count == 0)
            {
                return await DeleteBySourcesAsync(storeId, storage, designs, design, request.DryRun, lockToken, cancellationToken);
            }

            CheckFolder(request.Theme, files, title);
            CheckNotDeleted(design, "change it");

            var drafts = await GetSourcesDraftsAsync(storeId, designs, design, request.Theme, files, title);
            if (request.DryRun)
            {
                return ToSavedSources(designs, design, request.Theme, files, title);
            }

            await WriteDraftsAsync(storeId, storage, drafts, lockToken, cancellationToken);

            return await ReadSavedAsync(storage, request.Theme);
        });
    }

    /// <summary>A save of no files, which deletes the design.</summary>
    /// <param name="design">Null when there is none: nothing is deleted.</param>
    protected virtual async Task<ThemeDesignSources> DeleteBySourcesAsync(string storeId, IThemeStorage storage, ThemeDesigns designs, ThemeDesignState design,
        bool dryRun, CancellationToken cancellationToken, CancellationToken requestToken)
    {
        if (dryRun)
        {
            return ToSources(designs, design);
        }

        if (design is { IsDeleted: false })
        {
            await WriteDeletionAsync(storeId, storage, designs, design, cancellationToken, requestToken);
        }

        return await ReadSavedAsync(storage, null);
    }

    /// <summary>The drafts a save of a design's sources writes: the whole folder is one file, with the title when it is a new one.</summary>
    /// <param name="design">Null for a new design, which the store's limit must leave room for.</param>
    /// <param name="title">Null leaves the title.</param>
    protected virtual async Task<IList<(string File, string Content)>> GetSourcesDraftsAsync(string storeId, ThemeDesigns designs, ThemeDesignState design,
        string name, IDictionary<string, string> files, string title)
    {
        if (design == null)
        {
            await CheckLimitAsync(storeId, designs);
        }

        if (design is not { HasDesign: true })
        {
            return GetFirstSourcesDrafts(designs, design, name, files, title);
        }

        (string File, string Content) sources = (ThemeDesignFiles.GetSourcesFile(name), ThemeDesignState.SerializeSources(files));

        return title == null || string.Equals(title, design.Title, StringComparison.Ordinal)
            ? [sources]
            : [(ThemeDesignFiles.GetMetaFile(name), design.SerializeMeta(title: title)), sources];
    }

    /// <summary>The drafts of the first sources under a name, with what the store has of the design and the choice the new design keeps.</summary>
    /// <param name="design">Null for a new design.</param>
    /// <param name="title">Null leaves the title.</param>
    protected virtual IList<(string File, string Content)> GetFirstSourcesDrafts(ThemeDesigns designs, ThemeDesignState design, string name,
        IDictionary<string, string> files, string title)
    {
        var choice = GetChoiceForNewDesign(designs) is { } kept ? ThemeDesignState.SerializeChoice(kept) : null;
        var meta = ThemeDesignState.SerializeMeta(title ?? design?.Title, design?.Base, design?.Created ?? GetCreated());

        return GetNewDesignDrafts(name, meta, files, choice);
    }

    /// <summary>The drafts that make a design: what the owner calls it, its sources, and the choice when it changes.</summary>
    /// <param name="meta">The content of the design's <see cref="ThemeDesignFiles.MetaFileName"/>.</param>
    /// <param name="choice">The content of <see cref="ThemeDesignFiles.ChoiceFile"/>; null leaves it.</param>
    protected virtual IList<(string File, string Content)> GetNewDesignDrafts(string name, string meta, IDictionary<string, string> files, string choice)
    {
        var drafts = new List<(string File, string Content)>
        {
            (ThemeDesignFiles.GetMetaFile(name), meta),
            (ThemeDesignFiles.GetSourcesFile(name), ThemeDesignState.SerializeSources(files)),
        };
        if (choice != null)
        {
            drafts.Add((ThemeDesignFiles.ChoiceFile, choice));
        }

        return drafts;
    }

    /// <summary>What a dry run of a save of a design's sources answers.</summary>
    /// <param name="design">Null for a new design.</param>
    protected virtual ThemeDesignSources ToSavedSources(ThemeDesigns designs, ThemeDesignState design, string name, IDictionary<string, string> files,
        string title)
    {
        var isShown = design is not { HasDesign: true } && IsNewDesignShown(designs, name);
        var result = ToNewSources(designs, name, title ?? design?.Title, design?.Base, files, isShown ? name : null);
        result.IsLive = design is { IsLive: true };
        result.Stale = design?.IsBuiltFrom(result.SourcesHash) != true;

        return result;
    }

    private void CheckFolder(string name, IDictionary<string, string> files, string title)
    {
        var errors = new List<string>(ValidateSources(name, files));
        if (title != null && ThemeDesignFiles.GetTitleError(title) is { } titleError)
        {
            errors.Add(titleError);
        }

        ThrowIfAny(errors);
    }

    private static void ThrowIfAny(IList<string> errors)
    {
        if (errors.Count > 0)
        {
            throw new ThemeValidationException([.. errors]);
        }
    }

    private static void CheckNotDeleted(ThemeDesignState design, string action)
    {
        if (design is { IsDeleted: true, HasDesign: true })
        {
            throw new ThemeValidationException([$"The design \"{design.Title ?? design.Name}\" is deleted: bring it back first to {action}."]);
        }
    }

    // a request that names no design is of the default one
    private static ThemeDesignState FindDesign(ThemeDesigns designs, string name) => name == null ? designs.Default : designs.Find(name);

    private ThemeDesignState GetDesign(ThemeDesigns designs, string name, string action)
    {
        var design = FindDesign(designs, name);
        if (design is { HasDesign: true })
        {
            return design;
        }

        throw new ThemeValidationException([name == null
            ? $"The theme has no design of its own to {action}, or several: name the one to {action}."
            : GetNoDesignError(design, name)]);
    }

    private async Task<ThemeDesignSources> ReadSavedAsync(IThemeStorage storage, string name)
    {
        var designs = await ThemeDesigns.ReadAsync(storage, includeDrafts: true);

        return ToSources(designs, FindDesign(designs, name));
    }

    public virtual Task<ThemeDesignSources> SaveChoiceAsync(string storeId, ThemeDesignChoiceSaveRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        return SaveChoiceCoreAsync(storeId, request, cancellationToken);
    }

    private async Task<ThemeDesignSources> SaveChoiceCoreAsync(string storeId, ThemeDesignChoiceSaveRequest request, CancellationToken cancellationToken)
    {
        var name = request.Name?.Trim();
        await CheckChoiceAsync(storeId, name, request.CatalogHash, cancellationToken);

        return await ExecuteAsync(storeId, request.DryRun, cancellationToken, async (storage, designs, lockToken) =>
        {
            var design = designs.Find(name);
            if (ThemeDesignFiles.IsName(name))
            {
                CheckOwnChoice(design, name);
            }

            if (request.DryRun)
            {
                // a built-in design chosen leaves the theme's only own design as the one read, as the call's answer has it
                var preview = ToSources(designs, design ?? designs.Only);
                preview.Choice = name;

                return preview;
            }

            await WriteDraftsAsync(storeId, storage, [(ThemeDesignFiles.ChoiceFile, ThemeDesignState.SerializeChoice(name))], lockToken, cancellationToken);

            return await ReadSavedAsync(storage, design?.Name);
        });
    }

    /// <summary>A design is chosen by its name: an own one, or a built-in one the storefront's catalog offers.</summary>
    /// <exception cref="ThemeValidationException">The name is of neither.</exception>
    protected virtual async Task CheckChoiceAsync(string storeId, string name, string catalogHash, CancellationToken cancellationToken)
    {
        if (ThemeDesignFiles.IsName(name))
        {
            return;
        }

        if (!ThemeDesignFiles.IsBuiltInName(name))
        {
            throw new ThemeValidationException(["name: a built-in design of the storefront, as \"classic\", or the name of one of the theme's own designs."]);
        }

        CheckBuiltIn(await GetCatalogAsync(storeId, catalogHash, cancellationToken), name, "name");
    }

    private static void CheckBuiltIn(JObject catalog, string name, string field)
    {
        if (!ThemeDesignFiles.GetDesigns(catalog).Contains(name, StringComparer.Ordinal))
        {
            throw new ThemeValidationException([$"{field}: the storefront has no built-in design \"{name}\"."]);
        }
    }

    private void CheckOwnChoice(ThemeDesignState design, string name)
    {
        if (design is { IsActive: true })
        {
            return;
        }

        throw new ThemeValidationException([design is { IsDeleted: true }
            ? $"name: the design \"{design.Title ?? name}\" is deleted: bring it back first to show it."
            : $"name: {GetNoDesignError(design, name)}"]);
    }

    public virtual Task<ThemeDesignSources> CreateAsync(string storeId, ThemeDesignCreateRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (string.IsNullOrWhiteSpace(request.CopyOf))
        {
            return CreateFromBuiltInAsync(storeId, request, cancellationToken);
        }

        var title = string.IsNullOrWhiteSpace(request.Title) ? null : request.Title.Trim();

        return CopyAsync(storeId, request.CopyOf.Trim(), title, request.DryRun, cancellationToken);
    }

    /// <summary>
    /// Under the store's theme lock, saves a new own design as a draft: the storefront's example of a built-in design with the theme's look, and
    /// no CSS, which the designer's preview builds. The store is to show it, unless the request keeps the choice.
    /// </summary>
    protected virtual async Task<ThemeDesignSources> CreateFromBuiltInAsync(string storeId, ThemeDesignCreateRequest request,
        CancellationToken cancellationToken)
    {
        var baseDesign = request.Base?.Trim();
        var title = request.Title?.Trim();
        CheckNewDesign(baseDesign, title);
        var example = await GetExampleAsync(storeId, baseDesign, request.CatalogHash, cancellationToken);

        return await ExecuteAsync(storeId, request.DryRun, cancellationToken, async (storage, designs, lockToken) =>
        {
            await CheckLimitAsync(storeId, designs);

            var name = GetFreeName(designs, title);
            var files = await GetFilesWithLookAsync(storage, name, example);
            if (request.DryRun)
            {
                return ToNewSources(designs, name, title, baseDesign, files, request.KeepChoice ? null : name);
            }

            var choice = request.KeepChoice ? GetKeptChoice(designs) : ThemeDesignState.SerializeChoice(name);
            var drafts = GetNewDesignDrafts(name, ThemeDesignState.SerializeMeta(title, baseDesign, GetCreated()), files, choice);
            await WriteDraftsAsync(storeId, storage, drafts, lockToken, cancellationToken);

            return await ReadSavedAsync(storage, name);
        });
    }

    private static void CheckNewDesign(string baseDesign, string title)
    {
        var errors = new List<string>();
        if (!ThemeDesignFiles.IsBuiltInName(baseDesign))
        {
            errors.Add("base: the built-in design the new one starts from, as \"soft\".");
        }

        if (ThemeDesignFiles.GetTitleError(title) is { } titleError)
        {
            errors.Add(titleError);
        }

        ThrowIfAny(errors);
    }

    /// <summary>The folder the storefront's catalog gives a design based on the built-in one to start from.</summary>
    /// <exception cref="ThemeValidationException">The catalog has no such built-in design or example, or the example fails the checks.</exception>
    protected virtual async Task<IDictionary<string, string>> GetExampleAsync(string storeId, string baseDesign, string catalogHash,
        CancellationToken cancellationToken)
    {
        var catalog = await GetCatalogAsync(storeId, catalogHash, cancellationToken);
        CheckBuiltIn(catalog, baseDesign, "base");

        var example = ThemeDesignFiles.GetExample(catalog, baseDesign)
            ?? throw new ThemeValidationException([$"base: the storefront has no example to start a design from \"{baseDesign}\": update it."]);
        ThrowIfAny(ValidateSources(ThemeDesignFiles.ExampleName, example).Select(x => $"the storefront's example: {x}").ToList());

        return example;
    }

    /// <summary>A new design's files: it starts as the built-in design looks in the store, so the theme's colors and styles are its own.</summary>
    /// <exception cref="ThemeValidationException">The theme's colors or styles fail the checks of a design.</exception>
    protected virtual async Task<IDictionary<string, string>> GetFilesWithLookAsync(IThemeStorage storage, string name, IDictionary<string, string> example)
    {
        var files = ThemeDesignFiles.WithLook(ThemeDesignFiles.RenameExample(example, name), name,
            await ReadDraftOrLiveAsync(storage, ThemeStorage.PaletteFile),
            await ReadDraftOrLiveAsync(storage, ThemeStorage.DarkPaletteFile),
            await ReadDraftOrLiveAsync(storage, ThemeStorage.StylesFile));
        ThrowIfAny(ValidateSources(name, files).Select(x => $"the theme's colors or styles: {x}").ToList());

        return files;
    }

    // a name is the design's for good, deleted or not, as its CSS is scoped to it
    private static string GetFreeName(ThemeDesigns designs, string title) =>
        ThemeDesignFiles.GetFreeName(title, designs.Designs.Select(x => x.Name).ToHashSet(StringComparer.Ordinal));

    public virtual Task<ThemeDesignSources> RenameAsync(string storeId, ThemeDesignRenameRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        return RenameCoreAsync(storeId, request, cancellationToken);
    }

    private async Task<ThemeDesignSources> RenameCoreAsync(string storeId, ThemeDesignRenameRequest request, CancellationToken cancellationToken)
    {
        var title = request.Title?.Trim();
        if (ThemeDesignFiles.GetTitleError(title) is { } titleError)
        {
            throw new ThemeValidationException([titleError]);
        }

        return await ExecuteAsync(storeId, request.DryRun, cancellationToken, async (storage, designs, lockToken) =>
        {
            var design = GetDesign(designs, request.Theme, "rename");
            CheckNotDeleted(design, "rename it");

            if (request.DryRun)
            {
                var preview = ToSources(designs, design);
                preview.Title = title;

                return preview;
            }

            // the name stays, as the design's CSS is scoped to it: the title is all a renaming changes
            if (!string.Equals(title, design.Title, StringComparison.Ordinal))
            {
                await WriteDraftsAsync(storeId, storage, [(ThemeDesignFiles.GetMetaFile(design.Name), design.SerializeMeta(title: title))], lockToken,
                    cancellationToken);
            }

            return await ReadSavedAsync(storage, design.Name);
        });
    }

    public virtual Task<ThemeDesignSources> DeleteAsync(string storeId, string baseHash, CancellationToken cancellationToken = default) =>
        DeleteAsync(storeId, null, baseHash, cancellationToken);

    public virtual async Task<ThemeDesignSources> DeleteAsync(string storeId, string theme, string baseHash, CancellationToken cancellationToken = default)
    {
        return await ExecuteLockedAsync(storeId, cancellationToken, async (storage, designs, lockToken) =>
        {
            var design = GetDesignToDelete(designs, theme);
            CheckDeletedVersion(design, baseHash);

            // deleted already, it stays as it is
            if (!design.IsDeleted)
            {
                await WriteDeletionAsync(storeId, storage, designs, design, lockToken, cancellationToken);
            }

            return await ReadSavedAsync(storage, theme);
        });
    }

    /// <summary>The design a deletion is of, which may be one whose sources do not read.</summary>
    /// <exception cref="ThemeValidationException">There is none.</exception>
    protected virtual ThemeDesignState GetDesignToDelete(ThemeDesigns designs, string name)
    {
        ArgumentNullException.ThrowIfNull(designs);

        var design = FindDesign(designs, name);
        if (design is { HasDesign: true } or { IsBroken: true })
        {
            return design;
        }

        throw new ThemeValidationException([name == null
            ? "The theme has no design of its own to delete, or several: name the one to delete."
            : $"The theme has no design \"{name}\"."]);
    }

    private static void CheckDeletedVersion(ThemeDesignState design, string baseHash)
    {
        // a broken design has no hash, so its deletion names none
        if (baseHash == null && design.SourcesHash != null)
        {
            throw new SiteBuilderContentVersionRequiredException(VersionRequiredMessage);
        }

        if (!string.Equals(baseHash ?? string.Empty, design.SourcesHash ?? string.Empty, StringComparison.Ordinal))
        {
            throw new SiteBuilderContentConflictException(
                "The theme's sources were saved by someone else since they were read: read them again before deleting the design.");
        }
    }

    public virtual Task<ThemeDesignSources> RestoreAsync(string storeId, CancellationToken cancellationToken = default) =>
        RestoreAsync(storeId, null, dryRun: false, cancellationToken);

    public virtual async Task<ThemeDesignSources> RestoreAsync(string storeId, string theme, bool dryRun, CancellationToken cancellationToken = default)
    {
        return await ExecuteAsync(storeId, dryRun, cancellationToken, async (storage, designs, lockToken) =>
        {
            var design = theme == null ? GetDeletedToRestore(designs) : designs.Find(theme);
            if (design is not { HasDesign: true })
            {
                throw new ThemeValidationException([GetNoDesignError(design, theme)]);
            }

            if (dryRun)
            {
                return ToSources(designs, design);
            }

            // brought back already, it stays as it is
            if (design.IsDeleted)
            {
                await WriteDraftsAsync(storeId, storage, [(ThemeDesignFiles.GetMetaFile(design.Name), design.SerializeMeta(deleted: false))], lockToken,
                    cancellationToken);
            }

            return await ReadSavedAsync(storage, design.Name);
        });
    }

    public virtual async Task<ThemeDesignSources> ResetLookAsync(string storeId, string theme, string baseHash, bool dryRun,
        CancellationToken cancellationToken = default)
    {
        if (baseHash == null)
        {
            throw new SiteBuilderContentVersionRequiredException(VersionRequiredMessage);
        }

        return await ExecuteAsync(storeId, dryRun, cancellationToken, async (storage, designs, lockToken) =>
        {
            var design = GetDesign(designs, theme, "take back");
            var live = (await ThemeDesigns.ReadAsync(storage, includeDrafts: false)).Find(design.Name);
            CheckReset(design, live, baseHash);

            // a build of the live sources is kept: it may be of a newer storefront than the live one
            var takesLiveBuild = !design.IsBuiltFrom(live.SourcesHash) && live.IsBuilt;
            if (dryRun)
            {
                return ToResetSources(designs, design, live, takesLiveBuild);
            }

            await WriteDraftsAsync(storeId, storage, await GetLiveDraftsAsync(storage, design.Name, takesLiveBuild), lockToken, cancellationToken);

            return await ReadSavedAsync(storage, design.Name);
        });
    }

    /// <summary>A reset takes back a design that is not deleted and was published, from the sources the request read.</summary>
    /// <param name="live">The design as it is live; null when it was never published.</param>
    /// <exception cref="SiteBuilderContentConflictException">The sources changed since <paramref name="baseHash"/> and are not the live ones.</exception>
    /// <exception cref="ThemeValidationException">The design is deleted, or was never published.</exception>
    protected virtual void CheckReset(ThemeDesignState design, ThemeDesignState live, string baseHash)
    {
        ArgumentNullException.ThrowIfNull(design);

        // sources that are the live ones already pass: a reset sent again has nothing left to discard
        if (!string.Equals(baseHash, design.SourcesHash, StringComparison.Ordinal) &&
            !string.Equals(live?.SourcesHash, design.SourcesHash, StringComparison.Ordinal))
        {
            throw new SiteBuilderContentConflictException(ConflictMessage);
        }

        CheckNotDeleted(design, "change it");

        if (live is not { HasDesign: true })
        {
            throw new ThemeValidationException([$"The design \"{design.Title ?? design.Name}\" was never published, so it has nothing published to go back to."]);
        }
    }

    /// <summary>What a dry run of a reset answers: the design with the sources it has live.</summary>
    /// <param name="takesLiveBuild">Whether the reset takes the live CSS too.</param>
    protected virtual ThemeDesignSources ToResetSources(ThemeDesigns designs, ThemeDesignState design, ThemeDesignState live, bool takesLiveBuild)
    {
        ArgumentNullException.ThrowIfNull(design);
        ArgumentNullException.ThrowIfNull(live);

        var result = ToSources(designs, design);
        result.Files = new Dictionary<string, string>(live.Files, StringComparer.Ordinal);
        result.SourcesHash = live.SourcesHash;
        result.Stale = !takesLiveBuild && !design.IsBuiltFrom(live.SourcesHash);

        return result;
    }

    // written as they are live, they leave no draft
    private static async Task<IList<(string File, string Content)>> GetLiveDraftsAsync(IThemeStorage storage, string name, bool withBuild)
    {
        var sourcesFile = ThemeDesignFiles.GetSourcesFile(name);
        var drafts = new List<(string File, string Content)> { (sourcesFile, await storage.ReadAsync(sourcesFile)) };
        if (withBuild)
        {
            var buildFile = ThemeDesignFiles.GetBuildFile(name);
            drafts.Add((buildFile, await storage.ReadAsync(buildFile)));
        }

        return drafts;
    }

    public virtual Task<ThemeDesignBuild> SaveCssAsync(string storeId, ThemeDesignCssSaveRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        return SaveCssCoreAsync(storeId, request, cancellationToken);
    }

    private async Task<ThemeDesignBuild> SaveCssCoreAsync(string storeId, ThemeDesignCssSaveRequest request, CancellationToken cancellationToken)
    {
        ThrowIfAny(ValidateCssRequest(request));

        // kept with a byte order mark, the CSS would be read back without it and never match its hash
        var css = ThemeDesignFiles.WithoutByteOrderMark(request.Css);

        return await ExecuteLockedAsync(storeId, cancellationToken, async (storage, designs, lockToken) =>
        {
            var design = FindDesign(designs, request.Theme);
            if (design is not { HasDesign: true })
            {
                throw new ThemeValidationException([request.Theme == null
                    ? "The theme has no design to build: save its sources first."
                    : $"The theme has no design \"{request.Theme}\" to build: save its sources first."]);
            }

            CheckNotDeleted(design, "build it");

            // the hash sent is not trusted: the one of the stored sources must be it
            if (!string.Equals(request.SourcesHash, design.SourcesHash, StringComparison.Ordinal))
            {
                throw new SiteBuilderContentConflictException(
                    "The CSS was built from other sources than the theme holds now: build it again from the sources as they are.");
            }

            ThrowIfAny(CreateCssValidator().Validate(css, design.Name));

            var build = AbstractTypeFactory<ThemeDesignBuild>.TryCreateInstance();
            build.SourcesHash = design.SourcesHash;
            build.BuiltWith = request.BuiltWith;
            build.CssHash = ThemeDesignFiles.ComputeHash(css);

            await WriteDraftsAsync(storeId, storage, [(ThemeDesignFiles.GetBuildFile(design.Name), ThemeDesignState.SerializeBuild(css, build))], lockToken,
                cancellationToken);

            return build;
        });
    }

    public virtual async Task<string> GetDesignCssAsync(string storeId, string theme, CancellationToken cancellationToken = default)
    {
        var storage = await themeStorageFactory.OpenAsync(storeId, cancellationToken);
        var designs = await ThemeDesigns.ReadAsync(storage, includeDrafts: true);
        var design = FindDesign(designs, theme);

        return design is { HasDesign: true } ? design.Css : null;
    }

    public virtual async Task<string> GetPublishedCssAsync(string storeId, string cssHash, CancellationToken cancellationToken = default)
    {
        if (!ThemeDesignFiles.IsCssStoreId(storeId) || !ThemeDesignFiles.IsHash(cssHash) || await storeService.GetNoCloneAsync(storeId) == null)
        {
            return null;
        }

        // anonymous, and every public snapshot names it: the file is read and its hash checked once, not on each request
        var cacheKey = CacheKey.With(GetType(), nameof(GetPublishedCssAsync), storeId, cssHash);
        return await platformMemoryCache.GetOrCreateExclusiveAsync(cacheKey, async cacheOptions =>
        {
            var css = await GetPublishedCssNoCacheAsync(storeId, cssHash, cancellationToken);
            ConfigureCssCache(cacheOptions, storeId, css != null);
            return css;
        });
    }

    protected virtual async Task<string> GetPublishedCssNoCacheAsync(string storeId, string cssHash, CancellationToken cancellationToken)
    {
        var storage = await themeStorageFactory.OpenForReadingAsync(storeId, cancellationToken);
        var css = ThemeDesignState.ReadPublishedCss(await storage.ReadAsync(ThemeDesignFiles.GetPublishedCssFile(cssHash)));

        // a file named by its content's hash is that content, or it is not served
        return css != null && string.Equals(ThemeDesignFiles.ComputeHash(css), cssHash, StringComparison.Ordinal) ? css : null;
    }

    /// <summary>
    /// Kept as the snapshot is: a publication resets it, and another node, which may not hear of that, drops it after the snapshot's lifetime.
    /// A file not found is not kept, so made-up hashes fill no cache.
    /// </summary>
    protected virtual void ConfigureCssCache(MemoryCacheEntryOptions cacheOptions, string storeId, bool found)
    {
        // the cache takes only a positive lifetime: one tick turns it off in effect
        var lifetime = found && options.Value.CacheAbsoluteExpiration > TimeSpan.Zero ? options.Value.CacheAbsoluteExpiration : TimeSpan.FromTicks(1);
        cacheOptions.SlidingExpiration = null;
        if (cacheOptions.AbsoluteExpirationRelativeToNow is not { } configured || configured > lifetime)
        {
            cacheOptions.AbsoluteExpirationRelativeToNow = lifetime;
        }

        cacheOptions.AddExpirationToken(ThemeSnapshotCacheRegion.CreateChangeTokenForKey(storeId));
    }

    /// <summary>
    /// Writes the drafts of design files, each as <see cref="ThemeDesignState.WriteDraftAsync"/> does, once the platform's whitelist allows
    /// every one; a failure puts back the drafts written before it.
    /// </summary>
    /// <param name="cancellationToken">Cancelled when the theme lock is lost: another server may hold it, so nothing more is written.</param>
    /// <param name="requestToken">The request's own token: cancelled with it the lock is still held, so the drafts go back.</param>
    /// <exception cref="ThemeValidationException">The platform refuses a file.</exception>
    protected virtual async Task WriteDraftsAsync(string storeId, IThemeStorage storage, IList<(string File, string Content)> drafts,
        CancellationToken cancellationToken, CancellationToken requestToken)
    {
        await ThemeFileExtensions.CheckAsync(fileExtensionService, drafts.Select(x => storage.GetDraftPath(x.File)));

        var previousDrafts = new List<(string File, string Content)>();
        try
        {
            foreach (var (file, content) in drafts)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var draftFile = storage.GetDraftPath(file);
                previousDrafts.Add((draftFile, await storage.ReadAsync(draftFile)));
                await ThemeDesignState.WriteDraftAsync(storage, file, content);
            }
        }
        catch
        {
            // with the lock lost the drafts may be another server's by now
            if (!ThemeStorage.IsLockLost(cancellationToken, requestToken))
            {
                await RestoreDraftsAsync(storeId, storage, previousDrafts);
            }

            throw;
        }
    }

    /// <summary>
    /// Deletes an own design as the draft of its <see cref="ThemeDesignFiles.MetaFileName"/>, which keeps its files until the next publication
    /// removes them. The design the store shows stays chosen: a deleted one shows its base, or the storefront's default.
    /// </summary>
    protected virtual Task WriteDeletionAsync(string storeId, IThemeStorage storage, ThemeDesigns designs, ThemeDesignState design,
        CancellationToken cancellationToken, CancellationToken requestToken)
    {
        var drafts = new List<(string File, string Content)> { (ThemeDesignFiles.GetMetaFile(design.Name), design.SerializeMeta(deleted: true)) };

        // shown as the only one, it is chosen, so the store shows its base and not another design that becomes the only one
        if (designs.IsNothingChosen && designs.Shown == design)
        {
            drafts.Add((ThemeDesignFiles.ChoiceFile, ThemeDesignState.SerializeChoice(design.Name)));
        }
        // one of two, none shown, it leaves an only one, which the store would show unasked
        else if (designs.IsNothingChosen && designs.Shown == null && designs.Active.Count(x => x != design) == 1)
        {
            drafts.Add((ThemeDesignFiles.ChoiceFile, ThemeDesignState.SerializeDefaultChoice()));
        }

        return WriteDraftsAsync(storeId, storage, drafts, cancellationToken, requestToken);
    }

    /// <summary>
    /// Under the store's theme lock, with the legacy files of the theme's design moved to its folder: <paramref name="action"/> gets the designs
    /// read with their drafts and the lock's token.
    /// </summary>
    protected virtual async Task<T> ExecuteLockedAsync<T>(string storeId, CancellationToken cancellationToken,
        Func<IThemeStorage, ThemeDesigns, CancellationToken, Task<T>> action)
    {
        var storage = await themeStorageFactory.OpenAsync(storeId, cancellationToken);

        return await distributedLock.ExecuteAsync(
            ThemeStorage.GetLockResource(storeId),
            async lockToken =>
            {
                await ThemeDesignLegacy.MoveAsync(storage, fileExtensionService, lockToken, cancellationToken);

                return await action(storage, await ThemeDesigns.ReadAsync(storage, includeDrafts: true), lockToken);
            },
            cancellationToken: cancellationToken);
    }

    /// <summary>
    /// As <see cref="ExecuteLockedAsync{T}"/>; a dry run, which writes nothing, reads the designs as <see cref="GetSourcesAsync(string, string, CancellationToken)"/>
    /// does, without the lock and the move of the legacy files, and <paramref name="action"/> gets the request's token.
    /// </summary>
    protected virtual async Task<T> ExecuteAsync<T>(string storeId, bool dryRun, CancellationToken cancellationToken,
        Func<IThemeStorage, ThemeDesigns, CancellationToken, Task<T>> action)
    {
        if (!dryRun)
        {
            return await ExecuteLockedAsync(storeId, cancellationToken, action);
        }

        var storage = await themeStorageFactory.OpenAsync(storeId, cancellationToken);

        return await action(storage, await ThemeDesigns.ReadAsync(storage, includeDrafts: true), cancellationToken);
    }

    /// <summary>
    /// Under the store's theme lock, saves a copy of an own design under a name of its own, as a draft: its sources with its name replaced, and
    /// no CSS, which the designer's preview builds. The store shows what it showed.
    /// </summary>
    /// <param name="title">Null calls it after the design it copies.</param>
    /// <param name="dryRun">True checks the copy and answers it without saving it.</param>
    protected virtual async Task<ThemeDesignSources> CopyAsync(string storeId, string copyOf, string title, bool dryRun, CancellationToken cancellationToken)
    {
        CheckCopy(copyOf, title);

        return await ExecuteAsync(storeId, dryRun, cancellationToken, async (storage, designs, lockToken) =>
        {
            var source = GetDesignToCopy(designs, copyOf);
            await CheckLimitAsync(storeId, designs);

            var copyTitle = title ?? GetCopyTitle(source);
            var name = GetFreeName(designs, copyTitle);
            var files = ThemeDesignFiles.RenameDesign(source.Files, source.Name, name);
            // a longer name makes the files larger, and a copy over a limit could be neither saved nor published
            ThrowIfAny(ValidateSources(name, files));

            if (dryRun)
            {
                return ToNewSources(designs, name, copyTitle, source.Base, files, null);
            }

            var drafts = GetNewDesignDrafts(name, ThemeDesignState.SerializeMeta(copyTitle, source.Base, GetCreated()), files, GetKeptChoice(designs));
            await WriteDraftsAsync(storeId, storage, drafts, lockToken, cancellationToken);

            return await ReadSavedAsync(storage, name);
        });
    }

    private ThemeDesignState GetDesignToCopy(ThemeDesigns designs, string name)
    {
        var design = designs.Find(name);
        if (design is { IsActive: true })
        {
            return design;
        }

        throw new ThemeValidationException([design is { IsDeleted: true, HasDesign: true }
            ? $"copyOf: the design \"{design.Title ?? name}\" is deleted: bring it back first to copy it."
            : $"copyOf: {GetNoDesignError(design, name)}"]);
    }

    private static void CheckCopy(string copyOf, string title)
    {
        var errors = new List<string>();
        if (!ThemeDesignFiles.IsName(copyOf))
        {
            errors.Add("copyOf: the name of the own design to copy, as \"sb-acme\".");
        }

        if (title != null && ThemeDesignFiles.GetTitleError(title) is { } titleError)
        {
            errors.Add(titleError);
        }

        ThrowIfAny(errors);
    }

    /// <summary>The title of a copy no title was given for: the copied design's, with " (copy)", cut to the longest a title is.</summary>
    protected virtual string GetCopyTitle(ThemeDesignState source)
    {
        ArgumentNullException.ThrowIfNull(source);

        const string suffix = " (copy)";
        var title = source.Title ?? source.Name;
        if (title.Length + suffix.Length > ThemeDesignFiles.TitleMaxLength)
        {
            title = title[..(ThemeDesignFiles.TitleMaxLength - suffix.Length)].TrimEnd();
        }

        return title + suffix;
    }

    /// <summary>Why the design <paramref name="name"/> names cannot be worked with: there is none, or its sources do not read.</summary>
    protected virtual string GetNoDesignError(ThemeDesignState design, string name) =>
        design is { IsBroken: true }
            ? $"The design \"{design.Title ?? name}\" cannot be read, as its sources are cut short: delete it, or save its sources again."
            : $"The theme has no design \"{name}\".";

    /// <summary>The design a restore that names none brings back: the deleted one chosen, else the only one deleted.</summary>
    /// <exception cref="ThemeValidationException">None was deleted, or several were and none is chosen.</exception>
    protected virtual ThemeDesignState GetDeletedToRestore(ThemeDesigns designs)
    {
        ArgumentNullException.ThrowIfNull(designs);

        if (designs.Find(designs.Choice) is { IsDeleted: true, HasDesign: true } chosen)
        {
            return chosen;
        }

        var deleted = designs.Designs.Where(x => x.IsDeleted && x.HasDesign).ToList();
        if (deleted.Count == 0)
        {
            throw new ThemeValidationException(["No design was deleted since the theme was published: there is nothing to bring back."]);
        }

        if (deleted.Count > 1)
        {
            throw new ThemeValidationException([
                $"Several designs were deleted since the theme was published: name the one to bring back, one of {string.Join(", ", deleted.Select(x => x.Name))}.",
            ]);
        }

        return deleted[0];
    }

    /// <summary>
    /// The design to choose with a new one saved by its sources: the one the store showed as the only one, so the new one does not take its place;
    /// null to leave the choice. What was chosen stays; with nothing chosen, the theme's first design is shown as the only one.
    /// </summary>
    protected virtual string GetChoiceForNewDesign(ThemeDesigns designs)
    {
        ArgumentNullException.ThrowIfNull(designs);

        return designs.IsNothingChosen ? designs.Only?.Name : null;
    }

    /// <summary>Whether the store is to show a new design once its sources are saved: as the only one with nothing chosen, or as the one chosen.</summary>
    protected virtual bool IsNewDesignShown(ThemeDesigns designs, string name)
    {
        ArgumentNullException.ThrowIfNull(designs);

        return designs.IsNothingChosen ? !designs.Active.Any() : string.Equals(designs.Choice, name, StringComparison.Ordinal);
    }

    /// <summary>
    /// The content of <see cref="ThemeDesignFiles.ChoiceFile"/> that keeps the store showing what it shows once another design is added: with
    /// nothing chosen, the theme's only design, or the storefront's default when it has none; null when nothing is to be written.
    /// </summary>
    protected virtual string GetKeptChoice(ThemeDesigns designs)
    {
        ArgumentNullException.ThrowIfNull(designs);

        if (!designs.IsNothingChosen)
        {
            return null;
        }

        if (designs.Shown is { } shown)
        {
            return ThemeDesignState.SerializeChoice(shown.Name);
        }

        return !designs.Active.Any() ? ThemeDesignState.SerializeDefaultChoice() : null;
    }

    /// <summary>A new design past the store's limit is refused: deleted ones count until the publication removes them.</summary>
    /// <exception cref="ThemeValidationException">The theme has as many designs as the limit.</exception>
    protected virtual async Task CheckLimitAsync(string storeId, ThemeDesigns designs)
    {
        var limit = await GetDesignLimitAsync(storeId);
        if (designs.Designs.Count >= limit)
        {
            throw new ThemeValidationException([
                $"The theme keeps {limit} designs at most, deleted ones counted until the next publication: delete one and publish, " +
                $"or raise the store's \"{StoreLevelSettings.DesignLimit.Name}\" setting.",
            ]);
        }
    }

    /// <summary>The store's <see cref="StoreLevelSettings.DesignLimit"/>; its default when the store has none, or one below 1.</summary>
    protected virtual async Task<int> GetDesignLimitAsync(string storeId)
    {
        var store = await storeService.GetNoCloneAsync(storeId);
        var limit = store?.Settings?.GetValue<int>(StoreLevelSettings.DesignLimit) ?? 0;

        return limit > 0 ? limit : Convert.ToInt32(StoreLevelSettings.DesignLimit.DefaultValue, CultureInfo.InvariantCulture);
    }

    /// <summary>When a design is made, as its <see cref="ThemeDesignFiles.MetaFileName"/> keeps it: ISO 8601 UTC, which sorts as it reads.</summary>
    protected virtual string GetCreated() => DateTime.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);

    /// <summary>The storefront's catalog, which names its built-in designs and holds the folders an own design starts from.</summary>
    /// <exception cref="ThemeValidationException">There is no such catalog.</exception>
    protected virtual async Task<JObject> GetCatalogAsync(string storeId, string catalogHash, CancellationToken cancellationToken)
    {
        var catalog = schemaCatalogService == null ? null : await schemaCatalogService.GetAsync(storeId, catalogHash, cancellationToken);
        if (string.IsNullOrEmpty(catalog))
        {
            throw new ThemeValidationException(["The storefront's catalog is not there: preview the storefront in the designer first."]);
        }

        try
        {
            return ThemeJson.ParseObject(catalog);
        }
        catch (JsonException)
        {
            throw new ThemeValidationException(["The storefront's catalog is not JSON: preview the storefront in the designer again."]);
        }
    }

    /// <summary>The storefront's built-in designs in its order; none when it sent no catalog, or one that names none.</summary>
    protected virtual async Task<IList<string>> GetCatalogDesignsAsync(string storeId, CancellationToken cancellationToken)
    {
        try
        {
            return ThemeDesignFiles.GetDesigns(await GetCatalogAsync(storeId, null, cancellationToken));
        }
        catch (ThemeValidationException)
        {
            // a list of the designs is not refused for the catalog: the theme's own ones are listed without the built-in ones
            return [];
        }
    }

    protected virtual async Task RestoreDraftsAsync(string storeId, IThemeStorage storage, IList<(string File, string Content)> drafts)
    {
        foreach (var (file, content) in drafts.Reverse())
        {
            try
            {
                if (content == null)
                {
                    await storage.RemoveAsync([file]);
                }
                else
                {
                    await storage.WriteAsync(file, content);
                }
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Could not put back the draft {File} of theme {Theme} (store {StoreId}) after a failed save of its design.",
                    file, storage.ThemeName, storeId);
            }
        }
    }

    public virtual async Task<ThemePreview> GetPreviewAsync(string storeId, string theme, CancellationToken cancellationToken = default)
    {
        if (await storeService.GetNoCloneAsync(storeId) == null)
        {
            return null;
        }

        // an anonymous read: it never starts the theme's migration
        var storage = await themeStorageFactory.OpenForReadingAsync(storeId, cancellationToken);
        var designs = await ThemeDesigns.ReadAsync(storage, includeDrafts: true);
        var name = theme ?? designs.ShownBuiltIn ?? designs.Shown?.Name;

        var design = name == null ? null : GetPreviewDesign(designs, name);
        if (name != null && design == null)
        {
            return null;
        }

        var result = AbstractTypeFactory<ThemePreview>.TryCreateInstance();
        result.Design = design;
        result.Styles = ThemeStyles.Read(await ReadDraftOrLiveJsonAsync(storage, ThemeStorage.StylesFile));

        if (ThemePaletteValues.ReadColors(await ReadDraftOrLiveJsonAsync(storage, ThemeStorage.PaletteFile)) is { } light)
        {
            result.Palette = AbstractTypeFactory<ThemePalette>.TryCreateInstance();
            result.Palette.Light = light;
            result.Palette.Dark = ThemePaletteValues.ReadColors(await ReadDraftOrLiveJsonAsync(storage, ThemeStorage.DarkPaletteFile));
        }

        return result;
    }

    protected virtual ThemePreviewDesign GetPreviewDesign(ThemeDesigns designs, string name)
    {
        var result = AbstractTypeFactory<ThemePreviewDesign>.TryCreateInstance();
        result.Name = name;
        if (ThemeDesignFiles.IsBuiltInName(name))
        {
            return result;
        }

        if (designs.Find(name) is not { IsActive: true, IsBuilt: true } design)
        {
            return null;
        }

        result.Css = design.Css;
        result.SourcesHash = design.SourcesHash;
        result.BuiltWith = design.Build.BuiltWith;
        result.Fonts = ThemeDesignFiles.ReadFonts(design.Files, name);
        result.Preset = AbstractTypeFactory<ThemePalette>.TryCreateInstance();
        result.Preset.Light = ThemeDesignFiles.ReadPreset(design.Files, ThemeDesignFiles.GetLightPresetPath(name));
        result.Preset.Dark = ThemeDesignFiles.ReadPreset(design.Files, ThemeDesignFiles.GetDarkPresetPath(name));
        result.Styles = ThemeDesignFiles.ReadStyles(design.Files, name);

        return result;
    }

    private static async Task<JToken> ReadDraftOrLiveJsonAsync(IThemeStorage storage, string file)
    {
        try
        {
            return await ReadDraftOrLiveAsync(storage, file) is { } content ? ThemeJson.Parse(content) : null;
        }
        catch (JsonReaderException)
        {
            return null;
        }
    }

    private static async Task<string> ReadDraftOrLiveAsync(IThemeStorage storage, string file) =>
        await storage.ReadAsync(storage.GetDraftPath(file)) ?? await storage.ReadAsync(file);

    /// <summary>The checks of the sources, as <see cref="ThemeDesignFiles.Validate"/>.</summary>
    public virtual IList<string> ValidateSources(string name, IDictionary<string, string> files) =>
        ThemeDesignFiles.Validate(name, files, url => urlPolicy?.IsAssetUrl(url) == true);

    protected virtual ThemeCssValidator CreateCssValidator() => new(urlPolicy);

    protected virtual IList<string> ValidateCssRequest(ThemeDesignCssSaveRequest request)
    {
        var errors = new List<string>();
        if (string.IsNullOrEmpty(ThemeDesignFiles.WithoutByteOrderMark(request.Css)))
        {
            errors.Add("css: empty.");
        }

        if (!ThemeDesignFiles.IsHash(request.SourcesHash))
        {
            errors.Add("sourcesHash: not a SHA-256 in lowercase hex.");
        }

        if (request.Theme != null && !ThemeDesignFiles.IsName(request.Theme))
        {
            errors.Add("theme: the name of one of the theme's own designs, as \"sb-acme\".");
        }

        if (string.IsNullOrWhiteSpace(request.BuiltWith) || request.BuiltWith.Length > ThemeDesignFiles.MaxBuiltWithLength || request.BuiltWith.Any(char.IsControl))
        {
            errors.Add($"builtWith: the storefront's version, at most {ThemeDesignFiles.MaxBuiltWithLength} characters.");
        }

        return errors;
    }

    /// <param name="design">The design whose sources the result holds; null for none.</param>
    protected virtual ThemeDesignSources ToSources(ThemeDesigns designs, ThemeDesignState design)
    {
        ArgumentNullException.ThrowIfNull(designs);

        var result = AbstractTypeFactory<ThemeDesignSources>.TryCreateInstance();
        result.Choice = designs.ShownBuiltIn ?? designs.Shown?.Name;
        if (design is { HasDesign: true })
        {
            result.Theme = design.Name;
            result.Title = design.Title;
            result.Base = design.Base;
            result.Files = new Dictionary<string, string>(design.Files, StringComparer.Ordinal);
            result.SourcesHash = design.SourcesHash;
            result.Build = design.Css == null ? null : design.Build;
            result.Stale = !design.IsBuilt;
            result.IsLive = design.IsLive;
        }

        // the deleted design read, else the deleted one chosen, else the last one deleted
        var deleted = design is { IsDeleted: true, HasDesign: true } ? design : designs.Find(designs.Choice);
        if (deleted is not { IsDeleted: true, HasDesign: true })
        {
            deleted = designs.Designs.LastOrDefault(x => x.IsDeleted && x.HasDesign);
        }

        if (deleted != null)
        {
            result.Deleted = AbstractTypeFactory<ThemeDesignDeleted>.TryCreateInstance();
            result.Deleted.Theme = deleted.Name;
            result.Deleted.Title = deleted.Title;
        }

        return result;
    }

    /// <summary>What a dry run answers for a design it would make: its sources, no CSS built from them yet, and the design the store would show.</summary>
    /// <param name="choice">The choice the call would write; null leaves the one there is.</param>
    protected virtual ThemeDesignSources ToNewSources(ThemeDesigns designs, string name, string title, string baseDesign, IDictionary<string, string> files,
        string choice)
    {
        ArgumentNullException.ThrowIfNull(files);

        var result = ToSources(designs, null);
        result.Choice = choice ?? result.Choice;
        result.Theme = name;
        result.Title = title;
        result.Base = baseDesign;
        result.Files = new Dictionary<string, string>(files, StringComparer.Ordinal);
        result.SourcesHash = ThemeDesignFiles.ComputeSourcesHash(files);
        result.Stale = true;

        return result;
    }

    protected virtual ThemeDesignSummary ToSummary(ThemeDesignState design)
    {
        ArgumentNullException.ThrowIfNull(design);

        var result = AbstractTypeFactory<ThemeDesignSummary>.TryCreateInstance();
        result.Name = design.Name;
        result.Title = design.Title;
        result.Base = design.Base;
        result.Created = design.Created;
        result.Deleted = design.IsDeleted;
        result.HasDraft = design.HasDraft;
        result.IsLive = design.IsLive;
        result.Stale = !design.IsBuilt;
        result.SourcesHash = design.SourcesHash;
        result.Status = GetStatus(design);

        return result;
    }

    protected virtual string GetStatus(ThemeDesignState design)
    {
        ArgumentNullException.ThrowIfNull(design);

        if (design.IsDeleted)
        {
            return ThemeDesignStatus.Deleted;
        }

        if (design.IsBroken)
        {
            return ThemeDesignStatus.Broken;
        }

        if (!design.IsLive)
        {
            return ThemeDesignStatus.New;
        }

        return design.HasDraft ? ThemeDesignStatus.Changed : ThemeDesignStatus.Published;
    }
}
