namespace VirtoCommerce.SiteBuilder.Core.Theme;

/// <summary>
/// The design of a store's theme: the sources the designer edits, the CSS the storefront's preview builds from them, and the CSS a publication
/// put live. Every write is a draft, which a publication puts live.
/// </summary>
public interface IThemeDesignService
{
    Task<ThemeDesignSources> GetSourcesAsync(string storeId, CancellationToken cancellationToken = default);

    /// <summary>Under the store's theme lock, replaces the drafts of the sources with the folder; no files delete the design.</summary>
    /// <exception cref="ThemeValidationException">The folder fails the checks: nothing is written.</exception>
    /// <exception cref="Models.SiteBuilderContentConflictException">The sources changed since <see cref="ThemeDesignSourcesSaveRequest.BaseHash"/>.</exception>
    Task<ThemeDesignSources> SaveSourcesAsync(string storeId, ThemeDesignSourcesSaveRequest request, CancellationToken cancellationToken = default);

    /// <summary>Under the store's theme lock, checks the CSS and saves it as the draft built from the stored sources.</summary>
    /// <exception cref="ThemeValidationException">The CSS fails the checks, or the theme has no design.</exception>
    /// <exception cref="Models.SiteBuilderContentConflictException">The CSS was built from other sources than those stored.</exception>
    Task<ThemeDesignBuild> SaveCssAsync(string storeId, ThemeDesignCssSaveRequest request, CancellationToken cancellationToken = default);

    /// <summary>A CSS file a publication of the store put live, by the hash of its content; null when there is none.</summary>
    Task<string> GetPublishedCssAsync(string storeId, string cssHash, CancellationToken cancellationToken = default);

    /// <summary>Under the store's theme lock, saves the design the store shows as a draft.</summary>
    /// <exception cref="ThemeValidationException">The storefront has no such built-in design, or the theme no such own design.</exception>
    Task<ThemeDesignSources> SaveChoiceAsync(string storeId, ThemeDesignChoiceSaveRequest request, CancellationToken cancellationToken = default);

    /// <summary>
    /// Under the store's theme lock, saves a new own design as a draft, from the example folder of its base renamed to the design's name, and
    /// makes it the design the store shows.
    /// </summary>
    /// <exception cref="ThemeValidationException">The theme has its own design already, or the catalog no example for the base.</exception>
    Task<ThemeDesignSources> CreateAsync(string storeId, ThemeDesignCreateRequest request, CancellationToken cancellationToken = default);

    /// <summary>
    /// Under the store's theme lock, deletes the own design as a draft and keeps it until the next publication, so
    /// <see cref="RestoreAsync"/> can bring it back; the store shows the design's base, or the storefront's default.
    /// </summary>
    /// <exception cref="ThemeValidationException">The theme has no own design.</exception>
    /// <exception cref="Models.SiteBuilderContentConflictException">The sources changed since <paramref name="baseHash"/>.</exception>
    Task<ThemeDesignSources> DeleteAsync(string storeId, string baseHash, CancellationToken cancellationToken = default);

    /// <summary>Under the store's theme lock, brings back the own design deleted since the last publication, and makes it the design shown.</summary>
    /// <exception cref="ThemeValidationException">Nothing was deleted, or the theme has its own design again.</exception>
    Task<ThemeDesignSources> RestoreAsync(string storeId, CancellationToken cancellationToken = default);

    /// <summary>The checks <see cref="SaveSourcesAsync"/> runs on a folder, without saving it: the errors, empty when it passes.</summary>
    IList<string> ValidateSources(string name, IDictionary<string, string> files);
}
