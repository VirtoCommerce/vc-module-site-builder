using System.Diagnostics.CodeAnalysis;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using VirtoCommerce.SiteBuilder.Core.Services;
using VirtoCommerce.SiteBuilder.Core.Theme;
using VirtoCommerce.StoreModule.Core.Services;

namespace VirtoCommerce.SiteBuilder.MCP.Services;

[SuppressMessage("Major Code Smell", "S107:Methods should not have too many parameters",
    Justification = "Each service is one an edit reads from; a parameter object would only hide them.")]
public class PageEditSourcesFactory(
    IAuthorizationService authorizationService,
    IGroupedPageService groupedPageService,
    IGroupedPageContentService pageContentService,
    ISiteBuilderSharedComponentService sharedComponentService,
    ISiteBuilderSharedComponentContentService sharedComponentContentService,
    ISchemaCatalogService schemaCatalogService,
    ICustomSectionService customSectionService,
    IStoreService storeService)
{
    public virtual PageEditSources Create(ClaimsPrincipal user, string storeId) =>
        new(authorizationService, groupedPageService, pageContentService, sharedComponentService, sharedComponentContentService, schemaCatalogService,
            customSectionService, storeService, user, storeId);
}
