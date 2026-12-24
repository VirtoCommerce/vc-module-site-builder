using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.IO.Compression;
using System.Security.Claims;
using System.Text;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using VirtoCommerce.AssetsModule.Core.Services;
using VirtoCommerce.ContentModule.Core;
using VirtoCommerce.SiteBuilder.Core;
using VirtoCommerce.SiteBuilder.Core.Events;
using VirtoCommerce.SiteBuilder.Core.History;
using VirtoCommerce.SiteBuilder.Core.Models;
using VirtoCommerce.SiteBuilder.Core.Services;
using VirtoCommerce.SiteBuilder.Core.Theme;
using VirtoCommerce.SiteBuilder.Data.Extensions;
using VirtoCommerce.SiteBuilder.Data.Validation;
using VirtoCommerce.Platform.Core.Common;
using VirtoCommerce.Platform.Core.DistributedLock;
using VirtoCommerce.Platform.Core.Events;
using VirtoCommerce.StoreModule.Core.Services;

namespace VirtoCommerce.SiteBuilder.Data.Theme;

[SuppressMessage("Major Code Smell", "S107:Methods should not have too many parameters",
    Justification = "The services come from dependency injection; a parameter object would only hide them and change the constructor that subclasses call.")]
public class ThemePublisher(
    IThemeStorageFactory themeStorageFactory,
    IThemeSnapshotBuilder themeSnapshotBuilder,
    IThemeValidator themeValidator,
    IStoreService storeService,
    ISchemaCatalogService schemaCatalogService,
    IDistributedLock distributedLock,
    IEventPublisher eventPublisher,
    IContentHistory contentHistory,
    IOptions<ThemeSnapshotOptions> options,
    ILogger<ThemePublisher> logger,
    ISiteBuilderContentGuard contentGuard,
    IThemePaletteService themePaletteService,
    ICustomSectionValidator customSectionValidator,
    IThemeTemplatePageReferenceService templatePageReferenceService,
    Func<CustomSectionUrlPolicy> urlPolicyFactory = null,
    IFileExtensionService fileExtensionService = null) : IThemePublisher
{
    private const string PaletteTokensKey = "paletteTokens";

    // a section colors itself with two color tokens, its text 'color' on its 'background', as the storefront's announcement bar does
    private const string SectionTextColor = "color";
    private const string SectionBackground = "background";
    private const double TextContrastRatio = 4.5;
    private const int RatioDecimals = 2;

    private static readonly Dictionary<string, Action<ThemeSource, JToken>> ThemeParts =
        ThemeStorage.PartFiles.ToDictionary(x => x, GetPartSetter, StringComparer.OrdinalIgnoreCase);

    public virtual Task<int> PublishAsync(string storeId, string catalogHash, ClaimsPrincipal user, CancellationToken cancellationToken = default)
    {
        return PublishAsync(storeId, catalogHash, expectedVersions: null, user, cancellationToken);
    }

    public virtual async Task<int> PublishAsync(string storeId, string catalogHash, IDictionary<string, string> expectedVersions, ClaimsPrincipal user,
        CancellationToken cancellationToken = default)
    {
        var catalog = await GetCatalogAsync(storeId, catalogHash, cancellationToken);
        await themeStorageFactory.OpenAsync(storeId, cancellationToken);
        var result = await distributedLock.ExecuteAsync(
            ThemeStorage.GetLockResource(storeId),
            lockToken => PublishUnderLockAsync(storeId, catalog, catalogHash, includeDrafts: true, expectedVersions, lockToken, cancellationToken),
            cancellationToken: cancellationToken);

        await AfterPublishAsync(storeId, result.PublishedFiles, user, cancellationToken);

        return result.Publication;
    }

    public virtual async Task<ThemePublicationPreview> PreviewPublishAsync(string storeId, string catalogHash, CancellationToken cancellationToken = default)
    {
        var catalog = await GetCatalogAsync(storeId, catalogHash, cancellationToken);
        _ = await storeService.GetNoCloneAsync(storeId) ?? throw new KeyNotFoundException($"Store '{storeId}' not found.");
        var storage = await themeStorageFactory.OpenAsync(storeId, cancellationToken);

        // read without the theme lock: nothing is written, and the publication checks the versions again under it
        var source = await GetThemeSourceAsync(storage, includeDrafts: true);
        var result = AbstractTypeFactory<ThemePublicationPreview>.TryCreateInstance();
        result.Drafts = GetDraftVersions(storeId, storage, source);
        var errors = ValidateThemeSource(source, catalog, includeDrafts: true)
            .Concat(ValidateCustomSections(source, catalog))
            .Concat(await ValidateDeletedTemplatesAsync(storeId, source, cancellationToken))
            .Concat(ValidateDesign(storeId, source, catalog))
            .ToList();
        if (errors.Count > 0)
        {
            throw new ThemeValidationException([.. errors]);
        }

        await CheckFileExtensionsAsync(source);

        if (!HasPaletteDraft(source))
        {
            foreach (var error in ValidatePalette(source, catalog))
            {
                result.Warnings.Add($"The live palette fails WCAG 2.2 AA and stays as it is: {error}");
            }
        }

        if (!source.Drafts.ContainsKey(ThemeStorage.StylesFile))
        {
            foreach (var error in ValidateStyles(source, catalog))
            {
                result.Warnings.Add($"The live styles fail their checks and stay as they are: {error}");
            }
        }

        return result;
    }

    public virtual async Task<ThemeSnapshotSet> BuildUnpublishedAsync(string storeId, CancellationToken cancellationToken = default)
    {
        var store = await storeService.GetNoCloneAsync(storeId) ?? throw new KeyNotFoundException($"Store '{storeId}' not found.");
        var storage = await themeStorageFactory.OpenForReadingAsync(storeId, cancellationToken);

        // read without the theme lock: nothing is written, and a publication meanwhile resets the cache the snapshot is kept in
        var catalog = await GetCurrentCatalogAsync(storeId, cancellationToken);
        var source = await GetThemeSourceAsync(storage, includeDrafts: false);
        // Live files may predate the storefront schemas, so only their shape is validated.
        CheckThemeSource(storeId, source, catalog, catalogHash: null, includeDrafts: false);

        var languages = store.Languages?.ToList() ?? [];
        return themeSnapshotBuilder.Build(source, catalog, catalogHash: null, languages, store.GetThemeDefaultLanguage(), ThemeSnapshot.UnpublishedPublication,
            DateTime.UtcNow);
    }

    public virtual async Task<ThemeStatus> GetStatusAsync(string storeId, CancellationToken cancellationToken = default)
    {
        var storage = await themeStorageFactory.OpenAsync(storeId, cancellationToken);

        var result = AbstractTypeFactory<ThemeStatus>.TryCreateInstance();
        result.Publication = await storage.GetCurrentPublicationAsync();
        result.Drafts = await GetDraftsAsync(storage);
        if (result.Drafts.Count > 0)
        {
            var source = await GetThemeSourceAsync(storage, includeDrafts: true);
            result.DraftVersions = GetDraftVersions(storeId, storage, source).ToDictionary(x => x.Path, x => x.ETag, StringComparer.Ordinal);
            // listed after the versions: a draft saved between the two makes the versions old, never the list
            result.Drafts = await GetDraftsAsync(storage);
        }

        result.NewDrafts = await GetNewDraftsAsync(storage, result.Drafts);
        result.DeletedDrafts = await GetDeletedDraftsAsync(storage, result.Drafts);

        return result;
    }

    public virtual async Task ValidateFilesAsync(string storeId, string catalogHash, IDictionary<string, JToken> files, CancellationToken cancellationToken = default)
    {
        var catalog = await GetCatalogAsync(storeId, catalogHash, cancellationToken);

        var storage = await themeStorageFactory.OpenAsync(storeId, cancellationToken);
        var source = AbstractTypeFactory<ThemeSource>.TryCreateInstance();
        source.Live = AbstractTypeFactory<ThemeSource>.TryCreateInstance();
        foreach (var (file, content) in files)
        {
            AddThemeFile(source, file, content);
            if (PlacesSections(file))
            {
                AddThemeFile(source.Live, file, await ReadThemeFileAsync(storage, source.Live, file, includeDrafts: false));
            }
        }

        // the validator counts the source's custom types in place of the catalog's, so a type a file places is read as the theme holds it
        var placed = files.Values.SelectMany(ThemeCustomSections.GetPlacedTypes).Where(x => !source.CustomSections.ContainsKey(x)).ToHashSet(StringComparer.Ordinal);
        if (placed.Count > 0)
        {
            // only the folder's own types are read, so what the files name costs no read of a type the theme does not hold
            foreach (var file in (await GetCustomSectionTypesAsync(storage)).Where(placed.Contains).Select(ThemeStorage.GetCustomSectionFile))
            {
                cancellationToken.ThrowIfCancellationRequested();
                AddThemeFile(source, file, await ReadThemeFileAsync(storage, source, file, includeDrafts: true));
            }
        }

        GuardLiveFiles(source, ThemeCustomSections.AddToCatalog(catalog, source.CustomSections));
        var errors = themeValidator.Validate(source, catalog);
        if (errors.Count > 0)
        {
            throw new ThemeValidationException([.. errors]);
        }
    }

    /// <param name="cancellationToken">Cancelled when the theme lock is lost: another server may hold it, so nothing more is written.</param>
    /// <param name="requestToken">The request's own token: cancelled with it the lock is still held, so the live files go back.</param>
    /// <param name="expectedVersions">The version of every draft; <c>null</c> publishes the drafts whatever they hold.</param>
    protected virtual async Task<ThemePublishResult> PublishUnderLockAsync(string storeId, JObject catalog, string catalogHash, bool includeDrafts,
        IDictionary<string, string> expectedVersions, CancellationToken cancellationToken, CancellationToken requestToken)
    {
        var store = await storeService.GetNoCloneAsync(storeId) ?? throw new KeyNotFoundException($"Store '{storeId}' not found.");
        var storage = await themeStorageFactory.OpenAsync(storeId, cancellationToken);

        if (includeDrafts)
        {
            await MoveLegacyDesignAsync(storage, cancellationToken, requestToken);
        }

        var source = await GetThemeSourceAsync(storage, includeDrafts);
        // before the drafts are sanitized: a version is of the draft as it is stored
        CheckDraftVersions(expectedVersions, GetDraftVersions(storeId, storage, source));
        CheckThemeSource(storeId, source, catalog, catalogHash, includeDrafts, await ValidateDeletedTemplatesAsync(storeId, source, cancellationToken));

        var languages = store.Languages?.ToList() ?? [];
        var defaultLanguage = store.GetThemeDefaultLanguage();
        var publication = await storage.GetNextPublicationAsync();
        var snapshots = themeSnapshotBuilder.Build(source, catalog, catalogHash, languages, defaultLanguage, publication, DateTime.UtcNow);

        // a file the platform refuses would fail the publication halfway
        await CheckFileExtensionsAsync(source);

        // named by its content, an intact file of a CSS published before is this CSS: no publication ever changes it
        await WritePublishedCssAsync(storage, source.Design, cancellationToken);

        var record = AbstractTypeFactory<ThemePublicationRecord>.TryCreateInstance();
        record.DefaultLanguage = defaultLanguage;

        // the pointer moves last: a failure before it leaves the previous publication current and every draft unpublished
        var replaced = new List<LiveFile>();
        try
        {
            foreach (var (language, content) in snapshots.Files)
            {
                await storage.WriteSnapshotAsync(publication, language, content);
                LogSnapshotSize(storeId, publication, language, content);
            }

            cancellationToken.ThrowIfCancellationRequested();
            await WriteLiveFilesAsync(storage, source.Drafts, replaced, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            await storage.WritePublicationRecordAsync(publication, record);
            cancellationToken.ThrowIfCancellationRequested();
            await storage.SetCurrentPublicationAsync(publication);
        }
        catch
        {
            // with the lock lost the live files may be another server's by now; the drafts are intact, and the next publication puts them live
            if (!ThemeStorage.IsLockLost(cancellationToken, requestToken))
            {
                await RestoreLiveFilesAsync(storeId, storage, replaced);
                await RemovePublicationAsync(storeId, storage, publication);
            }

            // a store with no publication yet is answered from its live files, which a read may have caught half written
            ThemeSnapshotCacheRegion.ExpireTokenForKey(storeId, propagate: true);
            throw;
        }

        ThemeSnapshotCacheRegion.ExpireTokenForKey(storeId, propagate: true);
        await RemoveDraftsAsync(storeId, storage, source.Drafts.Keys);

        var result = AbstractTypeFactory<ThemePublishResult>.TryCreateInstance();
        result.Publication = publication;
        result.PublishedFiles = GetPublishedFiles(storage, source.Drafts);

        return result;
    }

    /// <summary>Without a catalog hash, as for the live files, the custom sections that fail are left out of <paramref name="source"/>.</summary>
    /// <exception cref="ThemeValidationException">The source fails the checks.</exception>
    private void CheckThemeSource(string storeId, ThemeSource source, JObject catalog, string catalogHash, bool includeDrafts,
        IList<string> deletedTemplateErrors = null)
    {
        var validationCatalog = catalogHash == null ? null : catalog;
        if (catalogHash == null)
        {
            LeaveOutInvalidStyles(storeId, source);
            LeaveOutFailingCustomSections(storeId, source, catalog);
        }

        // the live files have left out what fails, so a second pass, whose verdict could differ, would only fail it
        IList<string> customSectionErrors = catalogHash == null ? [] : ValidateCustomSections(source, catalog);

        // without a catalog nothing tells the storefront's version, so the design is published only by a publication
        if (catalogHash == null)
        {
            source.Design = null;
            source.BuiltInDesign = null;
        }

        var errors = ValidateThemeSource(source, validationCatalog, includeDrafts)
            .Concat(customSectionErrors)
            .Concat(deletedTemplateErrors ?? [])
            .Concat(ValidateDesign(storeId, source, catalog))
            .ToList();
        if (errors.Count > 0)
        {
            throw new ThemeValidationException([.. errors]);
        }
    }

    /// <summary>Also sanitizes the HTML of the files, see <see cref="GuardThemeSource"/>.</summary>
    protected virtual IList<string> ValidateThemeSource(ThemeSource source, JObject catalog, bool includeDrafts)
    {
        var themeCatalog = catalog == null ? null : ThemeCustomSections.AddToCatalog(catalog, source.CustomSections);
        GuardLiveFiles(source, themeCatalog);
        var errors = GuardThemeSource(source, themeCatalog)
            .Concat(themeValidator.Validate(source, catalog));

        // A palette and styles are refused when they are published: live ones that fail stay live whatever else is published, as they are
        // in the snapshot of the live files.
        return (includeDrafts && HasPaletteDraft(source) ? errors.Concat(ValidatePalette(source, catalog)) : errors)
            .Concat(includeDrafts && source.Drafts.ContainsKey(ThemeStorage.StylesFile) ? ValidateStyles(source, catalog) : [])
            .Concat(includeDrafts ? ValidateSectionColors(source) : [])
            .ToList();
    }

    /// <summary>
    /// A template the publication deletes must be named by no rule it puts live and by no page of the store, as a page or a rule naming it would
    /// get the default template without a word; one the storefront has built in may stay named.
    /// </summary>
    protected virtual async Task<IList<string>> ValidateDeletedTemplatesAsync(string storeId, ThemeSource source, CancellationToken cancellationToken)
    {
        var errors = new List<string>();
        foreach (var key in source.DeletedTemplates.Where(x => !ThemeStorage.IsBuiltInTemplate(x)).Order(StringComparer.Ordinal))
        {
            var references = ThemeTemplateDeletion.FindRules(source.Rules, key)
                .Concat(await templatePageReferenceService.FindAsync(storeId, key, cancellationToken))
                .ToList();

            if (references.Count > 0)
            {
                errors.Add($"{ThemeStorage.GetTemplateFile(key)}: the draft deletes the template, but these still name it: " +
                           string.Join("; ", ThemeTemplateDeletion.DescribeListed(references)));
            }
        }

        return errors;
    }

    /// <summary>Each type's own rules, and their size together.</summary>
    protected virtual IList<string> ValidateCustomSections(ThemeSource source, JObject catalog) =>
        ThemeCustomSections.GetErrors(customSectionValidator.ValidateTypes(source.CustomSections, source.CustomSections.Keys, catalog)).ToList();

    /// <summary>
    /// The snapshot of the live files answers the storefront before a first publication, and a failure keeps the storefront from any theme:
    /// styles that are not JSON are left out, and the storefront keeps its own.
    /// </summary>
    protected virtual void LeaveOutInvalidStyles(string storeId, ThemeSource source)
    {
        if (source.InvalidFiles.Remove(ThemeStorage.StylesFile))
        {
            logger.LogWarning("The first theme publication of store {StoreId} leaves out {File}: not valid JSON", storeId, ThemeStorage.StylesFile);
        }
    }

    /// <summary>
    /// The snapshot of the live files answers the storefront before a first publication, and a failure keeps the storefront from any theme:
    /// a custom section type that is not JSON, fails against the current catalog or the content guard, or uses the kit when there is none, is
    /// left out, as a shared component is, and so are the largest types until the rest fit the size and the count the snapshot carries.
    /// </summary>
    protected virtual void LeaveOutFailingCustomSections(string storeId, ThemeSource source, JObject catalog)
    {
        foreach (var file in source.InvalidFiles.Where(x => ThemeCustomSections.GetCustomSectionType(x) != null).ToList())
        {
            source.InvalidFiles.Remove(file);
            logger.LogWarning("The first theme publication of store {StoreId} leaves out the custom section type of {File}: not valid JSON", storeId, file);
        }

        var types = source.CustomSections.Keys.ToList();
        var results = customSectionValidator.ValidateTypes(source.CustomSections, types, catalog).ToLookup(x => x.File, StringComparer.Ordinal);
        foreach (var type in types)
        {
            var file = ThemeStorage.GetCustomSectionFile(type);
            var errors = results[file].SelectMany(x => x.Errors)
                .Concat(contentGuard.GuardThemeFile(file, source.CustomSections[type], catalog).Errors)
                .ToList();
            if (errors.Count > 0)
            {
                LeaveOut(type, string.Join("; ", errors));
            }
        }

        // the types together are as large as the sum of each, so each is measured once
        var sizes = source.CustomSections
            .Select(x => (Type: x.Key, Size: customSectionValidator.GetSize(new Dictionary<string, JToken> { [x.Key] = x.Value })))
            .OrderByDescending(x => x.Size)
            .ThenBy(x => x.Type, StringComparer.Ordinal)
            .ToList();
        var size = sizes.Sum(x => x.Size);
        var rules = customSectionValidator.GetRules();
        for (var i = 0; i < sizes.Count && (size > rules.MaxTotalSize || sizes.Count - i > rules.MaxTypes); i++)
        {
            LeaveOut(sizes[i].Type, size > rules.MaxTotalSize ? "the types together are too large" : "the theme holds too many types");
            size -= sizes[i].Size;
        }

        void LeaveOut(string type, string reason)
        {
            source.CustomSections.Remove(type);
            logger.LogWarning("The first theme publication of store {StoreId} leaves out the custom section type {Type}: {Reason}", storeId, type, reason);
        }
    }

    /// <summary>
    /// Checked again on publication: the designer edits only part of the styles, and the asset library may have moved since the draft
    /// was saved.
    /// </summary>
    protected virtual IList<string> ValidateStyles(ThemeSource source, JObject catalog) =>
        contentGuard.GuardThemeFile(ThemeStorage.StylesFile, source.Styles, catalog).Errors;

    /// <summary>
    /// The colors a section sets for itself must meet WCAG 2.2 AA in both palettes, as a token may be light in one and dark in the other.
    /// A file is checked when it is published, and every file when a palette is: colors that fail and stay live are not refused.
    /// </summary>
    protected virtual IList<string> ValidateSectionColors(ThemeSource source)
    {
        // without light colors the storefront keeps its preset, whose colors are not known here
        if (ThemePaletteValues.ReadColors(source.Palette) is not { } light)
        {
            return [];
        }

        var palettes = new List<(string Scheme, Dictionary<string, string> Colors)> { (ModuleConstants.Palette.Light, light) };
        if (ThemePaletteValues.ReadColors(source.PaletteDark) is { } dark)
        {
            palettes.Add((ModuleConstants.Palette.Dark, dark));
        }

        var paletteChanged = HasPaletteDraft(source);
        var documents = new List<(string File, JToken Document)> { (ThemeStorage.HeaderGroupFile, source.Header), (ThemeStorage.FooterGroupFile, source.Footer) };
        documents.AddRange(source.Templates.Select(x => (ThemeStorage.GetTemplateFile(x.Key), x.Value)));

        return documents
            .Where(x => x.Document != null && (paletteChanged || source.Drafts.ContainsKey(x.File)))
            .SelectMany(x => GetItems(x.Document).SelectMany(item => palettes.Select(palette => GetSectionColorError(x.File, item, palette.Scheme, palette.Colors))))
            .Where(x => x != null)
            .ToList();
    }

    protected virtual string GetSectionColorError(string file, JObject item, string scheme, IDictionary<string, string> colors)
    {
        var text = GetString(item, SectionTextColor);
        var background = GetString(item, SectionBackground);
        if (!TryResolveColor(text, colors, out var textValue, out var textColor) || !TryResolveColor(background, colors, out var backgroundValue, out var backgroundColor))
        {
            return null;
        }

        var ratio = ColorContrast.GetContrastRatio(textColor, backgroundColor);
        if (ratio >= TextContrastRatio)
        {
            return null;
        }

        return string.Create(CultureInfo.InvariantCulture,
            $"{file}: '{GetString(item, "id")}' has a contrast of {Math.Round(ratio, RatioDecimals):0.##}:1 in the {scheme} palette ({text} {textValue} on {background} {backgroundValue}), less than the {TextContrastRatio:0.##}:1 WCAG 2.2 AA asks for");
    }

    private static bool TryResolveColor(string name, IDictionary<string, string> colors, out string value, out PaletteColor color)
    {
        value = null;
        color = default;

        return name != null && colors.TryGetValue(name, out value) && PaletteColor.TryParse(value, out color);
    }

    // the sections of a section group or a template, and their blocks
    private static IEnumerable<JObject> GetItems(JToken document)
    {
        var content = document switch
        {
            JObject page when page["content"] is JArray sections => sections,
            JArray legacy => legacy.Skip(1),
            _ => [],
        };

        return GetItems(content);
    }

    private static IEnumerable<JObject> GetItems(IEnumerable<JToken> items) =>
        items.OfType<JObject>().SelectMany(x => x["blocks"] is JArray blocks ? GetItems((IEnumerable<JToken>)blocks).Prepend(x) : [x]);

    private static string GetString(JObject item, string name) => item[name] is JValue { Type: JTokenType.String } value ? (string)value : null;

    /// <summary>The publication puts a light or a dark palette live; the palette is then checked as a whole, as the storefront gets both.</summary>
    protected virtual bool HasPaletteDraft(ThemeSource source) =>
        source.Drafts.ContainsKey(ThemeStorage.PaletteFile) || source.Drafts.ContainsKey(ThemeStorage.DarkPaletteFile);

    /// <summary>
    /// The palette as the storefront gets it must meet WCAG 2.2 AA in both color schemes. The pairs are the designer's palette check,
    /// with a token the storefront announced and the palette leaves out not checked, as its color comes from the storefront's preset.
    /// </summary>
    protected virtual IList<string> ValidatePalette(ThemeSource source, JObject catalog)
    {
        // without light colors the snapshot has no palette at all, and the storefront keeps its preset
        if (ThemePaletteValues.ReadColors(source.Palette) is not { } light)
        {
            return [];
        }

        var palette = AbstractTypeFactory<ThemePalette>.TryCreateInstance();
        palette.Light = light;
        palette.Dark = ThemePaletteValues.ReadColors(source.PaletteDark);

        var request = AbstractTypeFactory<ThemePaletteCheckRequest>.TryCreateInstance();
        request.Palette = palette;
        request.Tokens = GetPaletteTokens(catalog);

        return themePaletteService.CheckPalette(request).Failures.Select(GetContrastError).ToList();
    }

    protected virtual ThemePaletteTokens GetPaletteTokens(JObject catalog)
    {
        var tokens = AbstractTypeFactory<ThemePaletteTokens>.TryCreateInstance();
        if (catalog?[PaletteTokensKey] is JObject announced)
        {
            tokens.Light = GetStrings(announced[ModuleConstants.Palette.Light]);
            tokens.Dark = GetStrings(announced[ModuleConstants.Palette.Dark]);
        }

        return tokens;
    }

    protected virtual string GetContrastError(PaletteContrastFailure failure)
    {
        var file = failure.Scheme == ModuleConstants.Palette.Dark ? ThemeStorage.DarkPaletteFile : ThemeStorage.PaletteFile;

        return string.Create(CultureInfo.InvariantCulture,
            $"{file}: '{failure.Pair}' has a contrast of {failure.Ratio:0.##}:1 ({failure.Text} {failure.TextColor} on {failure.Background} {failure.BackgroundColor}), less than the {failure.MinimumRatio:0.##}:1 WCAG 2.2 AA asks for");
    }

    /// <summary>Each draft by its path with the theme folder, at the version of the draft as it is stored.</summary>
    protected virtual IList<ThemeFileVersion> GetDraftVersions(string storeId, IThemeStorage storage, ThemeSource source)
    {
        return source.Drafts
            .Select(x =>
            {
                var version = AbstractTypeFactory<ThemeFileVersion>.TryCreateInstance();
                version.Path = storage.GetPath(x.Key);
                version.ETag = SiteBuilderContentVersion.CreateForThemeFile(storeId, version.Path, x.Value);
                version.Deleted = IsDeletion(x.Key, x.Value);

                return version;
            })
            .ToList();
    }

    /// <summary>The drafts must be those reviewed: none changed, none added and none gone, as each changes what goes live.</summary>
    /// <exception cref="SiteBuilderContentConflictException">They are not.</exception>
    protected virtual void CheckDraftVersions(IDictionary<string, string> expectedVersions, IList<ThemeFileVersion> drafts)
    {
        if (expectedVersions == null)
        {
            return;
        }

        var expected = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (path, eTag) in expectedVersions)
        {
            expected[path?.TrimStart('/') ?? string.Empty] = eTag?.Trim();
        }

        if (expected.Count != drafts.Count ||
            drafts.Any(x => !expected.TryGetValue(x.Path, out var eTag) || !string.Equals(eTag, x.ETag, StringComparison.Ordinal)))
        {
            throw new SiteBuilderContentConflictException(SiteBuilderContentConflictException.ThemeDraftsMessage);
        }
    }

    private static List<string> GetStrings(JToken token) =>
        (token as JArray)?.OfType<JValue>().Where(x => x.Type == JTokenType.String).Select(x => (string)x).ToList() ?? [];

    /// <summary>
    /// Sanitizes the HTML of every file again, as a draft saved before the checks existed may hold some that can run script:
    /// the snapshot is built from the sanitized files, and a sanitized draft goes live as sanitized.
    /// </summary>
    protected virtual IList<string> GuardThemeSource(ThemeSource source, JObject catalog)
    {
        var files = new Dictionary<string, JToken>(StringComparer.OrdinalIgnoreCase)
        {
            [ThemeStorage.TemplateRulesFile] = source.Rules,
            [ThemeStorage.HeaderGroupFile] = source.Header,
            [ThemeStorage.FooterGroupFile] = source.Footer,
            [ThemeStorage.BrandFile] = source.Brand,
            [ThemeStorage.SettingsDataFile] = source.SettingsData,
            [ThemeStorage.PaletteFile] = source.Palette,
            [ThemeStorage.DarkPaletteFile] = source.PaletteDark,
        };
        foreach (var (key, document) in source.Templates)
        {
            files[ThemeStorage.GetTemplateFile(key)] = document;
        }

        foreach (var (type, content) in source.CustomSections)
        {
            files[ThemeStorage.GetCustomSectionFile(type)] = content;
        }

        var errors = new List<string>();
        foreach (var (file, content) in files.Where(x => x.Value != null))
        {
            var result = contentGuard.GuardThemeFile(file, content, catalog);
            errors.AddRange(result.Errors);

            if (result.Changed && source.Drafts.TryGetValue(file, out var draft))
            {
                source.Drafts[file] = SiteBuilderContentGuardExtensions.Serialize(content, draft);
            }
        }

        return errors;
    }

    /// <summary>
    /// Sanitizes the live copies the validator compares the files with, as the files are sanitized, so that an item kept as it is live equals
    /// its copy. What the guard finds in them refuses nothing: they are live already.
    /// </summary>
    protected virtual void GuardLiveFiles(ThemeSource source, JObject catalog)
    {
        if (source.Live == null)
        {
            return;
        }

        foreach (var (key, live) in source.Live.Templates)
        {
            GuardLive(ThemeStorage.GetTemplateFile(key), live, source.Templates.TryGetValue(key, out var document) ? document : null);
        }

        GuardLive(ThemeStorage.HeaderGroupFile, source.Live.Header, source.Header);
        GuardLive(ThemeStorage.FooterGroupFile, source.Live.Footer, source.Footer);

        // a file without a draft is live as the source holds it, and is sanitized with it
        void GuardLive(string file, JToken live, JToken content)
        {
            if (live != null && !ReferenceEquals(live, content))
            {
                contentGuard.GuardThemeFile(file, live, catalog);
            }
        }
    }

    private async Task<JObject> GetCurrentCatalogAsync(string storeId, CancellationToken cancellationToken)
    {
        var catalog = await schemaCatalogService.GetAsync(storeId, hash: null, cancellationToken);

        return catalog == null ? null : ThemeJson.ParseObject(catalog);
    }

    protected virtual async Task<JObject> GetCatalogAsync(string storeId, string catalogHash, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(catalogHash))
        {
            throw new ThemeValidationException(["the publication names no schema catalog: preview the storefront first"]);
        }

        var catalog = await schemaCatalogService.GetAsync(storeId, catalogHash, cancellationToken)
            ?? throw new ThemeValidationException([$"there is no schema catalog '{catalogHash}': preview the storefront first"]);

        return ThemeJson.ParseObject(catalog);
    }

    protected virtual async Task<ThemeSource> GetThemeSourceAsync(IThemeStorage storage, bool includeDrafts)
    {
        var source = AbstractTypeFactory<ThemeSource>.TryCreateInstance();
        source.ThemeName = storage.ThemeName;
        source.Live = AbstractTypeFactory<ThemeSource>.TryCreateInstance();

        foreach (var file in await GetThemeFilesAsync(storage))
        {
            var content = await ReadThemeFileAsync(storage, source, file, includeDrafts);
            AddThemeFile(source, file, content);
            if (PlacesSections(file))
            {
                // a file without a draft is live as the source holds it
                var live = source.Drafts.ContainsKey(file) ? await ReadThemeFileAsync(storage, source.Live, file, includeDrafts: false) : content;
                AddThemeFile(source.Live, file, live);
            }
        }

        // the design is put in a snapshot only by a publication, which checks it against the storefront's catalog
        if (includeDrafts)
        {
            await AddDesignAsync(storage, source);
        }

        return source;
    }

    /// <summary>
    /// The drafts of the designs join the source's, so the publication checks their versions and puts them live with the rest: a deleted
    /// design's files go, and the store stops choosing it. Only the design the store shows is checked and put in the snapshot; the others' drafts
    /// go live as they are, or stay drafts when they do not read as JSON.
    /// </summary>
    protected virtual async Task AddDesignAsync(IThemeStorage storage, ThemeSource source)
    {
        var designs = await ThemeDesigns.ReadAsync(storage, includeDrafts: true);
        foreach (var (file, draft) in designs.Drafts)
        {
            source.Drafts[file] = draft;
        }

        foreach (var file in designs.DamagedFiles)
        {
            source.InvalidFiles.Add(file);
        }

        LeaveOutDamagedDesigns(source, designs);
        AddDeletions(source, designs);
        AddShownDesign(source, designs);
    }

    /// <summary>
    /// Sources or a title a write cut short are not published, nor taken for the deletion of the design: they are saved again. A build cut short
    /// reads as none, which the design the store shows is refused for by <see cref="ValidateDesign"/>.
    /// </summary>
    protected virtual void LeaveOutDamagedDesigns(ThemeSource source, ThemeDesigns designs)
    {
        foreach (var design in designs.Designs.Where(x => !x.IsDeleted))
        {
            var damaged = design.DamagedFiles
                .Where(file => file == ThemeDesignFiles.GetSourcesFile(design.Name) || file == ThemeDesignFiles.GetMetaFile(design.Name))
                .ToList();
            if (damaged.Count > 0)
            {
                LeaveOutDamagedDesign(source, designs, design, damaged);
            }
        }
    }

    /// <summary>
    /// The files of the deleted designs go. One of them chosen leaves the choice to the design it shows meanwhile: its base, or the storefront's
    /// default, which is written too, as with nothing chosen the theme's only design left would go live unasked.
    /// </summary>
    protected virtual void AddDeletions(ThemeSource source, ThemeDesigns designs)
    {
        foreach (var file in designs.Designs.Where(x => x.IsDeleted).SelectMany(x => x.StoredFiles))
        {
            source.Drafts[file] = ThemeTemplateDeletion.Tombstone;
        }

        if (designs.Find(designs.Choice) is { IsActive: false })
        {
            source.Drafts[ThemeDesignFiles.ChoiceFile] = designs.ShownBuiltIn is { } shown
                ? ThemeDesignState.SerializeChoice(shown)
                : ThemeDesignState.SerializeDefaultChoice();
        }
    }

    /// <summary>
    /// The design the snapshot gets. A built-in one leaves the own ones out of it: they are neither shown nor checked, though their drafts go live.
    /// </summary>
    protected virtual void AddShownDesign(ThemeSource source, ThemeDesigns designs)
    {
        if (designs.ShownBuiltIn is { } builtIn)
        {
            source.BuiltInDesign = builtIn;
            return;
        }

        if (designs.Shown is not { } state)
        {
            return;
        }

        var shownDesign = AbstractTypeFactory<ThemeDesignSource>.TryCreateInstance();
        shownDesign.Name = state.Name;
        shownDesign.Title = state.Title;
        shownDesign.Files = new Dictionary<string, string>(state.Files, StringComparer.Ordinal);
        shownDesign.SourcesHash = state.SourcesHash;
        shownDesign.Css = state.Css;
        shownDesign.Build = state.Build;
        source.Design = shownDesign;
    }

    /// <summary>A damaged design the store is to show refuses the publication; another one keeps its drafts, and the rest goes live.</summary>
    /// <param name="damaged">The design's files that do not read, by their path in the theme folder.</param>
    protected virtual void LeaveOutDamagedDesign(ThemeSource source, ThemeDesigns designs, ThemeDesignState design, IList<string> damaged)
    {
        // with none chosen the store shows the theme's only design
        var shown = designs.IsNothingChosen
            ? designs.Designs.Count(x => !x.IsDeleted) == 1
            : string.Equals(designs.Choice, design.Name, StringComparison.Ordinal);
        if (shown)
        {
            foreach (var file in damaged)
            {
                source.InvalidFiles.Add(file);
            }

            return;
        }

        foreach (var file in design.Drafts.Keys)
        {
            source.Drafts.Remove(file);
        }
    }

    /// <summary>The design of a theme of before its several designs moves to its folder before a publication reads the drafts.</summary>
    protected virtual Task MoveLegacyDesignAsync(IThemeStorage storage, CancellationToken cancellationToken, CancellationToken requestToken) =>
        ThemeDesignLegacy.MoveAsync(storage, fileExtensionService, cancellationToken, requestToken);

    /// <summary>
    /// The design must be the sources' and built from them, by the storefront the catalog is of: the server cannot build its CSS, so it checks
    /// the CSS the designer saved. Sets the address the snapshot gives the CSS at.
    /// </summary>
    protected virtual IList<string> ValidateDesign(string storeId, ThemeSource source, JObject catalog)
    {
        if (source.BuiltInDesign != null)
        {
            return ValidateBuiltInDesign(source.BuiltInDesign, catalog);
        }

        var design = source.Design;
        if (design == null)
        {
            return [];
        }

        var urlPolicy = urlPolicyFactory?.Invoke();
        if (urlPolicy == null)
        {
            return ["design: the server cannot check the theme's design here, so the publication would serve it unchecked"];
        }

        var errors = ThemeDesignFiles.Validate(design.Name, design.Files, urlPolicy.IsAssetUrl).Select(x => $"design: {x}").ToList();
        if (errors.Count > 0)
        {
            return errors;
        }

        if (GetBuildError(design) is { } buildError)
        {
            return [buildError];
        }

        errors.AddRange(ValidateDesignStyles(design, catalog, urlPolicy));
        errors.AddRange(new ThemeCssValidator(urlPolicy).Validate(design.Css, design.Name).Select(x => $"design: the theme's CSS: {x}"));

        CheckFrontendVersion(design, GetFrontendVersion(catalog), errors);

        design.CssUrl = ThemeDesignFiles.GetCssUrl(storeId, design.Build.CssHash);
        if (design.CssUrl == null)
        {
            errors.Add($"design: the store id \"{storeId}\" cannot be in the address the storefront loads the theme's CSS from");
        }

        return errors;
    }

    protected virtual IList<string> ValidateBuiltInDesign(string name, JObject catalog) =>
        ThemeDesignFiles.GetDesigns(catalog).Contains(name, StringComparer.Ordinal)
            ? []
            : [$"design: the storefront has no built-in design \"{name}\": update it, or choose another design"];

    /// <summary>The styles stand for the theme's while the design is shown, so they pass the checks the theme's pass.</summary>
    protected virtual IEnumerable<string> ValidateDesignStyles(ThemeDesignSource design, JObject catalog, CustomSectionUrlPolicy urlPolicy)
    {
        var palette = GetPaletteTokens(catalog);
        var paletteTokens = (palette.Light ?? []).Concat(palette.Dark ?? []).ToHashSet(StringComparer.Ordinal);

        return ThemeDesignFiles.ValidateStyles(design.Name, design.Files, catalog, paletteTokens.Count > 0 ? paletteTokens : null, urlPolicy.IsAssetUrl)
            .Select(x => $"design: {x}");
    }

    /// <summary>
    /// The server cannot build the CSS: a design chosen unbuilt, or changed since its build, would go live without its look. Null when the CSS is
    /// built from the design's sources.
    /// </summary>
    protected virtual string GetBuildError(ThemeDesignSource design)
    {
        var shown = design.Title ?? design.Name;
        if (design.Css == null || design.Build == null)
        {
            return $"design: the design \"{shown}\" the store is to show is not built: {ThemeDesignFiles.OpenDesignerHint} and open the design " +
                   "there, whose preview builds its CSS from its sources and saves it; then publish again";
        }

        if (!string.Equals(design.Build.SourcesHash, design.SourcesHash, StringComparison.Ordinal) ||
            !string.Equals(design.Build.CssHash, ThemeDesignFiles.ComputeHash(design.Css), StringComparison.Ordinal))
        {
            return $"design: the design \"{shown}\" the store is to show changed since its CSS was built: {ThemeDesignFiles.OpenDesignerHint} " +
                   "and open the design there to build it again; then publish again";
        }

        return null;
    }

    private static void CheckFrontendVersion(ThemeDesignSource design, string frontendVersion, List<string> errors)
    {
        if (frontendVersion == null)
        {
            errors.Add("design: the storefront does not say its version, so it may not know theme designs: update it, or delete the design");
        }
        else if (!string.Equals(design.Build.BuiltWith, frontendVersion, StringComparison.Ordinal))
        {
            errors.Add($"design: rebuild needed: the CSS was built by storefront {design.Build.BuiltWith}, the storefront is {frontendVersion}: " +
                       $"{ThemeDesignFiles.OpenDesignerHint} to build it again");
        }
    }

    protected virtual string GetFrontendVersion(JObject catalog) => ThemeDesignFiles.GetFrontendVersion(catalog);

    protected virtual async Task WritePublishedCssAsync(IThemeStorage storage, ThemeDesignSource design, CancellationToken cancellationToken)
    {
        if (design?.CssUrl == null)
        {
            return;
        }

        var file = ThemeDesignFiles.GetPublishedCssFile(design.Build.CssHash);
        cancellationToken.ThrowIfCancellationRequested();

        // a file a failed write cut short is written again: the endpoint serves it only when its content has its hash
        var published = ThemeDesignState.ReadPublishedCss(await storage.ReadAsync(file));
        if (published == null || !string.Equals(ThemeDesignFiles.ComputeHash(published), design.Build.CssHash, StringComparison.Ordinal))
        {
            await ThemeFileExtensions.WriteAsync(storage, file, ThemeDesignState.SerializePublishedCss(design.Css));
        }
    }

    /// <summary>Every file the publication puts live, and the design's published CSS, must be of a type the platform stores.</summary>
    /// <exception cref="ThemeValidationException">The platform refuses a file.</exception>
    protected virtual Task CheckFileExtensionsAsync(ThemeSource source)
    {
        var files = source.Drafts.Where(x => !IsDeletion(x.Key, x.Value)).Select(x => x.Key).ToList();
        if (source.Design?.CssUrl != null)
        {
            files.Add(ThemeDesignFiles.GetPublishedCssFile(source.Design.Build.CssHash));
        }

        return ThemeFileExtensions.CheckAsync(fileExtensionService, files);
    }

    /// <summary>A draft that deletes its live file: a template's, or a file of the design's.</summary>
    protected virtual bool IsDeletion(string file, string content) =>
        ThemeTemplateDeletion.IsDeletion(file, content) || ThemeDesignState.IsDeletion(file, content);

    /// <summary>A template, the header or the footer: a file whose sections the validator checks against the catalog.</summary>
    protected virtual bool PlacesSections(string file) => GetTemplateKey(file) != null || ThemeCustomSections.IsSectionGroupFile(file);

    protected virtual async Task<IList<string>> GetThemeFilesAsync(IThemeStorage storage)
    {
        var templateKeys = await GetTemplateKeysAsync(storage);
        var customSectionTypes = await GetCustomSectionTypesAsync(storage);

        return ThemeStorage.PartFiles
            .Concat(templateKeys.Select(ThemeStorage.GetTemplateFile))
            .Concat(customSectionTypes.Select(ThemeStorage.GetCustomSectionFile))
            .ToList();
    }

    // a part the source has no place for fails at the first use of the publisher, not by leaving the part out of every publication
    private static Action<ThemeSource, JToken> GetPartSetter(string file) => file switch
    {
        ThemeStorage.TemplateRulesFile => (source, content) => source.Rules = content,
        ThemeStorage.HeaderGroupFile => (source, content) => source.Header = content,
        ThemeStorage.FooterGroupFile => (source, content) => source.Footer = content,
        ThemeStorage.BrandFile => (source, content) => source.Brand = content,
        ThemeStorage.SettingsDataFile => (source, content) => source.SettingsData = content,
        ThemeStorage.PaletteFile => (source, content) => source.Palette = content,
        ThemeStorage.DarkPaletteFile => (source, content) => source.PaletteDark = content,
        ThemeStorage.StylesFile => (source, content) => source.Styles = content,
        _ => throw new InvalidOperationException($"The theme part '{file}' has no place in the theme source."),
    };

    protected virtual void AddThemeFile(ThemeSource source, string file, JToken content)
    {
        if (ThemeParts.TryGetValue(file, out var setPart))
        {
            setPart(source, content);
        }
        else if (content != null && GetTemplateKey(file) is { } key)
        {
            source.Templates[key] = content;
        }
        else if (content != null && ThemeCustomSections.GetCustomSectionType(file) is { } type)
        {
            source.CustomSections[type] = content;
        }
    }

    protected virtual string GetTemplateKey(string file)
    {
        var folder = ThemeStorage.TemplatesFolder + "/";

        return file.StartsWith(folder, StringComparison.OrdinalIgnoreCase) ? ThemeStorage.GetTemplateKey(file[folder.Length..]) : null;
    }

    protected virtual async Task<IList<string>> GetDraftsAsync(IThemeStorage storage)
    {
        var drafts = new List<string>();
        foreach (var file in await GetThemeFilesAsync(storage))
        {
            if (await storage.ExistsAsync(storage.GetDraftPath(file)))
            {
                drafts.Add(file);
            }
        }

        // the designs' drafts are published with the rest
        drafts.AddRange(await ThemeDesigns.ListDraftsAsync(storage));

        return drafts;
    }

    protected virtual async Task<IList<string>> GetNewDraftsAsync(IThemeStorage storage, IEnumerable<string> drafts)
    {
        var newDrafts = new List<string>();
        foreach (var file in drafts)
        {
            if (!await storage.ExistsAsync(file))
            {
                newDrafts.Add(file);
            }
        }

        return newDrafts;
    }

    protected virtual async Task<IList<string>> GetDeletedDraftsAsync(IThemeStorage storage, IEnumerable<string> drafts)
    {
        var deleted = new List<string>();
        foreach (var file in drafts.Where(x => GetTemplateKey(x) != null))
        {
            if (ThemeTemplateDeletion.IsDeletion(file, await storage.ReadAsync(storage.GetDraftPath(file))))
            {
                deleted.Add(file);
            }
        }

        return deleted;
    }

    protected virtual async Task<JToken> ReadThemeFileAsync(IThemeStorage storage, ThemeSource source, string file, bool includeDrafts)
    {
        var draft = includeDrafts ? await storage.ReadAsync(storage.GetDraftPath(file)) : null;
        if (draft != null)
        {
            source.Drafts[file] = draft;
        }

        // a deleted template is left out of the source, and its draft goes live as the removal of the live file
        if (ThemeTemplateDeletion.IsDeletion(file, draft))
        {
            source.DeletedTemplates.Add(GetTemplateKey(file));
            return null;
        }

        var content = draft ?? await storage.ReadAsync(file);
        if (content == null)
        {
            return null;
        }

        try
        {
            return ThemeJson.Parse(content);
        }
        catch (JsonReaderException)
        {
            source.InvalidFiles.Add(file);
            return null;
        }
    }

    protected virtual Task<IList<string>> GetCustomSectionTypesAsync(IThemeStorage storage) => ThemeCustomSections.ListTypesAsync(storage);

    protected virtual async Task<IList<string>> GetTemplateKeysAsync(IThemeStorage storage)
    {
        var fileNames = await storage.ListFilesAsync(ThemeStorage.TemplatesFolder);

        return fileNames
            .Select(x => ThemeStorage.GetTemplateKey(storage.GetLivePath(x)))
            .Where(x => x != null)
            .Distinct(StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>Adds each live file to <paramref name="replaced"/> before writing over it, so a failure can put it back.</summary>
    protected virtual async Task WriteLiveFilesAsync(IThemeStorage storage, IDictionary<string, string> drafts, IList<LiveFile> replaced, CancellationToken cancellationToken)
    {
        foreach (var (file, content) in drafts)
        {
            cancellationToken.ThrowIfCancellationRequested();
            replaced.Add(new LiveFile(file, await storage.ReadAsync(file)));
            if (IsDeletion(file, content))
            {
                await storage.RemoveAsync([file]);
            }
            else
            {
                await ThemeFileExtensions.WriteAsync(storage, file, content);
            }
        }
    }

    protected virtual async Task RestoreLiveFilesAsync(string storeId, IThemeStorage storage, IList<LiveFile> files)
    {
        foreach (var file in files.Reverse())
        {
            try
            {
                if (file.Content == null)
                {
                    await storage.RemoveAsync([file.File]);
                }
                else
                {
                    await storage.WriteAsync(file.File, file.Content);
                }
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Could not put back the live file {File} of theme {Theme} (store {StoreId}) after a failed publication.",
                    file.File, storage.ThemeName, storeId);
            }
        }
    }

    /// <summary>A failed publication left with its record would be served wherever the pointer cannot be read.</summary>
    protected virtual async Task RemovePublicationAsync(string storeId, IThemeStorage storage, int publication)
    {
        try
        {
            await storage.RemovePublicationAsync(publication);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Could not remove the failed publication {Publication} of theme {Theme} (store {StoreId}).",
                publication, storage.ThemeName, storeId);
        }
    }

    /// <summary>A draft left behind changes nothing when it is published again, so a failure does not fail the publication.</summary>
    protected virtual async Task RemoveDraftsAsync(string storeId, IThemeStorage storage, ICollection<string> files)
    {
        if (files.Count == 0)
        {
            return;
        }

        try
        {
            await storage.RemoveAsync(files.Select(storage.GetDraftPath));
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not remove the published drafts of theme {Theme} (store {StoreId}); publishing them again changes nothing.",
                storage.ThemeName, storeId);
        }
    }

    /// <summary>The history and the change events leave the design's files out: they are the builder's own, which no one restores by hand.</summary>
    protected virtual IList<PublishedThemeFile> GetPublishedFiles(IThemeStorage storage, IDictionary<string, string> drafts)
    {
        return drafts
            .Where(x => !ThemeDesignFiles.IsDesignFile(x.Key))
            .Select(x =>
            {
                var file = AbstractTypeFactory<PublishedThemeFile>.TryCreateInstance();
                file.Path = storage.GetPath(x.Key);
                // a removed file has no content for the history to keep
                file.Content = ThemeTemplateDeletion.IsDeletion(x.Key, x.Value) ? null : x.Value;

                return file;
            })
            .ToList();
    }

    protected virtual async Task AfterPublishAsync(string storeId, IList<PublishedThemeFile> files, ClaimsPrincipal user, CancellationToken cancellationToken)
    {
        if (files.Count == 0)
        {
            return;
        }

        var changedEntries = files.Select(x => CreateChangedEntry(x.Path, x.Content == null ? EntryState.Deleted : EntryState.Modified)).ToList();
        await eventPublisher.Publish(new SiteBuilderContentChangedEvent(ContentConstants.ContentTypes.Themes, changedEntries), cancellationToken);

        var record = ContentHistoryRecord.Create(ModuleConstants.GitHistory.PublishedSummary, Guid.NewGuid().ToString("N"), user);
        foreach (var file in files)
        {
            record.AddEntry(HistoryItem.ForThemeFile(file.Path), file.Content);
        }

        await contentHistory.RecordAsync(storeId, record, cancellationToken);
    }

    protected virtual GenericChangedEntry<FileEntity> CreateChangedEntry(string path, EntryState state)
    {
        var file = AbstractTypeFactory<FileEntity>.TryCreateInstance();
        file.Path = path;
        file.Type = ContentConstants.ContentTypes.Themes;

        return new GenericChangedEntry<FileEntity>(file, state);
    }

    protected virtual void LogSnapshotSize(string storeId, int publication, string language, string content)
    {
        using var compressed = new MemoryStream();
        using (var gzip = new GZipStream(compressed, CompressionLevel.Optimal, leaveOpen: true))
        {
            var bytes = Encoding.UTF8.GetBytes(content);
            gzip.Write(bytes, 0, bytes.Length);
        }

        var threshold = options.Value.SizeWarningThreshold;
        if (compressed.Length > threshold)
        {
            logger.LogWarning(
                "The theme snapshot {Publication} of store {StoreId} in {Language} is {Size} bytes gzipped, more than {Limit}.",
                publication, storeId, language, compressed.Length, threshold);
        }
    }

    protected sealed record LiveFile(string File, string Content);
}
