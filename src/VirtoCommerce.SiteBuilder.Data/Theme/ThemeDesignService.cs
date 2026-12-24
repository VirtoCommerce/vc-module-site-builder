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

        return ToSources(designs, theme == null ? designs.Default : designs.Find(theme));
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
            var design = request.Theme == null ? designs.Default : designs.Find(request.Theme);
            if (!ThemeDesignFiles.CanReplaceSources(request.BaseHash, design?.SourcesHash, files))
            {
                throw new SiteBuilderContentConflictException(ConflictMessage);
            }

            if (files.Count == 0)
            {
                if (request.DryRun)
                {
                    return ToSources(designs, design);
                }

                if (design is { IsDeleted: false })
                {
                    await WriteDeletionAsync(storeId, storage, designs, design, lockToken, cancellationToken);
                }

                var deleted = await ThemeDesigns.ReadAsync(storage, includeDrafts: true);
                return ToSources(deleted, deleted.Default);
            }

            CheckFolder(request.Theme, files, title);

            if (design is { IsDeleted: true, HasDesign: true })
            {
                throw new ThemeValidationException([$"The design \"{design.Title ?? design.Name}\" is deleted: bring it back first to change it."]);
            }

            // the whole folder is one file, so a save of a design is one write; a new one is made with what the owner calls it
            var drafts = new List<(string File, string Content)>
            {
                (ThemeDesignFiles.GetSourcesFile(request.Theme), ThemeDesignState.SerializeSources(files)),
            };

            if (design is not { HasDesign: true })
            {
                if (design == null)
                {
                    await CheckLimitAsync(storeId, designs);
                }

                drafts.Insert(0, (ThemeDesignFiles.GetMetaFile(request.Theme),
                    ThemeDesignState.SerializeMeta(title ?? design?.Title, design?.Base, design?.Created ?? GetCreated())));
                if (GetChoiceForNewDesign(designs) is { } choice)
                {
                    drafts.Add((ThemeDesignFiles.ChoiceFile, ThemeDesignState.SerializeChoice(choice)));
                }
            }
            else if (title != null && !string.Equals(title, design.Title, StringComparison.Ordinal))
            {
                drafts.Insert(0, (ThemeDesignFiles.GetMetaFile(design.Name), design.SerializeMeta(title: title)));
            }

            if (request.DryRun)
            {
                var isShown = design is not { HasDesign: true } && IsNewDesignShown(designs, request.Theme);
                var preview = ToNewSources(designs, request.Theme, title ?? design?.Title, design?.Base, files, isShown ? request.Theme : null);
                preview.IsLive = design is { IsLive: true };
                preview.Stale = design?.IsBuiltFrom(preview.SourcesHash) != true;

                return preview;
            }

            await WriteDraftsAsync(storeId, storage, drafts, lockToken, cancellationToken);

            var result = await ThemeDesigns.ReadAsync(storage, includeDrafts: true);
            return ToSources(result, result.Find(request.Theme));
        });
    }

    private void CheckFolder(string name, IDictionary<string, string> files, string title)
    {
        var errors = new List<string>(ValidateSources(name, files));
        if (title != null && ThemeDesignFiles.GetTitleError(title) is { } titleError)
        {
            errors.Add(titleError);
        }

        if (errors.Count > 0)
        {
            throw new ThemeValidationException([.. errors]);
        }
    }

    public virtual async Task<ThemeDesignSources> SaveChoiceAsync(string storeId, ThemeDesignChoiceSaveRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var name = request.Name?.Trim();
        if (!ThemeDesignFiles.IsBuiltInName(name) && !ThemeDesignFiles.IsName(name))
        {
            throw new ThemeValidationException(["name: a built-in design of the storefront, as \"classic\", or the name of one of the theme's own designs."]);
        }

        if (ThemeDesignFiles.IsBuiltInName(name))
        {
            var catalogDesigns = ThemeDesignFiles.GetDesigns(await GetCatalogAsync(storeId, request.CatalogHash, cancellationToken));
            if (catalogDesigns == null || !catalogDesigns.Contains(name, StringComparer.Ordinal))
            {
                throw new ThemeValidationException([$"name: the storefront has no built-in design \"{name}\"."]);
            }
        }

        return await ExecuteAsync(storeId, request.DryRun, cancellationToken, async (storage, designs, lockToken) =>
        {
            var design = designs.Find(name);
            if (ThemeDesignFiles.IsName(name) && design is not { IsActive: true })
            {
                throw new ThemeValidationException([design is { IsDeleted: true }
                    ? $"name: the design \"{design.Title ?? name}\" is deleted: bring it back first to show it."
                    : $"name: {GetNoDesignError(design, name)}"]);
            }

            if (request.DryRun)
            {
                // a built-in design chosen leaves the theme's only own design as the one read, as the call's answer has it
                var preview = ToSources(designs, design ?? designs.Only);
                preview.Choice = name;

                return preview;
            }

            await WriteDraftsAsync(storeId, storage, [(ThemeDesignFiles.ChoiceFile, ThemeDesignState.SerializeChoice(name))], lockToken, cancellationToken);

            var result = await ThemeDesigns.ReadAsync(storage, includeDrafts: true);
            return ToSources(result, design == null ? result.Default : result.Find(name));
        });
    }

    public virtual async Task<ThemeDesignSources> CreateAsync(string storeId, ThemeDesignCreateRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!string.IsNullOrWhiteSpace(request.CopyOf))
        {
            return await CopyAsync(storeId, request.CopyOf.Trim(), string.IsNullOrWhiteSpace(request.Title) ? null : request.Title.Trim(), request.DryRun,
                cancellationToken);
        }

        var baseDesign = request.Base?.Trim();
        var title = request.Title?.Trim();
        var errors = new List<string>();
        if (!ThemeDesignFiles.IsBuiltInName(baseDesign))
        {
            errors.Add("base: the built-in design the new one starts from, as \"soft\".");
        }

        if (ThemeDesignFiles.GetTitleError(title) is { } titleError)
        {
            errors.Add(titleError);
        }

        if (errors.Count > 0)
        {
            throw new ThemeValidationException([.. errors]);
        }

        var catalog = await GetCatalogAsync(storeId, request.CatalogHash, cancellationToken);
        if (ThemeDesignFiles.GetDesigns(catalog) is not { } catalogDesigns || !catalogDesigns.Contains(baseDesign, StringComparer.Ordinal))
        {
            throw new ThemeValidationException([$"base: the storefront has no built-in design \"{baseDesign}\"."]);
        }

        var example = ThemeDesignFiles.GetExample(catalog, baseDesign)
            ?? throw new ThemeValidationException([$"base: the storefront has no example to start a design from \"{baseDesign}\": update it."]);
        var exampleErrors = ValidateSources(ThemeDesignFiles.ExampleName, example);
        if (exampleErrors.Count > 0)
        {
            throw new ThemeValidationException([.. exampleErrors.Select(x => $"the storefront's example: {x}")]);
        }

        return await ExecuteAsync(storeId, request.DryRun, cancellationToken, async (storage, designs, lockToken) =>
        {
            await CheckLimitAsync(storeId, designs);

            // a name is the design's for good, deleted or not, as its CSS is scoped to it
            var name = ThemeDesignFiles.GetFreeName(title, designs.Designs.Select(x => x.Name).ToHashSet(StringComparer.Ordinal));

            // it starts as the built-in design looks in the store: the theme's colors and styles are the new design's own
            var files = ThemeDesignFiles.WithLook(ThemeDesignFiles.RenameExample(example, name), name,
                await ReadDraftOrLiveAsync(storage, ThemeStorage.PaletteFile),
                await ReadDraftOrLiveAsync(storage, ThemeStorage.DarkPaletteFile),
                await ReadDraftOrLiveAsync(storage, ThemeStorage.StylesFile));
            var lookErrors = ValidateSources(name, files);
            if (lookErrors.Count > 0)
            {
                throw new ThemeValidationException([.. lookErrors.Select(x => $"the theme's colors or styles: {x}")]);
            }

            // a new design has no CSS until the designer's preview builds it, and is the one the store is to show unless the choice is kept
            if (request.DryRun)
            {
                return ToNewSources(designs, name, title, baseDesign, files, request.KeepChoice ? null : name);
            }

            var choice = request.KeepChoice ? GetKeptChoice(designs) : ThemeDesignState.SerializeChoice(name);

            var drafts = new List<(string File, string Content)>
            {
                (ThemeDesignFiles.GetMetaFile(name), ThemeDesignState.SerializeMeta(title, baseDesign, GetCreated())),
                (ThemeDesignFiles.GetSourcesFile(name), ThemeDesignState.SerializeSources(files)),
            };
            if (choice != null)
            {
                drafts.Add((ThemeDesignFiles.ChoiceFile, choice));
            }

            await WriteDraftsAsync(storeId, storage, drafts, lockToken, cancellationToken);

            var result = await ThemeDesigns.ReadAsync(storage, includeDrafts: true);
            return ToSources(result, result.Find(name));
        });
    }

    public virtual async Task<ThemeDesignSources> RenameAsync(string storeId, ThemeDesignRenameRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var title = request.Title?.Trim();
        if (ThemeDesignFiles.GetTitleError(title) is { } titleError)
        {
            throw new ThemeValidationException([titleError]);
        }

        return await ExecuteAsync(storeId, request.DryRun, cancellationToken, async (storage, designs, lockToken) =>
        {
            var design = request.Theme == null ? designs.Default : designs.Find(request.Theme);
            if (design is not { HasDesign: true })
            {
                throw new ThemeValidationException([request.Theme == null
                    ? "The theme has no design of its own to rename, or several: name the one to rename."
                    : GetNoDesignError(design, request.Theme)]);
            }

            if (design.IsDeleted)
            {
                throw new ThemeValidationException([$"The design \"{design.Title ?? design.Name}\" is deleted: bring it back first to rename it."]);
            }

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

            var result = await ThemeDesigns.ReadAsync(storage, includeDrafts: true);
            return ToSources(result, result.Find(design.Name));
        });
    }

    public virtual Task<ThemeDesignSources> DeleteAsync(string storeId, string baseHash, CancellationToken cancellationToken = default) =>
        DeleteAsync(storeId, null, baseHash, cancellationToken);

    public virtual async Task<ThemeDesignSources> DeleteAsync(string storeId, string theme, string baseHash, CancellationToken cancellationToken = default)
    {
        return await ExecuteLockedAsync(storeId, cancellationToken, async (storage, designs, lockToken) =>
        {
            var design = theme == null ? designs.Default : designs.Find(theme);
            if (design is null or { HasDesign: false, IsBroken: false })
            {
                throw new ThemeValidationException([theme == null
                    ? "The theme has no design of its own to delete, or several: name the one to delete."
                    : $"The theme has no design \"{theme}\"."]);
            }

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

            // deleted already, it stays as it is
            if (!design.IsDeleted)
            {
                await WriteDeletionAsync(storeId, storage, designs, design, lockToken, cancellationToken);
            }

            var result = await ThemeDesigns.ReadAsync(storage, includeDrafts: true);
            return ToSources(result, theme == null ? result.Default : result.Find(theme));
        });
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

            var result = await ThemeDesigns.ReadAsync(storage, includeDrafts: true);
            return ToSources(result, result.Find(design.Name));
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
            var design = theme == null ? designs.Default : designs.Find(theme);
            if (design is not { HasDesign: true })
            {
                throw new ThemeValidationException([theme == null
                    ? "The theme has no design of its own to take back, or several: name the one to take back."
                    : GetNoDesignError(design, theme)]);
            }

            // sources that are the live ones already pass: a reset sent again has nothing left to discard
            var live = (await ThemeDesigns.ReadAsync(storage, includeDrafts: false)).Find(design.Name);
            if (!string.Equals(baseHash, design.SourcesHash, StringComparison.Ordinal) &&
                !string.Equals(live?.SourcesHash, design.SourcesHash, StringComparison.Ordinal))
            {
                throw new SiteBuilderContentConflictException(ConflictMessage);
            }

            if (design.IsDeleted)
            {
                throw new ThemeValidationException([$"The design \"{design.Title ?? design.Name}\" is deleted: bring it back first to change it."]);
            }

            if (live is not { HasDesign: true })
            {
                throw new ThemeValidationException([$"The design \"{design.Title ?? design.Name}\" was never published, so it has nothing published to go back to."]);
            }

            // a build of the live sources is kept: it may be of a newer storefront than the live one
            var takesLiveBuild = !design.IsBuiltFrom(live.SourcesHash) && live.IsBuilt;
            if (dryRun)
            {
                var preview = ToSources(designs, design);
                preview.Files = new Dictionary<string, string>(live.Files, StringComparer.Ordinal);
                preview.SourcesHash = live.SourcesHash;
                preview.Stale = !takesLiveBuild && !design.IsBuiltFrom(live.SourcesHash);

                return preview;
            }

            // written as they are live, they leave no draft
            var sourcesFile = ThemeDesignFiles.GetSourcesFile(design.Name);
            var drafts = new List<(string File, string Content)> { (sourcesFile, await storage.ReadAsync(sourcesFile)) };
            if (takesLiveBuild)
            {
                var buildFile = ThemeDesignFiles.GetBuildFile(design.Name);
                drafts.Add((buildFile, await storage.ReadAsync(buildFile)));
            }

            await WriteDraftsAsync(storeId, storage, drafts, lockToken, cancellationToken);

            var result = await ThemeDesigns.ReadAsync(storage, includeDrafts: true);
            return ToSources(result, result.Find(design.Name));
        });
    }

    public virtual Task<ThemeDesignBuild> SaveCssAsync(string storeId, ThemeDesignCssSaveRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        return SaveCssCoreAsync(storeId, request, cancellationToken);
    }

    private async Task<ThemeDesignBuild> SaveCssCoreAsync(string storeId, ThemeDesignCssSaveRequest request, CancellationToken cancellationToken)
    {
        var requestErrors = ValidateCssRequest(request);
        if (requestErrors.Count > 0)
        {
            throw new ThemeValidationException([.. requestErrors]);
        }

        // kept with a byte order mark, the CSS would be read back without it and never match its hash
        var css = ThemeDesignFiles.WithoutByteOrderMark(request.Css);

        return await ExecuteLockedAsync(storeId, cancellationToken, async (storage, designs, lockToken) =>
        {
            var design = request.Theme == null ? designs.Default : designs.Find(request.Theme);
            if (design is not { HasDesign: true })
            {
                throw new ThemeValidationException([request.Theme == null
                    ? "The theme has no design to build: save its sources first."
                    : $"The theme has no design \"{request.Theme}\" to build: save its sources first."]);
            }

            if (design.IsDeleted)
            {
                throw new ThemeValidationException([$"The design \"{design.Title ?? design.Name}\" is deleted: bring it back first to build it."]);
            }

            // the hash sent is not trusted: the one of the stored sources must be it
            if (!string.Equals(request.SourcesHash, design.SourcesHash, StringComparison.Ordinal))
            {
                throw new SiteBuilderContentConflictException(
                    "The CSS was built from other sources than the theme holds now: build it again from the sources as they are.");
            }

            var errors = CreateCssValidator().Validate(css, design.Name);
            if (errors.Count > 0)
            {
                throw new ThemeValidationException([.. errors]);
            }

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
        var design = theme == null ? designs.Default : designs.Find(theme);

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
        var errors = new List<string>();
        if (!ThemeDesignFiles.IsName(copyOf))
        {
            errors.Add("copyOf: the name of the own design to copy, as \"sb-acme\".");
        }

        if (title != null && ThemeDesignFiles.GetTitleError(title) is { } titleError)
        {
            errors.Add(titleError);
        }

        if (errors.Count > 0)
        {
            throw new ThemeValidationException([.. errors]);
        }

        return await ExecuteAsync(storeId, dryRun, cancellationToken, async (storage, designs, lockToken) =>
        {
            var source = designs.Find(copyOf);
            if (source is not { IsActive: true })
            {
                throw new ThemeValidationException([source is { IsDeleted: true, HasDesign: true }
                    ? $"copyOf: the design \"{source.Title ?? copyOf}\" is deleted: bring it back first to copy it."
                    : $"copyOf: {GetNoDesignError(source, copyOf)}"]);
            }

            await CheckLimitAsync(storeId, designs);

            var copyTitle = title ?? GetCopyTitle(source);
            var name = ThemeDesignFiles.GetFreeName(copyTitle, designs.Designs.Select(x => x.Name).ToHashSet(StringComparer.Ordinal));
            var files = ThemeDesignFiles.RenameDesign(source.Files, source.Name, name);
            // a longer name makes the files larger, and a copy over a limit could be neither saved nor published
            var copyErrors = ValidateSources(name, files);
            if (copyErrors.Count > 0)
            {
                throw new ThemeValidationException([.. copyErrors]);
            }

            if (dryRun)
            {
                return ToNewSources(designs, name, copyTitle, source.Base, files, null);
            }

            var drafts = new List<(string File, string Content)>
            {
                (ThemeDesignFiles.GetMetaFile(name), ThemeDesignState.SerializeMeta(copyTitle, source.Base, GetCreated())),
                (ThemeDesignFiles.GetSourcesFile(name), ThemeDesignState.SerializeSources(files)),
            };
            if (GetKeptChoice(designs) is { } kept)
            {
                drafts.Add((ThemeDesignFiles.ChoiceFile, kept));
            }

            await WriteDraftsAsync(storeId, storage, drafts, lockToken, cancellationToken);

            var result = await ThemeDesigns.ReadAsync(storage, includeDrafts: true);
            return ToSources(result, result.Find(name));
        });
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

        return designs.IsNothingChosen ? designs.Active.Count == 0 : string.Equals(designs.Choice, name, StringComparison.Ordinal);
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

        return designs.Active.Count == 0 ? ThemeDesignState.SerializeDefaultChoice() : null;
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
            return ThemeDesignFiles.GetDesigns(await GetCatalogAsync(storeId, null, cancellationToken)) ?? [];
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
