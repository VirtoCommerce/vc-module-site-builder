using System.Security.Claims;
using Newtonsoft.Json.Linq;

namespace VirtoCommerce.SiteBuilder.Core.Theme;

public interface IThemePublisher
{
    Task<int> PublishAsync(string storeId, string catalogHash, ClaimsPrincipal user, CancellationToken cancellationToken = default);

    /// <param name="expectedVersions">The version of every draft, by its path with the theme folder; <c>null</c> publishes the drafts whatever they hold.</param>
    /// <exception cref="ThemeValidationException">The theme is not valid, or a palette draft it publishes leaves the palette short of the contrast the storefront needs.</exception>
    /// <exception cref="Models.SiteBuilderContentConflictException">The drafts are not those of <paramref name="expectedVersions"/>: nothing is published.</exception>
    Task<int> PublishAsync(string storeId, string catalogHash, IDictionary<string, string> expectedVersions, ClaimsPrincipal user,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Checks the theme as <see cref="PublishAsync(string, string, IDictionary{string, string}, ClaimsPrincipal, CancellationToken)"/> does and
    /// answers the drafts it would publish, writing nothing; a live palette that fails the contrast and that the publication leaves as it is
    /// is told as a warning.
    /// </summary>
    /// <exception cref="ThemeValidationException">The theme is not valid, or a palette draft it publishes leaves the palette short of the contrast the storefront needs.</exception>
    Task<ThemePublicationPreview> PreviewPublishAsync(string storeId, string catalogHash, CancellationToken cancellationToken = default);

    /// <summary>
    /// The snapshots of the live theme files, writing nothing: the storefront's snapshot of a store whose theme no one has published yet.
    /// Their publication is <see cref="ThemeSnapshot.UnpublishedPublication"/>.
    /// </summary>
    /// <exception cref="ThemeValidationException">The live files fail the shape check.</exception>
    Task<ThemeSnapshotSet> BuildUnpublishedAsync(string storeId, CancellationToken cancellationToken = default);

    Task<ThemeStatus> GetStatusAsync(string storeId, CancellationToken cancellationToken = default);

    /// <summary>
    /// The status with or without the drafts' versions. A class derived from the module's publisher overrides this one, which the other calls.
    /// </summary>
    /// <param name="includeDraftVersions">False leaves <see cref="ThemeStatus.DraftVersions"/> empty, which saves a read of the whole theme.</param>
    Task<ThemeStatus> GetStatusAsync(string storeId, bool includeDraftVersions, CancellationToken cancellationToken = default) =>
        GetStatusAsync(storeId, cancellationToken);

    /// <summary>
    /// The files are keyed by their path in the theme, as the content guard leaves them. A custom section type a file places, and the files
    /// do not hold, is the store's theme's, as its draft holds it, else as it is live.
    /// </summary>
    /// <exception cref="ThemeValidationException">There is no such catalog, or a file does not match it.</exception>
    Task ValidateFilesAsync(string storeId, string catalogHash, IDictionary<string, JToken> files, CancellationToken cancellationToken = default);
}
