namespace VirtoCommerce.SiteBuilder.Core.Theme;

public interface IThemeSnapshotService
{
    /// <summary>
    /// Returns null when the store does not exist. Anyone may ask for it, so it never writes: while nothing is published yet it is built from the
    /// live files, as their first publication would publish them, with publication <see cref="ThemeSnapshot.UnpublishedPublication"/>.
    /// </summary>
    /// <exception cref="ThemeValidationException">Nothing is published yet, and the live files fail the shape check.</exception>
    Task<ThemeSnapshot> GetPublishedAsync(string storeId, string cultureName, CancellationToken cancellationToken = default);
}
