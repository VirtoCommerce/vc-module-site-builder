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
    /// <exception cref="Models.SiteBuilderContentVersionRequiredException"><see cref="ThemeDesignSourcesSaveRequest.BaseHash"/> is null.</exception>
    /// <exception cref="Models.SiteBuilderContentConflictException">The sources changed since <see cref="ThemeDesignSourcesSaveRequest.BaseHash"/>, and are not the folder already.</exception>
    Task<ThemeDesignSources> SaveSourcesAsync(string storeId, ThemeDesignSourcesSaveRequest request, CancellationToken cancellationToken = default);

    /// <summary>Under the store's theme lock, checks the CSS and saves it as the draft built from the stored sources.</summary>
    /// <exception cref="ThemeValidationException">The CSS fails the checks, or the theme has no design.</exception>
    /// <exception cref="Models.SiteBuilderContentConflictException">The CSS was built from other sources than those stored.</exception>
    Task<ThemeDesignBuild> SaveCssAsync(string storeId, ThemeDesignCssSaveRequest request, CancellationToken cancellationToken = default);

    /// <summary>A CSS file a publication of the store put live, by the hash of its content; null when there is none.</summary>
    Task<string> GetPublishedCssAsync(string storeId, string cssHash, CancellationToken cancellationToken = default);

    /// <summary>The checks <see cref="SaveSourcesAsync"/> runs on a folder, without saving it: the errors, empty when it passes.</summary>
    IList<string> ValidateSources(string name, IDictionary<string, string> files);
}
