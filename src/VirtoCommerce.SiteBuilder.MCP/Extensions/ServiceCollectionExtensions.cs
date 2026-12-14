using Microsoft.Extensions.DependencyInjection;
using VirtoCommerce.MCP.Core.Extensions;
using VirtoCommerce.Platform.Core.Jobs;
using VirtoCommerce.SiteBuilder.MCP.Jobs;
using VirtoCommerce.SiteBuilder.MCP.Roles;
using VirtoCommerce.SiteBuilder.MCP.Services;

namespace VirtoCommerce.SiteBuilder.MCP.Extensions;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddSiteBuilderMcp(this IServiceCollection services)
    {
        services.AddMcpCapabilities<McpAssemblyMarker>();
        services.AddMcpRole(ContentAuthorRole.Create());
        services.AddMcpRole(SiteDesignerRole.Create());
        services.AddTransient<PageDraftJobRunner>();
        services.AddTransient<TranslationSources>();
        services.AddTransient<SiteBuilderJobUsers>();
        services.AddTransient<SiteThemeStates>();
        services.AddTransient<SectionTypePages>();
        services.AddTransient<RemovedSectionTypes>();
        services.AddTransient<SectionTypeFindings>();
        services.AddTransient<PageEditSourcesFactory>();
        services.AddTransient<ThemeDryRuns>();
        services.AddTransient<PublicationDryRuns>();
        services.AddTransient<FilePageShipping>();
        services.AddTransient<AssetUploads>();
        services.AddBackgroundJob<UpdateSectionsBulkJob, UpdateSectionsBulkJobPayload>(triggerable: false);
        services.AddBackgroundJob<SetTranslationsJob, SetTranslationsJobPayload>(triggerable: false);

        return services;
    }
}
