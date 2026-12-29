using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using Newtonsoft.Json.Linq;
using VirtoCommerce.Platform.Core.Caching;
using VirtoCommerce.Platform.Core.Common;
using VirtoCommerce.SiteBuilder.Core.Theme;
using VirtoCommerce.StoreModule.Core.Services;

namespace VirtoCommerce.SiteBuilder.Data.Theme;

/// <summary>
/// Reads the designs of a store's theme for the storefront: the CSS a publication put live and the preview of the drafts. Its reads are
/// anonymous, so none starts the theme's migration.
/// </summary>
public class ThemeDesignQueryService(
    IThemeStorageFactory themeStorageFactory,
    IStoreService storeService,
    IPlatformMemoryCache platformMemoryCache,
    IOptions<ThemeSnapshotOptions> options,
    CustomSectionUrlPolicy urlPolicy) : IThemeDesignQueryService
{
    public virtual async Task<string> GetPublishedCssAsync(string storeId, string cssHash, CancellationToken cancellationToken = default)
    {
        if (!ThemeDesignFiles.IsCssStoreId(storeId) || !ThemeDesignFiles.IsHash(cssHash) || await storeService.GetNoCloneAsync(storeId) is not { } store)
        {
            return null;
        }

        // the store is found whatever the case of its id, while a cache key and a path are not
        storeId = store.Id;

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

    public virtual async Task<ThemePreview> GetPreviewAsync(string storeId, string theme, CancellationToken cancellationToken = default)
    {
        if (await storeService.GetNoCloneAsync(storeId) is not { } store)
        {
            return null;
        }

        // an anonymous read: it never starts the theme's migration
        var storage = await themeStorageFactory.OpenForReadingAsync(store.Id, cancellationToken);
        var (name, state) = await ReadShownAsync(storage, theme);
        var design = name == null ? null : GetPreviewDesign(name, state);
        if (name != null && design == null)
        {
            return null;
        }

        var result = AbstractTypeFactory<ThemePreview>.TryCreateInstance();
        result.Design = design;
        result.Styles = ThemeStyles.Read(await ReadDraftOrLiveJsonAsync(storage, ThemeStorage.StylesFile));
        result.AssetsBaseUrl = urlPolicy.GetAssetsBaseUrl();

        if (ThemePaletteValues.ReadColors(await ReadDraftOrLiveJsonAsync(storage, ThemeStorage.PaletteFile)) is { } light)
        {
            result.Palette = AbstractTypeFactory<ThemePalette>.TryCreateInstance();
            result.Palette.Light = light;
            result.Palette.Dark = ThemePaletteValues.ReadColors(await ReadDraftOrLiveJsonAsync(storage, ThemeStorage.DarkPaletteFile));
        }

        return result;
    }

    // a design named is read alone; the one the store shows may depend on which others there are
    private static async Task<(string Name, ThemeDesignState Design)> ReadShownAsync(IThemeStorage storage, string theme)
    {
        if (theme != null)
        {
            return (theme, await ThemeDesigns.ReadOneAsync(storage, theme, includeDrafts: true));
        }

        var designs = await ThemeDesigns.ReadForAsync(storage, null);

        return (designs.ShownBuiltIn ?? designs.Shown?.Name, designs.Shown);
    }

    /// <param name="design">The own design of the name; null for a built-in one, or none.</param>
    /// <returns>Null for an own design that is not there, is deleted, or whose CSS was not built from its sources.</returns>
    protected virtual ThemePreviewDesign GetPreviewDesign(string name, ThemeDesignState design)
    {
        var result = AbstractTypeFactory<ThemePreviewDesign>.TryCreateInstance();
        result.Name = name;
        if (ThemeDesignFiles.IsBuiltInName(name))
        {
            return result;
        }

        if (design is not { IsActive: true, IsBuilt: true })
        {
            return null;
        }

        ThemeDesignFiles.Describe(result, name, design.Files, design.SourcesHash, design.Build);
        result.Css = design.Css;

        return result;
    }

    private static async Task<JToken> ReadDraftOrLiveJsonAsync(IThemeStorage storage, string file) =>
        ThemeJson.TryParse(await ThemeStorage.ReadDraftOrLiveAsync(storage, file));
}
