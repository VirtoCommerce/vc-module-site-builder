using System.Diagnostics.CodeAnalysis;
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
using VirtoCommerce.StoreModule.Core.Services;

namespace VirtoCommerce.SiteBuilder.Data.Theme;

/// <summary>
/// The design of a store's theme (<see cref="ThemeDesignFiles"/>): its sources, which the designer and the AI tools edit, and the CSS the
/// storefront's preview builds from them. The server cannot build the CSS, so it checks what it is sent: the sources by their shape, the CSS by
/// <see cref="ThemeCssValidator"/>, and that the CSS was built from the sources it holds. A save writes one file of
/// <see cref="ThemeDesignState"/>, the deletion of a design two, and the design the store shows is a third: a built-in design of the storefront,
/// or the theme's own one.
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
    public virtual async Task<ThemeDesignSources> GetSourcesAsync(string storeId, CancellationToken cancellationToken = default)
    {
        var storage = await themeStorageFactory.OpenAsync(storeId, cancellationToken);

        return ToSources(await ThemeDesignState.ReadAsync(storage, includeDrafts: true));
    }

    public virtual async Task<ThemeDesignSources> SaveSourcesAsync(string storeId, ThemeDesignSourcesSaveRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var files = request.Files ?? new Dictionary<string, string>();
        if (files.Count > 0)
        {
            var errors = ValidateSources(request.Theme, files);
            if (errors.Count > 0)
            {
                throw new ThemeValidationException([.. errors]);
            }
        }

        var storage = await themeStorageFactory.OpenAsync(storeId, cancellationToken);

        // the publication takes the same lock: the sources it checks are those it puts live
        return await distributedLock.ExecuteAsync(
            ThemeStorage.GetLockResource(storeId),
            async lockToken =>
            {
                var state = await ThemeDesignState.ReadAsync(storage, includeDrafts: true);
                if (request.BaseHash != null && !string.Equals(request.BaseHash, state.SourcesHash ?? string.Empty, StringComparison.Ordinal))
                {
                    throw new SiteBuilderContentConflictException(
                        "The theme's sources were saved by someone else since they were read: read them again and apply the changes to them.");
                }

                if (files.Count == 0)
                {
                    await WriteDeletionAsync(storeId, storage, state, lockToken, cancellationToken);
                    return ToSources(await ThemeDesignState.ReadAsync(storage, includeDrafts: true));
                }

                // the whole folder is one file, so a save is one write; the name the owner gave the design stays
                var drafts = new List<(string File, string Content)>
                {
                    (ThemeDesignFiles.SourcesFile, ThemeDesignState.SerializeSources(request.Theme, files, state.Title, state.Base)),
                };

                // a new design is the one the store is to show, as one the designer creates is
                if (!state.HasDesign && state.BuiltInChoice != null)
                {
                    drafts.Add((ThemeDesignFiles.ChoiceFile, ThemeDesignState.SerializeChoice(request.Theme)));
                }

                await WriteDraftsAsync(storeId, storage, drafts, lockToken, cancellationToken);

                return ToSources(await ThemeDesignState.ReadAsync(storage, includeDrafts: true));
            },
            cancellationToken: cancellationToken);
    }

    public virtual async Task<ThemeDesignSources> SaveChoiceAsync(string storeId, ThemeDesignChoiceSaveRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var name = request.Name?.Trim();
        if (!ThemeDesignFiles.IsBuiltInName(name) && !ThemeDesignFiles.IsName(name))
        {
            throw new ThemeValidationException(["name: a built-in design of the storefront, as \"classic\", or the name of the theme's own design."]);
        }

        if (ThemeDesignFiles.IsBuiltInName(name))
        {
            var designs = ThemeDesignFiles.GetDesigns(await GetCatalogAsync(storeId, request.CatalogHash, cancellationToken));
            if (designs == null || !designs.Contains(name, StringComparer.Ordinal))
            {
                throw new ThemeValidationException([$"name: the storefront has no built-in design \"{name}\"."]);
            }
        }

        var storage = await themeStorageFactory.OpenAsync(storeId, cancellationToken);

        return await distributedLock.ExecuteAsync(
            ThemeStorage.GetLockResource(storeId),
            async lockToken =>
            {
                var state = await ThemeDesignState.ReadAsync(storage, includeDrafts: true);
                if (ThemeDesignFiles.IsName(name) && !string.Equals(name, state.Name, StringComparison.Ordinal))
                {
                    throw new ThemeValidationException([$"name: the theme has no design \"{name}\"."]);
                }

                await WriteDraftsAsync(storeId, storage, [(ThemeDesignFiles.ChoiceFile, ThemeDesignState.SerializeChoice(name))], lockToken,
                    cancellationToken);

                return ToSources(await ThemeDesignState.ReadAsync(storage, includeDrafts: true));
            },
            cancellationToken: cancellationToken);
    }

    public virtual async Task<ThemeDesignSources> CreateAsync(string storeId, ThemeDesignCreateRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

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
        if (ThemeDesignFiles.GetDesigns(catalog) is not { } designs || !designs.Contains(baseDesign, StringComparer.Ordinal))
        {
            throw new ThemeValidationException([$"base: the storefront has no built-in design \"{baseDesign}\"."]);
        }

        var example = ThemeDesignFiles.GetExample(catalog, baseDesign)
            ?? throw new ThemeValidationException([$"base: the storefront has no example to start a design from \"{baseDesign}\": update it."]);
        var name = ThemeDesignFiles.GetNameFromTitle(title);
        var files = ThemeDesignFiles.RenameExample(example, name);
        var sourceErrors = ValidateSources(name, files);
        if (sourceErrors.Count > 0)
        {
            throw new ThemeValidationException([.. sourceErrors.Select(x => $"the storefront's example: {x}")]);
        }

        var storage = await themeStorageFactory.OpenAsync(storeId, cancellationToken);

        return await distributedLock.ExecuteAsync(
            ThemeStorage.GetLockResource(storeId),
            async lockToken =>
            {
                var state = await ThemeDesignState.ReadAsync(storage, includeDrafts: true);
                if (state.HasDesign)
                {
                    throw new ThemeValidationException([$"The theme has its own design \"{state.Title ?? state.Name}\" already: delete it first."]);
                }

                await WriteDraftsAsync(storeId, storage,
                    [
                        (ThemeDesignFiles.SourcesFile, ThemeDesignState.SerializeSources(name, files, title, baseDesign)),
                        // a new design has no CSS until the designer's preview builds it
                        (ThemeDesignFiles.BuildFile, null),
                        (ThemeDesignFiles.ChoiceFile, ThemeDesignState.SerializeChoice(name)),
                    ],
                    lockToken, cancellationToken);

                return ToSources(await ThemeDesignState.ReadAsync(storage, includeDrafts: true));
            },
            cancellationToken: cancellationToken);
    }

    public virtual async Task<ThemeDesignSources> DeleteAsync(string storeId, string baseHash, CancellationToken cancellationToken = default)
    {
        var storage = await themeStorageFactory.OpenAsync(storeId, cancellationToken);

        return await distributedLock.ExecuteAsync(
            ThemeStorage.GetLockResource(storeId),
            async lockToken =>
            {
                var state = await ThemeDesignState.ReadAsync(storage, includeDrafts: true);
                if (!state.HasDesign)
                {
                    throw new ThemeValidationException(["The theme has no design of its own to delete."]);
                }

                if (baseHash != null && !string.Equals(baseHash, state.SourcesHash, StringComparison.Ordinal))
                {
                    throw new SiteBuilderContentConflictException(
                        "The theme's sources were saved by someone else since they were read: read them again before deleting the design.");
                }

                await WriteDeletionAsync(storeId, storage, state, lockToken, cancellationToken);

                return ToSources(await ThemeDesignState.ReadAsync(storage, includeDrafts: true));
            },
            cancellationToken: cancellationToken);
    }

    public virtual async Task<ThemeDesignSources> RestoreAsync(string storeId, CancellationToken cancellationToken = default)
    {
        var storage = await themeStorageFactory.OpenAsync(storeId, cancellationToken);

        return await distributedLock.ExecuteAsync(
            ThemeStorage.GetLockResource(storeId),
            async lockToken =>
            {
                var state = await ThemeDesignState.ReadAsync(storage, includeDrafts: true);
                if (state.Deleted == null)
                {
                    throw new ThemeValidationException(["No design was deleted since the theme was published: there is nothing to bring back."]);
                }

                if (state.HasDesign)
                {
                    throw new ThemeValidationException([$"The theme has its own design \"{state.Title ?? state.Name}\": delete it first to bring the other back."]);
                }

                var (sources, build) = ThemeDesignState.ReadDeletedFiles(state.DeletedContent);
                await WriteDraftsAsync(storeId, storage,
                    [
                        (ThemeDesignFiles.SourcesFile, sources),
                        (ThemeDesignFiles.BuildFile, build),
                        (ThemeDesignFiles.ChoiceFile, ThemeDesignState.SerializeChoice(state.Deleted.Name)),
                    ],
                    lockToken, cancellationToken);

                // brought back, it is no more to bring back; a failure here leaves a file that a design in place keeps from use
                await storage.RemoveAsync([ThemeDesignFiles.DeletedFile]);

                return ToSources(await ThemeDesignState.ReadAsync(storage, includeDrafts: true));
            },
            cancellationToken: cancellationToken);
    }

    public virtual async Task<ThemeDesignBuild> SaveCssAsync(string storeId, ThemeDesignCssSaveRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var requestErrors = ValidateCssRequest(request);
        if (requestErrors.Count > 0)
        {
            throw new ThemeValidationException([.. requestErrors]);
        }

        // kept with a byte order mark, the CSS would be read back without it and never match its hash
        var css = ThemeDesignFiles.WithoutByteOrderMark(request.Css);
        var storage = await themeStorageFactory.OpenAsync(storeId, cancellationToken);

        return await distributedLock.ExecuteAsync(
            ThemeStorage.GetLockResource(storeId),
            async lockToken =>
            {
                var state = await ThemeDesignState.ReadAsync(storage, includeDrafts: true);
                if (!state.HasDesign || state.Name == null)
                {
                    throw new ThemeValidationException(["The theme has no design to build: save its sources first."]);
                }

                // the hash sent is not trusted: the one of the stored sources must be it
                if (!string.Equals(request.SourcesHash, state.SourcesHash, StringComparison.Ordinal))
                {
                    throw new SiteBuilderContentConflictException(
                        "The CSS was built from other sources than the theme holds now: build it again from the sources as they are.");
                }

                var errors = CreateCssValidator().Validate(css, state.Name);
                if (errors.Count > 0)
                {
                    throw new ThemeValidationException([.. errors]);
                }

                var build = AbstractTypeFactory<ThemeDesignBuild>.TryCreateInstance();
                build.SourcesHash = state.SourcesHash;
                build.BuiltWith = request.BuiltWith;
                build.CssHash = ThemeDesignFiles.ComputeHash(css);

                await WriteDraftsAsync(storeId, storage, [(ThemeDesignFiles.BuildFile, ThemeDesignState.SerializeBuild(css, build))], lockToken,
                    cancellationToken);

                return build;
            },
            cancellationToken: cancellationToken);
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
    /// Deletes the own design as drafts, and keeps it in <see cref="ThemeDesignFiles.DeletedFile"/> first, which a failure puts back as it was. The
    /// store then shows the design's base, or the storefront's default, unless it shows a built-in design already.
    /// </summary>
    protected virtual async Task WriteDeletionAsync(string storeId, IThemeStorage storage, ThemeDesignState state, CancellationToken cancellationToken,
        CancellationToken requestToken)
    {
        // without a design its CSS is of nothing
        var drafts = new List<(string File, string Content)> { (ThemeDesignFiles.SourcesFile, null), (ThemeDesignFiles.BuildFile, null) };
        if (state.BuiltInChoice == null && ThemeDesignFiles.IsBuiltInName(state.Base))
        {
            drafts.Add((ThemeDesignFiles.ChoiceFile, ThemeDesignState.SerializeChoice(state.Base)));
        }
        else if (state.BuiltInChoice == null && state.Choice != null)
        {
            drafts.Add((ThemeDesignFiles.ChoiceFile, null));
        }

        if (!state.HasDesign)
        {
            await WriteDraftsAsync(storeId, storage, drafts, cancellationToken, requestToken);
            return;
        }

        await ThemeFileExtensions.CheckAsync(fileExtensionService, [ThemeDesignFiles.DeletedFile]);
        var previous = await storage.ReadAsync(ThemeDesignFiles.DeletedFile);
        await ThemeFileExtensions.WriteAsync(storage, ThemeDesignFiles.DeletedFile, ThemeDesignState.SerializeDeleted(state.SourcesContent, state.BuildContent));
        try
        {
            await WriteDraftsAsync(storeId, storage, drafts, cancellationToken, requestToken);
        }
        catch
        {
            if (!ThemeStorage.IsLockLost(cancellationToken, requestToken))
            {
                await RestoreDraftsAsync(storeId, storage, [(ThemeDesignFiles.DeletedFile, previous)]);
            }

            throw;
        }
    }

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

    /// <summary>The checks of the sources, as <see cref="ThemeDesignFiles.Validate"/>.</summary>
    public virtual IList<string> ValidateSources(string name, IDictionary<string, string> files) => ThemeDesignFiles.Validate(name, files);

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

        if (string.IsNullOrWhiteSpace(request.BuiltWith) || request.BuiltWith.Length > ThemeDesignFiles.MaxBuiltWithLength || request.BuiltWith.Any(char.IsControl))
        {
            errors.Add($"builtWith: the storefront's version, at most {ThemeDesignFiles.MaxBuiltWithLength} characters.");
        }

        return errors;
    }

    protected virtual ThemeDesignSources ToSources(ThemeDesignState state)
    {
        var result = AbstractTypeFactory<ThemeDesignSources>.TryCreateInstance();
        result.Theme = state.Name;
        result.Title = state.Title;
        result.Base = state.Base;
        result.Choice = state.Choice;
        result.Files = new Dictionary<string, string>(state.Files, StringComparer.Ordinal);
        result.SourcesHash = state.SourcesHash;
        result.Build = state.Css == null ? null : state.Build;
        result.Stale = state.HasDesign && !state.IsBuilt;
        if (state.Deleted != null)
        {
            result.Deleted = AbstractTypeFactory<ThemeDesignDeleted>.TryCreateInstance();
            result.Deleted.Theme = state.Deleted.Name;
            result.Deleted.Title = state.Deleted.Title;
        }

        return result;
    }
}
