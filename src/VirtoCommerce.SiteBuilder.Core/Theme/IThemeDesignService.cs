namespace VirtoCommerce.SiteBuilder.Core.Theme;

/// <summary>
/// The designs of a store's theme: the sources of each own design, which the designer edits, the CSS the storefront's preview builds from them,
/// and the design the store shows. Every write is a draft, which a publication puts live. A call that names no
/// design is of the own design the store shows, else of the only one the theme has.
/// </summary>
public interface IThemeDesignService
{
    /// <summary>The storefront's built-in designs, the theme's own ones and the design the store shows, without the designs' files.</summary>
    Task<ThemeDesignList> ListAsync(string storeId, CancellationToken cancellationToken = default);

    /// <param name="name">The own design, as "sb-acme"; null for the one the store shows, or the only one. One the theme has not reads as none.</param>
    Task<ThemeDesignSources> GetSourcesAsync(string storeId, string name, CancellationToken cancellationToken = default);

    /// <summary>
    /// The design the store is to show, its draft over the live choice: a built-in one, as "soft", or an own one, as "sb-acme"; null for the
    /// storefront's default. The same as <see cref="ThemeDesignSources.Choice"/>, without reading the designs it does not depend on.
    /// </summary>
    Task<string> GetChoiceAsync(string storeId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Under the store's theme lock, replaces the drafts of the design's sources with the folder. An empty folder is refused:
    /// <see cref="DeleteAsync"/> deletes a design. A design the theme has not is made, within the store's limit of designs.
    /// </summary>
    /// <exception cref="ThemeValidationException">The folder fails the checks, or has no files: nothing is written.</exception>
    /// <exception cref="Models.SiteBuilderContentVersionRequiredException"><see cref="ThemeDesignSourcesSaveRequest.BaseHash"/> is null.</exception>
    /// <exception cref="Models.SiteBuilderContentConflictException">The sources changed since <see cref="ThemeDesignSourcesSaveRequest.BaseHash"/>, and are not the folder already.</exception>
    Task<ThemeDesignSources> SaveSourcesAsync(string storeId, ThemeDesignSourcesSaveRequest request, CancellationToken cancellationToken = default);

    /// <summary>Under the store's theme lock, checks the CSS and saves it as the draft built from the stored sources.</summary>
    /// <exception cref="ThemeValidationException">The CSS fails the checks, or the theme has no design.</exception>
    /// <exception cref="Models.SiteBuilderContentConflictException">The CSS was built from other sources than those stored.</exception>
    Task<ThemeDesignBuild> SaveCssAsync(string storeId, ThemeDesignCssSaveRequest request, CancellationToken cancellationToken = default);

    /// <summary>
    /// The CSS last built of an own design, its draft over the live one, for the designer to show the design in a small scene; <c>null</c> when
    /// the theme has no such design or it was never built. It may be older than the design's sources.
    /// </summary>
    /// <param name="name">The own design, as "sb-acme"; null for the one the store shows, or the only one.</param>
    Task<string> GetDesignCssAsync(string storeId, string name, CancellationToken cancellationToken = default);

    /// <summary>
    /// Under the store's theme lock, saves the design the store shows as a draft; an empty name takes the choice back to the storefront's
    /// default, whatever designs its catalog lists. It names no version: the last choice saved wins.
    /// </summary>
    /// <exception cref="ThemeValidationException">The storefront has no such built-in design, or the theme no such own design.</exception>
    Task<ThemeDesignSources> SaveChoiceAsync(string storeId, ThemeDesignChoiceSaveRequest request, CancellationToken cancellationToken = default);

    /// <summary>
    /// Under the store's theme lock, saves a new own design as a draft: the example folder of its base renamed to the design's name, which
    /// becomes the design the store shows, or a copy of another own design under its own name, which leaves the choice as it is.
    /// </summary>
    /// <exception cref="ThemeValidationException">The theme keeps as many designs as the store's limit, the catalog has no example for the base, or the theme no design to copy.</exception>
    Task<ThemeDesignSources> CreateAsync(string storeId, ThemeDesignCreateRequest request, CancellationToken cancellationToken = default);

    /// <summary>Under the store's theme lock, gives an own design another title as a draft; its technical name stays.</summary>
    /// <exception cref="ThemeValidationException">The title is not one, or the theme has no such design.</exception>
    /// <exception cref="Models.SiteBuilderContentVersionRequiredException"><see cref="ThemeDesignRenameRequest.BaseHash"/> is null.</exception>
    /// <exception cref="Models.SiteBuilderContentConflictException">The sources changed since <see cref="ThemeDesignRenameRequest.BaseHash"/>.</exception>
    Task<ThemeDesignSources> RenameAsync(string storeId, ThemeDesignRenameRequest request, CancellationToken cancellationToken = default);

    /// <summary>
    /// Under the store's theme lock, deletes the own design as a draft and keeps it until the next publication, so
    /// <see cref="RestoreAsync"/> can bring it back; when the store shows it, it shows the design's base, or the
    /// storefront's default. A broken one is deleted too, and cannot be brought back, as it has no sources that read.
    /// </summary>
    /// <param name="name">The own design, as "sb-acme"; null for the one the store shows, or the only one. A deleted one stays as it is.</param>
    /// <param name="baseHash">The design's sources hash the deletion was asked at; null or an empty text for a broken one, which has none.</param>
    /// <param name="dryRun">True checks the call and answers what the deletion would leave, without writing.</param>
    /// <exception cref="ThemeValidationException">The theme has no own design.</exception>
    /// <exception cref="Models.SiteBuilderContentVersionRequiredException"><paramref name="baseHash"/> is null for a design that has a hash.</exception>
    /// <exception cref="Models.SiteBuilderContentConflictException">The sources changed since <paramref name="baseHash"/>.</exception>
    Task<ThemeDesignSources> DeleteAsync(string storeId, string name, string baseHash, bool dryRun, CancellationToken cancellationToken = default);

    /// <summary>
    /// Under the store's theme lock, brings back the own design deleted since the last publication, as it was: the store shows it again when
    /// it is still the one chosen.
    /// </summary>
    /// <param name="name">The deleted design, as "sb-acme"; null for the one chosen, or the only one deleted. One not deleted stays as it is.</param>
    /// <param name="dryRun">True checks the call and answers the design it would bring back, as it is, without writing.</param>
    /// <exception cref="ThemeValidationException">Nothing was deleted, or several designs were, so the one to bring back is to be named.</exception>
    Task<ThemeDesignSources> RestoreAsync(string storeId, string name, bool dryRun, CancellationToken cancellationToken = default);

    /// <summary>
    /// Under the store's theme lock, discards the unpublished changes of an own design: every file of its sources goes back to the live one, and
    /// its CSS to the live one built from them. Its title stays. A design whose draft alone does not read goes back too.
    /// </summary>
    /// <param name="name">The own design, as "sb-acme"; null for the one the store shows, or the only one.</param>
    /// <param name="baseHash">The design's sources hash the reset was asked at; null or an empty text for a broken one, which has none.</param>
    /// <param name="dryRun">True checks the call and answers the sources it would leave, without writing.</param>
    /// <exception cref="ThemeValidationException">The theme has no such design, it is deleted, or it was never published.</exception>
    /// <exception cref="Models.SiteBuilderContentVersionRequiredException"><paramref name="baseHash"/> is null for a design that has a hash.</exception>
    /// <exception cref="Models.SiteBuilderContentConflictException">
    /// The sources changed since <paramref name="baseHash"/>, and are not the live ones.
    /// </exception>
    Task<ThemeDesignSources> ResetLookAsync(string storeId, string name, string baseHash, bool dryRun, CancellationToken cancellationToken = default);

    /// <summary>The checks <see cref="SaveSourcesAsync"/> runs on a folder, without saving it: the errors, empty when it passes.</summary>
    IList<string> ValidateSources(string name, IDictionary<string, string> files);

    /// <summary>
    /// The color pairs of the folder's presets below WCAG 2.2 AA, as the publication warns of them for the design the store shows; empty when
    /// they pass. They refuse neither a save nor a publication.
    /// </summary>
    Task<IList<string>> CheckColorsAsync(string storeId, string name, IDictionary<string, string> files, CancellationToken cancellationToken = default);
}
