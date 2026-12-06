using Newtonsoft.Json.Linq;
using VirtoCommerce.SiteBuilder.Core;
using VirtoCommerce.SiteBuilder.Core.Theme;
using VirtoCommerce.SiteBuilder.Data.Services;

namespace VirtoCommerce.SiteBuilder.Data.Extensions;

public static class PageSettingsSectionsExtensions
{
    public static async Task<IList<string>> GetMissingPageSettingsSectionsAsync(this ISchemaCatalogService schemaCatalogService, string storeId,
        CancellationToken cancellationToken = default)
    {
        var catalog = await schemaCatalogService.GetCatalogObjectAsync(storeId, hash: null, cancellationToken);
        var sections = catalog?[ModuleConstants.SchemaKinds.Sections] as JObject;

        return PageSettingsConverter.SectionTypes.Where(x => sections?.ContainsKey(x) != true).ToList();
    }

    /// <summary>
    /// The document of a new blank page. Where the storefront draws the heading and breadcrumbs as sections, the page turns the breadcrumbs
    /// of its settings off, so that a later move does not add a breadcrumbs section the page never had.
    /// </summary>
    public static async Task<string> GetNewPageContentAsync(this ISchemaCatalogService schemaCatalogService, string storeId,
        CancellationToken cancellationToken = default)
    {
        var missingSections = await schemaCatalogService.GetMissingPageSettingsSectionsAsync(storeId, cancellationToken);

        return missingSections.Count == 0 ? PageSettingsConverter.MovedPageContent : ModuleConstants.DefaultPageContent;
    }
}
