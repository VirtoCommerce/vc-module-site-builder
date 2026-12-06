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
    /// The document of a new blank page. Once the store's catalog has the sections, it is the one a move would make of a blank page, breadcrumbs
    /// as a section and off in the settings: it shows them on a storefront that draws them from either, and a move leaves it alone.
    /// </summary>
    public static async Task<string> GetNewPageContentAsync(this ISchemaCatalogService schemaCatalogService, string storeId,
        CancellationToken cancellationToken = default)
    {
        var missingSections = await schemaCatalogService.GetMissingPageSettingsSectionsAsync(storeId, cancellationToken);

        return missingSections.Count == 0 ? PageSettingsConverter.NewPageContent : ModuleConstants.DefaultPageContent;
    }
}
