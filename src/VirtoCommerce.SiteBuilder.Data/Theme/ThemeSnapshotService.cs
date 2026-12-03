using System.Globalization;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using VirtoCommerce.SiteBuilder.Core.Theme;
using VirtoCommerce.SiteBuilder.Data.Extensions;
using VirtoCommerce.Platform.Core.Caching;
using VirtoCommerce.Platform.Core.Common;
using VirtoCommerce.StoreModule.Core.Services;

namespace VirtoCommerce.SiteBuilder.Data.Theme;

public class ThemeSnapshotService(
    IStoreService storeService,
    IThemeStorageFactory themeStorageFactory,
    IThemePublisher themePublisher,
    IPlatformMemoryCache platformMemoryCache,
    IOptions<ThemeSnapshotOptions> options) : IThemeSnapshotService
{
    private const string MenusProperty = "menus";

    public virtual async Task<ThemeSnapshot> GetPublishedAsync(string storeId, string cultureName, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(storeId))
        {
            return null;
        }

        var store = await storeService.GetNoCloneAsync(storeId);
        if (store == null)
        {
            return null;
        }

        var languages = store.Languages?.ToList() ?? [];
        var themeDefaultLanguage = store.GetThemeDefaultLanguage();
        // the publisher names snapshot files as store.Languages spells them, and storage may be case-sensitive
        var defaultLanguage = languages.FirstOrDefault(x => string.Equals(x, themeDefaultLanguage, StringComparison.OrdinalIgnoreCase)) ?? themeDefaultLanguage;
        var language = ResolveLanguage(languages, defaultLanguage, cultureName);

        var cacheKey = CacheKey.With(GetType(), nameof(GetPublishedAsync), store.Id, language);
        return await platformMemoryCache.GetOrCreateExclusiveAsync(cacheKey, async cacheOptions =>
        {
            ConfigureCache(cacheOptions, store.Id);
            return await GetPublishedNoCacheAsync(store.Id, language, defaultLanguage, cancellationToken);
        });
    }

    protected virtual string ResolveLanguage(IList<string> languages, string defaultLanguage, string cultureName)
    {
        if (string.IsNullOrWhiteSpace(cultureName))
        {
            return defaultLanguage;
        }

        var exactLanguage = languages.FirstOrDefault(x => string.Equals(x, cultureName, StringComparison.OrdinalIgnoreCase));
        if (exactLanguage != null)
        {
            return exactLanguage;
        }

        static string GetLanguageCode(string name) => name.Split('-')[0];

        var languageCode = GetLanguageCode(cultureName);
        var sameLanguages = languages.Where(x => string.Equals(GetLanguageCode(x), languageCode, StringComparison.OrdinalIgnoreCase)).ToList();

        return sameLanguages.FirstOrDefault(x => string.Equals(x, defaultLanguage, StringComparison.OrdinalIgnoreCase))
            ?? sameLanguages.FirstOrDefault()
            ?? defaultLanguage;
    }

    protected virtual async Task<ThemeSnapshot> GetPublishedNoCacheAsync(string storeId, string language, string defaultLanguage, CancellationToken cancellationToken)
    {
        var storage = await themeStorageFactory.OpenAsync(storeId);
        if (await storage.GetCurrentPublicationAsync() is not { } publication)
        {
            return await GetUnpublishedAsync(storeId, language, defaultLanguage, cancellationToken);
        }

        // A language added after the publication gets the default language snapshot.
        foreach (var servedLanguage in new[] { language, defaultLanguage }.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (await storage.ReadSnapshotAsync(publication, servedLanguage) is { } content)
            {
                return CreateSnapshot(storeId, servedLanguage, publication, content);
            }
        }

        // The store default language may have changed since the publication.
        if (await storage.GetPublicationRecordAsync(publication) is { } record
            && await storage.ReadSnapshotAsync(publication, record.DefaultLanguage) is { } defaultContent)
        {
            return CreateSnapshot(storeId, record.DefaultLanguage, publication, defaultContent);
        }

        throw new InvalidOperationException(
            $"The theme publication {publication.ToString(CultureInfo.InvariantCulture)} of store '{storeId}' has no snapshot in {language}.");
    }

    /// <summary>
    /// A store whose theme no one has published is answered from its live files, written nowhere: anyone may ask for the snapshot, and a read
    /// must not write. The first publication is an editor's.
    /// </summary>
    protected virtual async Task<ThemeSnapshot> GetUnpublishedAsync(string storeId, string language, string defaultLanguage, CancellationToken cancellationToken)
    {
        var snapshots = await GetUnpublishedSnapshotsAsync(storeId, cancellationToken);
        foreach (var servedLanguage in new[] { language, defaultLanguage }.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            // the builder names the files as store.Languages spells them, the theme default language perhaps otherwise
            if (snapshots.Files.FirstOrDefault(x => string.Equals(x.Key, servedLanguage, StringComparison.OrdinalIgnoreCase)).Value is { } content)
            {
                return CreateSnapshot(storeId, servedLanguage, ThemeSnapshot.UnpublishedPublication, content);
            }
        }

        throw new InvalidOperationException($"The live theme of store '{storeId}' gave no snapshot in {language}.");
    }

    /// <summary>
    /// One build of the live files answers every language until it expires as a snapshot does. A failure is kept as long, so reads do not
    /// check the live files again on every request.
    /// </summary>
    private async Task<ThemeSnapshotSet> GetUnpublishedSnapshotsAsync(string storeId, CancellationToken cancellationToken)
    {
        var cacheKey = CacheKey.With(GetType(), nameof(GetUnpublishedSnapshotsAsync), storeId);
        var (snapshots, errors) = await platformMemoryCache.GetOrCreateExclusiveAsync(cacheKey, async cacheOptions =>
        {
            ConfigureCache(cacheOptions, storeId);
            try
            {
                return (await themePublisher.BuildUnpublishedAsync(storeId, cancellationToken), (IReadOnlyList<string>)null);
            }
            catch (ThemeValidationException exception)
            {
                return (null, exception.Errors);
            }
        });

        return errors == null ? snapshots : throw new ThemeValidationException(errors);
    }

    protected virtual void ConfigureCache(MemoryCacheEntryOptions cacheOptions, string storeId)
    {
        // Absolute expiration: without Redis, other nodes do not receive the publication's cache reset.
        // the cache takes only a positive lifetime: zero turns it off in effect
        var lifetime = options.Value.CacheAbsoluteExpiration > TimeSpan.Zero ? options.Value.CacheAbsoluteExpiration : TimeSpan.FromTicks(1);
        cacheOptions.SlidingExpiration = null;
        if (cacheOptions.AbsoluteExpirationRelativeToNow is not { } configured || configured > lifetime)
        {
            cacheOptions.AbsoluteExpirationRelativeToNow = lifetime;
        }

        cacheOptions.AddExpirationToken(ThemeSnapshotCacheRegion.CreateChangeTokenForKey(storeId));
    }

    protected virtual ThemeSnapshot CreateSnapshot(string storeId, string cultureName, int publication, string content)
    {
        return new ThemeSnapshot(storeId, cultureName, publication, content, GetMenus(content));
    }

    protected virtual IReadOnlyList<string> GetMenus(string content)
    {
        try
        {
            return (JObject.Parse(content)[MenusProperty] as JArray)?.Values<string>().Where(x => !string.IsNullOrEmpty(x)).ToList() ?? [];
        }
        catch (JsonReaderException)
        {
            return [];
        }
    }
}
