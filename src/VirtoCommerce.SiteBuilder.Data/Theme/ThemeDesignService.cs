using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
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
/// <see cref="ThemeCssValidator"/>, and that the CSS was built from the sources it holds.
/// </summary>
public class ThemeDesignService(
    IThemeStorageFactory themeStorageFactory,
    IDistributedLock distributedLock,
    IStoreService storeService,
    CustomSectionUrlPolicy urlPolicy,
    IPlatformMemoryCache platformMemoryCache,
    IOptions<ThemeSnapshotOptions> options) : IThemeDesignService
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

                var saved = new Dictionary<string, string>(files, StringComparer.Ordinal);
                foreach (var path in state.Files.Keys.Union(saved.Keys, StringComparer.Ordinal).Order(StringComparer.Ordinal))
                {
                    lockToken.ThrowIfCancellationRequested();
                    await ThemeDesignState.WriteDraftAsync(storage, ThemeDesignFiles.GetStoragePath(path), saved.GetValueOrDefault(path));
                }

                if (saved.Count == 0)
                {
                    // without a design its CSS is of nothing
                    await ThemeDesignState.WriteDraftAsync(storage, ThemeDesignFiles.BuildCssFile, null);
                    await ThemeDesignState.WriteDraftAsync(storage, ThemeDesignFiles.BuildInfoFile, null);
                }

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

                lockToken.ThrowIfCancellationRequested();
                await ThemeDesignState.WriteDraftAsync(storage, ThemeDesignFiles.BuildCssFile, css);
                await ThemeDesignState.WriteDraftAsync(storage, ThemeDesignFiles.BuildInfoFile, ThemeDesignState.SerializeBuild(build));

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
        var css = await storage.ReadAsync(ThemeDesignFiles.GetPublishedCssFile(cssHash));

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
