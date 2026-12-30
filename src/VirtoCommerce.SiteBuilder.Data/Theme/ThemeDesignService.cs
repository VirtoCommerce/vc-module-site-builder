using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Microsoft.Extensions.Logging;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using VirtoCommerce.AssetsModule.Core.Services;
using VirtoCommerce.ContentModule.Core;
using VirtoCommerce.SiteBuilder.Core.Events;
using VirtoCommerce.SiteBuilder.Core.Models;
using VirtoCommerce.SiteBuilder.Core.Theme;
using VirtoCommerce.SiteBuilder.Data.Extensions;
using VirtoCommerce.Platform.Core.Common;
using VirtoCommerce.Platform.Core.DistributedLock;
using VirtoCommerce.Platform.Core.Events;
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
    IFileExtensionService fileExtensionService,
    ILogger<ThemeDesignService> logger,
    ISchemaCatalogService schemaCatalogService,
    ThemeCssValidator cssValidator,
    IEventPublisher eventPublisher,
    IThemePaletteService themePaletteService) : IThemeDesignService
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

    public virtual async Task<ThemeDesignSources> GetSourcesAsync(string storeId, string name, CancellationToken cancellationToken = default)
    {
        var storage = await themeStorageFactory.OpenAsync(storeId, cancellationToken);
        var designs = await ThemeDesigns.ReadForAsync(storage, name);

        return ToSources(designs, FindDesign(designs, name));
    }

    public virtual async Task<string> GetChoiceAsync(string storeId, CancellationToken cancellationToken = default)
    {
        var storage = await themeStorageFactory.OpenAsync(storeId, cancellationToken);

        return (await ThemeDesigns.ReadForShownNameAsync(storage)).ShownName;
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

        // a client that builds an empty list by mistake must not lose the design
        if (request.Files is not { Count: > 0 } files)
        {
            throw new ThemeValidationException(["files: missing; send every file of the design. A save does not delete a design: its deletion is a request of its own."]);
        }

        var title = request.Title?.Trim();

        // the publication takes the same lock: the sources it checks are those it puts live
        return await ExecuteAsync(storeId, request.DryRun, x => ReadForSaveAsync(x, request.Name), async (storage, designs, lockToken) =>
        {
            var design = FindDesign(designs, request.Name);
            if (!ThemeDesignFiles.CanReplaceSources(request.BaseHash, design?.SourcesHash, files))
            {
                throw new SiteBuilderContentConflictException(ConflictMessage);
            }

            CheckFolder(request.Name, files, title);
            CheckNotDeleted(design, "change it");

            var drafts = await GetSourcesDraftsAsync(storeId, designs, design, request.Name, files, title);
            if (request.DryRun)
            {
                await CheckFileExtensionsAsync(storage, drafts);

                return ToSavedSources(designs, design, request.Name, files, title);
            }

            var saved = await SaveDraftsAsync(storeId, storage, designs, drafts, lockToken, cancellationToken);

            return ToSources(saved, FindDesign(saved, request.Name));
        }, cancellationToken);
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
            return GetFirstSourcesDrafts(design, name, files, title);
        }

        (string File, string Content) sources = (ThemeDesignFiles.GetSourcesFile(name), ThemeDesignState.SerializeSources(files));

        return title == null || string.Equals(title, design.Title, StringComparison.Ordinal)
            ? [sources]
            : [(ThemeDesignFiles.GetMetaFile(name), design.SerializeMeta(title: title)), sources];
    }

    /// <summary>The drafts of the first sources under a name, with what the store has of the design; what the store shows stays.</summary>
    /// <param name="design">Null for a new design.</param>
    /// <param name="title">Null leaves the title.</param>
    protected virtual IList<(string File, string Content)> GetFirstSourcesDrafts(ThemeDesignState design, string name, IDictionary<string, string> files,
        string title)
    {
        var meta = ThemeDesignState.SerializeMeta(title ?? design?.Title, design?.Base, design?.Created ?? GetCreated());

        return GetNewDesignDrafts(name, meta, files, choice: null);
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
        var result = ToNewSources(designs, name, title ?? design?.Title, design?.Base, files, designs.GetShownWith(name));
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

    // the designs as they are once the drafts are written; with none to write, as they were read
    private async Task<ThemeDesigns> SaveDraftsAsync(string storeId, IThemeStorage storage, ThemeDesigns designs, IList<(string File, string Content)> drafts,
        CancellationToken cancellationToken, CancellationToken requestToken)
    {
        if (drafts.Count == 0)
        {
            return designs;
        }

        await WriteDraftsAsync(storeId, storage, designs, drafts, cancellationToken, requestToken);

        return await designs.ReadAgainAsync(storage, drafts.Select(x => x.File));
    }

    public virtual Task<ThemeDesignSources> SaveChoiceAsync(string storeId, ThemeDesignChoiceSaveRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        return SaveChoiceCoreAsync(storeId, request, cancellationToken);
    }

    private async Task<ThemeDesignSources> SaveChoiceCoreAsync(string storeId, ThemeDesignChoiceSaveRequest request, CancellationToken cancellationToken)
    {
        var name = string.IsNullOrWhiteSpace(request.Name) ? null : request.Name.Trim();
        await CheckChoiceAsync(storeId, name, request.CatalogHash, cancellationToken);

        return await ExecuteAsync(storeId, request.DryRun, x => ReadNamedAsync(x, ThemeDesignFiles.IsName(name) ? name : null), async (storage, designs, lockToken) =>
        {
            var design = designs.Find(name);
            if (ThemeDesignFiles.IsName(name))
            {
                CheckOwnChoice(design, name);
            }

            // no name is no choice: the draft deletes the live file
            IList<(string File, string Content)> drafts = [(ThemeDesignFiles.ChoiceFile, name == null ? null : ThemeDesignState.SerializeChoice(name))];
            if (request.DryRun)
            {
                await CheckFileExtensionsAsync(storage, drafts);
                var preview = designs.WithChoice(name);

                return ToSources(preview, FindDesign(preview, design?.Name));
            }

            var saved = await SaveDraftsAsync(storeId, storage, designs, drafts, lockToken, cancellationToken);

            return ToSources(saved, FindDesign(saved, design?.Name));
        }, cancellationToken);
    }

    /// <summary>
    /// A design is chosen by its name: an own one, or a built-in one the storefront's catalog offers. The storefront's default is chosen
    /// without a catalog: it is the way back from a built-in design the storefront no longer has.
    /// </summary>
    /// <param name="name">Null for the storefront's default.</param>
    /// <exception cref="ThemeValidationException">The name is of neither.</exception>
    protected virtual async Task CheckChoiceAsync(string storeId, string name, string catalogHash, CancellationToken cancellationToken)
    {
        if (name == null || ThemeDesignFiles.IsName(name))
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
        if (!ThemeDesignCatalog.GetDesigns(catalog).Contains(name, StringComparer.Ordinal))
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

        return await ExecuteAsync(storeId, request.DryRun, ReadAllAsync, async (storage, designs, lockToken) =>
        {
            await CheckLimitAsync(storeId, designs);

            var name = GetFreeName(designs, title);
            var files = await GetFilesWithLookAsync(storage, name, example);
            var choice = request.KeepChoice ? null : ThemeDesignState.SerializeChoice(name);
            var drafts = GetNewDesignDrafts(name, ThemeDesignState.SerializeMeta(title, baseDesign, GetCreated()), files, choice);
            if (request.DryRun)
            {
                await CheckFileExtensionsAsync(storage, drafts);

                return ToNewSources(designs, name, title, baseDesign, files, request.KeepChoice ? null : name);
            }

            var saved = await SaveDraftsAsync(storeId, storage, designs, drafts, lockToken, cancellationToken);

            return ToSources(saved, saved.Find(name));
        }, cancellationToken);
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

        var example = ThemeDesignCatalog.GetExample(catalog, baseDesign)
            ?? throw new ThemeValidationException([$"base: the storefront has no example to start a design from \"{baseDesign}\": update it."]);
        ThrowIfAny(ValidateSources(ThemeDesignFiles.ExampleName, example).Select(x => $"the storefront's example: {x}").ToList());

        return example;
    }

    /// <summary>A new design's files: it starts as the built-in design looks in the store, so the theme's colors and styles are its own.</summary>
    /// <exception cref="ThemeValidationException">The theme's colors or styles fail the checks of a design.</exception>
    protected virtual async Task<IDictionary<string, string>> GetFilesWithLookAsync(IThemeStorage storage, string name, IDictionary<string, string> example)
    {
        var files = ThemeDesignFiles.WithLook(ThemeDesignFiles.RenameExample(example, name), name,
            await ThemeStorage.ReadDraftOrLiveAsync(storage, ThemeStorage.PaletteFile),
            await ThemeStorage.ReadDraftOrLiveAsync(storage, ThemeStorage.DarkPaletteFile),
            await ThemeStorage.ReadDraftOrLiveAsync(storage, ThemeStorage.StylesFile));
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

        return await ExecuteAsync(storeId, request.DryRun, x => ReadNamedAsync(x, request.Name), async (storage, designs, lockToken) =>
        {
            var design = GetDesign(designs, request.Name, "rename");
            if (request.BaseHash == null)
            {
                throw new SiteBuilderContentVersionRequiredException(VersionRequiredMessage);
            }

            if (!string.Equals(request.BaseHash, design.SourcesHash, StringComparison.Ordinal))
            {
                throw new SiteBuilderContentConflictException(ConflictMessage);
            }

            CheckNotDeleted(design, "rename it");

            // the name stays, as the design's CSS is scoped to it: the title is all a renaming changes
            IList<(string File, string Content)> drafts = string.Equals(title, design.Title, StringComparison.Ordinal)
                ? []
                : [(ThemeDesignFiles.GetMetaFile(design.Name), design.SerializeMeta(title: title))];
            if (request.DryRun)
            {
                await CheckFileExtensionsAsync(storage, drafts);

                var preview = ToSources(designs, design);
                preview.Title = title;

                return preview;
            }

            var saved = await SaveDraftsAsync(storeId, storage, designs, drafts, lockToken, cancellationToken);

            return ToSources(saved, saved.Find(design.Name));
        }, cancellationToken);
    }

    public virtual async Task<ThemeDesignSources> DeleteAsync(string storeId, string name, string baseHash, bool dryRun,
        CancellationToken cancellationToken = default)
    {
        return await ExecuteAsync(storeId, dryRun, x => ReadNamedAsync(x, name), async (storage, designs, lockToken) =>
        {
            var design = GetDesignToDelete(designs, name);
            CheckDeletedVersion(design, baseHash);

            // deleted already, it stays as it is; its files stay until the next publication removes them, and so does the choice
            IList<(string File, string Content)> drafts = design.IsDeleted
                ? []
                : [(ThemeDesignFiles.GetMetaFile(design.Name), design.SerializeMeta(deleted: true))];
            if (dryRun)
            {
                await CheckFileExtensionsAsync(storage, drafts);
                var left = designs.WithDeleted(design);

                return ToSources(left, FindDesign(left, name));
            }

            var saved = await SaveDraftsAsync(storeId, storage, designs, drafts, lockToken, cancellationToken);

            return ToSources(saved, FindDesign(saved, name));
        }, cancellationToken);
    }

    /// <summary>The design a deletion is of, which may be one whose sources do not read, or one deleted already.</summary>
    /// <exception cref="ThemeValidationException">There is none.</exception>
    protected virtual ThemeDesignState GetDesignToDelete(ThemeDesigns designs, string name)
    {
        ArgumentNullException.ThrowIfNull(designs);

        var design = FindDesign(designs, name);
        if (design != null)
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

    public virtual async Task<ThemeDesignSources> RestoreAsync(string storeId, string name, bool dryRun, CancellationToken cancellationToken = default)
    {
        return await ExecuteAsync(storeId, dryRun, x => ReadNamedAsync(x, name), async (storage, designs, lockToken) =>
        {
            var design = name == null ? GetDeletedToRestore(designs) : designs.Find(name);
            if (design is not { CanUndoDelete: true })
            {
                throw new ThemeValidationException([GetNoDesignError(design, name)]);
            }

            // brought back already, it stays as it is
            IList<(string File, string Content)> drafts = design.IsDeleted
                ? [(ThemeDesignFiles.GetMetaFile(design.Name), design.SerializeMeta(deleted: false))]
                : [];
            if (dryRun)
            {
                await CheckFileExtensionsAsync(storage, drafts);

                var preview = ToSources(designs, design);
                preview.Choice = designs.GetShownWith(design.Name);

                return preview;
            }

            var saved = await SaveDraftsAsync(storeId, storage, designs, drafts, lockToken, cancellationToken);

            return ToSources(saved, saved.Find(design.Name));
        }, cancellationToken);
    }

    public virtual async Task<ThemeDesignSources> ResetLookAsync(string storeId, string name, string baseHash, bool dryRun,
        CancellationToken cancellationToken = default)
    {
        return await ExecuteAsync(storeId, dryRun, x => ReadNamedAsync(x, name), async (storage, designs, lockToken) =>
        {
            var design = designs.Find(name) is { CanGoBackToLive: true } broken ? broken : GetDesign(designs, name, "take back");
            var live = await ThemeDesigns.ReadOneAsync(storage, design.Name, includeDrafts: false);
            CheckReset(design, live, baseHash);

            // a build of the live sources is kept: it may be of a newer storefront than the live one
            var takesLiveBuild = !design.IsBuiltFrom(live.SourcesHash) && live.IsBuilt;
            var drafts = await GetLiveDraftsAsync(storage, design.Name, takesLiveBuild);
            if (dryRun)
            {
                await CheckFileExtensionsAsync(storage, drafts);

                return ToResetSources(designs, design, live, takesLiveBuild);
            }

            var saved = await SaveDraftsAsync(storeId, storage, designs, drafts, lockToken, cancellationToken);

            return ToSources(saved, saved.Find(design.Name));
        }, cancellationToken);
    }

    /// <summary>A reset takes back a design that is not deleted and was published, from the sources the request read.</summary>
    /// <param name="live">The design as it is live; null when it was never published.</param>
    /// <exception cref="SiteBuilderContentVersionRequiredException"><paramref name="baseHash"/> is null for a design that has a hash.</exception>
    /// <exception cref="SiteBuilderContentConflictException">The sources changed since <paramref name="baseHash"/> and are not the live ones.</exception>
    /// <exception cref="ThemeValidationException">The design is deleted, or was never published.</exception>
    protected virtual void CheckReset(ThemeDesignState design, ThemeDesignState live, string baseHash)
    {
        ArgumentNullException.ThrowIfNull(design);

        // a broken design has no hash, so its reset names none
        if (baseHash == null && design.SourcesHash != null)
        {
            throw new SiteBuilderContentVersionRequiredException(VersionRequiredMessage);
        }

        // sources that are the live ones already pass: a reset sent again has nothing left to discard
        if (!string.Equals(baseHash ?? string.Empty, design.SourcesHash ?? string.Empty, StringComparison.Ordinal) &&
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
        ArgumentNullException.ThrowIfNull(designs);
        ArgumentNullException.ThrowIfNull(design);
        ArgumentNullException.ThrowIfNull(live);

        // of a broken design ToSources answers nothing, so all of it is filled in
        var result = ToSources(designs, design);
        result.Choice = designs.GetShownWith(design.Name);
        result.Name = design.Name;
        result.Title = design.Title;
        result.Base = design.Base;
        result.IsLive = true;
        result.Files = new Dictionary<string, string>(live.Files, StringComparer.Ordinal);
        result.SourcesHash = live.SourcesHash;
        result.Stale = !takesLiveBuild && !design.IsBuiltFrom(live.SourcesHash);
        var built = takesLiveBuild ? live : design;
        result.Build = built.Css == null ? null : built.Build;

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

        return await ExecuteLockedAsync(storeId, x => ThemeDesigns.ReadForAsync(x, request.Name), async (storage, designs, lockToken) =>
        {
            var design = FindDesign(designs, request.Name);
            if (design is not { HasDesign: true })
            {
                throw new ThemeValidationException([request.Name == null
                    ? "The theme has no design to build: save its sources first."
                    : $"The theme has no design \"{request.Name}\" to build: save its sources first."]);
            }

            CheckNotDeleted(design, "build it");

            // the hash sent is not trusted: the one of the stored sources must be it
            if (!string.Equals(request.SourcesHash, design.SourcesHash, StringComparison.Ordinal))
            {
                throw new SiteBuilderContentConflictException(
                    "The CSS was built from other sources than the theme holds now: build it again from the sources as they are.");
            }

            ThrowIfAny(cssValidator.Validate(css, design.Name));

            var build = AbstractTypeFactory<ThemeDesignBuild>.TryCreateInstance();
            build.SourcesHash = design.SourcesHash;
            build.BuiltWith = request.BuiltWith;
            build.CssHash = ThemeDesignFiles.ComputeHash(css);

            await WriteDraftsAsync(storeId, storage, designs, [(ThemeDesignFiles.GetBuildFile(design.Name), ThemeDesignState.SerializeBuild(css, build))],
                lockToken, cancellationToken);

            return build;
        }, cancellationToken);
    }

    public virtual async Task<string> GetDesignCssAsync(string storeId, string name, CancellationToken cancellationToken = default)
    {
        var storage = await themeStorageFactory.OpenAsync(storeId, cancellationToken);
        var design = name == null
            ? (await ThemeDesigns.ReadForAsync(storage, null)).Default
            : await ThemeDesigns.ReadOneAsync(storage, name, includeDrafts: true);

        return design is { HasDesign: true } ? design.Css : null;
    }

    /// <summary>
    /// Writes the drafts of design files, each as <see cref="ThemeDesignState.WriteDraftAsync"/> does, once the platform's whitelist allows
    /// every one; a failure puts back the drafts written before it.
    /// </summary>
    /// <param name="designs">The designs the call read, which keep the files changed.</param>
    /// <param name="cancellationToken">Cancelled when the theme lock is lost: another server may hold it, so nothing more is written.</param>
    /// <param name="requestToken">The request's own token: cancelled with it the lock is still held, so the drafts go back.</param>
    /// <exception cref="ThemeValidationException">The platform refuses a file.</exception>
    protected virtual async Task WriteDraftsAsync(string storeId, IThemeStorage storage, ThemeDesigns designs, IList<(string File, string Content)> drafts,
        CancellationToken cancellationToken, CancellationToken requestToken)
    {
        await CheckFileExtensionsAsync(storage, drafts);

        var previousDrafts = new List<(string File, string Content)>();
        try
        {
            foreach (var (file, content) in drafts)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var draftFile = storage.GetDraftPath(file);
                previousDrafts.Add((draftFile, await storage.ReadAsync(draftFile)));
                if (await ThemeDesignState.WriteDraftAsync(storage, file, content, logger))
                {
                    designs.ChangedFiles.Add(file);
                }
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

    /// <summary>What a write checks before it stores the first draft, and a dry run instead of storing any.</summary>
    /// <exception cref="ThemeValidationException">The platform's whitelist refuses a file.</exception>
    protected virtual Task CheckFileExtensionsAsync(IThemeStorage storage, IList<(string File, string Content)> drafts) =>
        ThemeFileExtensions.CheckAsync(fileExtensionService, drafts.Select(x => storage.GetDraftPath(x.File)));

    /// <summary>
    /// Under the store's theme lock, <paramref name="action"/> gets the designs read with their drafts and the lock's token. The event of the
    /// files it changed is published once the lock is released.
    /// </summary>
    /// <param name="read">Reads the designs the action needs; every one for an action whose answer depends on the others.</param>
    protected virtual async Task<T> ExecuteLockedAsync<T>(string storeId, Func<IThemeStorage, Task<ThemeDesigns>> read,
        Func<IThemeStorage, ThemeDesigns, CancellationToken, Task<T>> action, CancellationToken cancellationToken)
    {
        var storage = await themeStorageFactory.OpenAsync(storeId, cancellationToken);

        var (result, changedFiles) = await distributedLock.ExecuteAsync(
            ThemeStorage.GetLockResource(storeId),
            async lockToken =>
            {
                var designs = await read(storage);

                return (await action(storage, designs, lockToken), designs.ChangedFiles);
            },
            cancellationToken: cancellationToken);
        await PublishChangedEventAsync(changedFiles.Select(storage.GetPath), cancellationToken);

        return result;
    }

    /// <param name="paths">The files changed, by their path with the theme folder.</param>
    protected virtual async Task PublishChangedEventAsync(IEnumerable<string> paths, CancellationToken cancellationToken)
    {
        var entries = paths.Select(CreateChangedEntry).ToList();
        if (entries.Count > 0)
        {
            await eventPublisher.Publish(new SiteBuilderContentChangedEvent(ContentConstants.ContentTypes.Themes, entries), cancellationToken);
        }
    }

    protected virtual GenericChangedEntry<FileEntity> CreateChangedEntry(string path)
    {
        var file = AbstractTypeFactory<FileEntity>.TryCreateInstance();
        file.Path = path;
        file.Type = ContentConstants.ContentTypes.Themes;

        return new GenericChangedEntry<FileEntity>(file, EntryState.Modified);
    }

    /// <summary>
    /// As <see cref="ExecuteLockedAsync{T}"/>; a dry run, which writes nothing, reads the designs without the lock, and
    /// <paramref name="action"/> gets the request's token.
    /// </summary>
    protected virtual async Task<T> ExecuteAsync<T>(string storeId, bool dryRun, Func<IThemeStorage, Task<ThemeDesigns>> read,
        Func<IThemeStorage, ThemeDesigns, CancellationToken, Task<T>> action, CancellationToken cancellationToken)
    {
        if (!dryRun)
        {
            return await ExecuteLockedAsync(storeId, read, action, cancellationToken);
        }

        var storage = await themeStorageFactory.OpenAsync(storeId, cancellationToken);

        return await action(storage, await read(storage), cancellationToken);
    }

    private static Task<ThemeDesigns> ReadAllAsync(IThemeStorage storage) => ThemeDesigns.ReadAsync(storage, includeDrafts: true);

    // an edit of one design leaves the others unread, as the store's theme lock is held meanwhile; one that names none may be of any of them
    private static Task<ThemeDesigns> ReadNamedAsync(IThemeStorage storage, string name) =>
        name == null ? ReadAllAsync(storage) : ThemeDesigns.ReadForAsync(storage, name);

    // a new design counts against the limit, so it takes the other designs
    private static async Task<ThemeDesigns> ReadForSaveAsync(IThemeStorage storage, string name)
    {
        var designs = await ReadNamedAsync(storage, name);

        return name == null || designs.Find(name) is { HasDesign: true } ? designs : await ReadAllAsync(storage);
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

        return await ExecuteAsync(storeId, dryRun, ReadAllAsync, async (storage, designs, lockToken) =>
        {
            var source = GetDesignToCopy(designs, copyOf);
            await CheckLimitAsync(storeId, designs);

            var copyTitle = title ?? GetCopyTitle(source);
            var name = GetFreeName(designs, copyTitle);
            var files = ThemeDesignFiles.RenameDesign(source.Files, source.Name, name);
            // a longer name makes the files larger, and a copy over a limit could be neither saved nor published
            ThrowIfAny(ValidateSources(name, files));

            var drafts = GetNewDesignDrafts(name, ThemeDesignState.SerializeMeta(copyTitle, source.Base, GetCreated()), files, choice: null);
            if (dryRun)
            {
                await CheckFileExtensionsAsync(storage, drafts);

                return ToNewSources(designs, name, copyTitle, source.Base, files, null);
            }

            var saved = await SaveDraftsAsync(storeId, storage, designs, drafts, lockToken, cancellationToken);

            return ToSources(saved, saved.Find(name));
        }, cancellationToken);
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
            // never between the two halves of an emoji
            var length = ThemeDesignFiles.TitleMaxLength - suffix.Length;
            title = title[..(char.IsHighSurrogate(title[length - 1]) ? length - 1 : length)].TrimEnd();
        }

        return title + suffix;
    }

    /// <summary>Why the design <paramref name="name"/> names cannot be worked with: there is none, or its sources do not read.</summary>
    protected virtual string GetNoDesignError(ThemeDesignState design, string name)
    {
        if (design is not { IsBroken: true })
        {
            return $"The theme has no design \"{name}\".";
        }

        var error = $"The design \"{design.Title ?? name}\" cannot be read, as its sources are cut short";

        return design.CanGoBackToLive
            ? $"{error} in its draft: reset it to its published sources, or save its sources again."
            : $"{error}: delete it, or save its sources again.";
    }

    /// <summary>The design a restore that names none brings back: the deleted one chosen, else the only one deleted.</summary>
    /// <exception cref="ThemeValidationException">None was deleted, or several were and none is chosen.</exception>
    protected virtual ThemeDesignState GetDeletedToRestore(ThemeDesigns designs)
    {
        ArgumentNullException.ThrowIfNull(designs);

        if (designs.Find(designs.Choice) is { IsDeleted: true, CanUndoDelete: true } chosen)
        {
            return chosen;
        }

        var deleted = designs.Designs.Where(x => x.IsDeleted && x.CanUndoDelete).ToList();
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
        var catalog = await schemaCatalogService.GetAsync(storeId, catalogHash, cancellationToken);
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
            return ThemeDesignCatalog.GetDesigns(await GetCatalogAsync(storeId, null, cancellationToken));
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
                if (content != null)
                {
                    await storage.WriteAsync(file, content);
                }
                // the write may have failed before it made the draft, and a file system throws on a file that is not there
                else if (await storage.ExistsAsync(file))
                {
                    await storage.RemoveAsync([file]);
                }
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Could not put back the draft {File} of theme {Theme} (store {StoreId}) after a failed save of its design.",
                    file, storage.ThemeName, storeId);
            }
        }
    }

    /// <summary>The checks of the sources, as <see cref="ThemeDesignValidator.Validate"/>.</summary>
    public virtual IList<string> ValidateSources(string name, IDictionary<string, string> files) =>
        ThemeDesignValidator.Validate(name, files, url => urlPolicy?.IsAssetUrl(url) == true);

    public virtual async Task<IList<string>> CheckColorsAsync(string storeId, string name, IDictionary<string, string> files,
        CancellationToken cancellationToken = default)
    {
        var catalog = await schemaCatalogService.GetCatalogObjectAsync(storeId, hash: null, cancellationToken);

        return ThemeShownColors.CheckDesign(themePaletteService, name, files, ThemeShownColors.GetTokens(catalog));
    }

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

        if (request.Name != null && !ThemeDesignFiles.IsName(request.Name))
        {
            errors.Add("name: the name of one of the theme's own designs, as \"sb-acme\".");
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
        result.Choice = designs.ShownName;
        if (design is { HasDesign: true })
        {
            result.Name = design.Name;
            result.Title = design.Title;
            result.Base = design.Base;
            result.Files = new Dictionary<string, string>(design.Files, StringComparer.Ordinal);
            result.SourcesHash = design.SourcesHash;
            result.Build = design.Css == null ? null : design.Build;
            result.Stale = !design.IsBuilt;
            result.IsLive = design.IsLive;
        }

        // the deleted design read, else the deleted one chosen, else the newest one deleted
        var deleted = design is { IsDeleted: true, HasDesign: true } ? design : designs.Find(designs.Choice);
        if (deleted is not { IsDeleted: true, HasDesign: true })
        {
            deleted = designs.Designs.LastOrDefault(x => x.IsDeleted && x.HasDesign);
        }

        if (deleted != null)
        {
            result.Deleted = AbstractTypeFactory<ThemeDesignDeleted>.TryCreateInstance();
            result.Deleted.Name = deleted.Name;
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
        result.Name = name;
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
        result.CanUndoDelete = design.CanUndoDelete;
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
