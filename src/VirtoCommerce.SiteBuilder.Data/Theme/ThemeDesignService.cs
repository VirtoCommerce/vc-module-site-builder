using System.Diagnostics.CodeAnalysis;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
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
/// <see cref="ThemeDesignState"/>, the deletion of a design two.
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
    ILogger<ThemeDesignService> logger) : IThemeDesignService
{
    public virtual async Task<ThemeDesignSources> GetSourcesAsync(string storeId, CancellationToken cancellationToken = default)
    {
        var storage = await themeStorageFactory.OpenAsync(storeId, cancellationToken);

        return ToSources(await ThemeDesignState.ReadAsync(storage, includeDrafts: true));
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
                "The save names no version of the sources it replaces: read them and send their sourcesHash as baseHash, or an empty text when the theme has no design.");
        }

        // no files delete the design, so a body that leaves them out is not taken for that
        var files = request.Files ?? throw new ThemeValidationException(["files: missing; send every file of the design, or {} to delete it."]);
        var storage = await themeStorageFactory.OpenAsync(storeId, cancellationToken);

        // the publication takes the same lock: the sources it checks are those it puts live
        return await distributedLock.ExecuteAsync(
            ThemeStorage.GetLockResource(storeId),
            async lockToken =>
            {
                var state = await ThemeDesignState.ReadAsync(storage, includeDrafts: true);
                if (!ThemeDesignFiles.CanReplaceSources(request.BaseHash, state.SourcesHash, files))
                {
                    throw new SiteBuilderContentConflictException(
                        "The theme's sources were saved by someone else since they were read: read them again and apply the changes to them.");
                }

                var errors = files.Count > 0 ? ValidateSources(request.Theme, files) : [];
                if (errors.Count > 0)
                {
                    throw new ThemeValidationException([.. errors]);
                }

                // the whole folder is one file, so a save is one write; without a design its CSS is of nothing
                (string File, string Content)[] drafts = files.Count > 0
                    ? [(ThemeDesignFiles.SourcesFile, ThemeDesignState.SerializeSources(request.Theme, files))]
                    : [(ThemeDesignFiles.SourcesFile, null), (ThemeDesignFiles.BuildFile, null)];
                await WriteDraftsAsync(storeId, storage, drafts, lockToken, cancellationToken);

                return ToSources(await ThemeDesignState.ReadAsync(storage, includeDrafts: true));
            },
            cancellationToken: cancellationToken);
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
        result.Files = new Dictionary<string, string>(state.Files, StringComparer.Ordinal);
        result.SourcesHash = state.SourcesHash;
        result.Build = state.Css == null ? null : state.Build;
        result.Stale = state.HasDesign && !state.IsBuilt;

        return result;
    }
}
