using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using VirtoCommerce.MCP.Core;
using VirtoCommerce.MCP.Core.Roles;
using VirtoCommerce.MCP.Testing;
using VirtoCommerce.Platform.Core.Modularity;
using VirtoCommerce.SiteBuilder.MCP.Roles;
using Xunit;

namespace VirtoCommerce.SiteBuilder.Tests.Mcp;

public sealed class SiteBuilderRoleTests : IAsyncDisposable
{
    // Worked out from each tool's [McpPermission] and [Authorize], so that a change of a role or of a tool's permissions shows here.
    private static readonly string[] AuthorTools =
    [
        "change_page_settings", "change_shared_component", "convert_page_to_multilanguage", "create_page", "create_shared_component", "discard_draft",
        "edit_page_draft", "find_content_gaps", "get_preview", "get_publish_readiness", "get_site_overview", "link_page_language", "list_versions",
        "publish_page", "publish_theme", "reset_language_overrides", "restore_version", "search_assets", "search_shared_components", "search_site_pages",
        "search_templates", "set_translations", "unlink_page_language", "unpublish_page", "update_sections_bulk", "upload_asset",
    ];

    private static readonly string[] DesignerTools =
    [
        "change_link_lists", "change_page_settings", "change_section_type", "create_section_type", "delete_template", "discard_draft", "edit_page_draft",
        "edit_template", "edit_template_rules", "edit_theme_draft", "find_content_gaps", "get_preview", "get_publish_readiness", "get_site_overview",
        "link_page_language", "list_versions", "publish_page", "publish_theme", "reset_language_overrides", "restore_version", "search_assets",
        "search_link_lists", "search_site_pages", "search_templates", "set_translations", "unlink_page_language", "unpublish_page", "update_sections_bulk",
        "upload_asset",
    ];

    private readonly McpTestContext _context = new();

    public ValueTask DisposeAsync() => _context.DisposeAsync();

    [Fact]
    public void TheContentAuthor_SeesThePageLanguageSharedComponentAndPublishingTools()
    {
        Assert.Equal(AuthorTools, _context.Harness.GetVisibleToolNames(RoleUser(ContentAuthorRole.Id)));
    }

    [Fact]
    public void TheSiteDesigner_SeesTheTemplateThemeMenuAndPageEditTools()
    {
        Assert.Equal(DesignerTools, _context.Harness.GetVisibleToolNames(RoleUser(SiteDesignerRole.Id)));
    }

    [Fact]
    public void TheTwoRoles_OpenEveryToolOfTheToolset()
    {
        Assert.Equal(
            _context.Harness.Tools.Select(x => x.ProtocolTool.Name).Order(StringComparer.Ordinal),
            AuthorTools.Union(DesignerTools).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void WithTheMcpModule_TheModuleDeclaresBothRoles()
    {
        var roles = AssembleRoles(InitializeModule(mcpInstalled: true)).OrderBy(x => x.Role.Id, StringComparer.Ordinal).ToList();

        // The ids are what other modules' additions name, and the names are the AI agents guide's headings. A name says the
        // role is for AI agents: role names are unique on a platform, and plain job titles are often taken.
        Assert.Equal(
            [("content-author", "Content author (AI agents)"), ("site-designer", "Site designer (AI agents)")],
            roles.Select(x => (x.Role.Id, x.Role.Name)));
        Assert.All(roles, x => Assert.Equal("VirtoCommerce.SiteBuilder", x.Role.ModuleId));
        Assert.All(roles, x => Assert.Equal(McpScopes.Admin, x.Role.ScopeName));
        Assert.All(roles, x => Assert.False(string.IsNullOrWhiteSpace(x.Role.Description)));
        Assert.Equal(ContentAuthorRole.Create().Permissions.Select(x => x.Name), roles[0].GetPermissionNames());
        Assert.Equal(SiteDesignerRole.Create().Permissions.Select(x => x.Name), roles[1].GetPermissionNames());
    }

    [Fact]
    public void WithoutTheMcpModule_TheModuleDeclaresNoRole()
    {
        Assert.DoesNotContain(InitializeModule(mcpInstalled: false), x => x.ServiceType == typeof(McpRole));
    }

    private ClaimsPrincipal RoleUser(string roleId) => McpTestUser.WithPermissions(roleId, _context.Harness.GetRolePermissions(roleId));

    private static ServiceCollection InitializeModule(bool mcpInstalled)
    {
        var services = new ServiceCollection();
        new Web.Module
        {
            Configuration = new ConfigurationBuilder().Build(),
            ModuleInfo = new ManifestModuleInfo(),
            ModuleService = Mock.Of<IModuleService>(x => x.IsInstalled("VirtoCommerce.MCP") == mcpInstalled),
        }.Initialize(services);

        return services;
    }

    // As the MCP module assembles them on the platform, from what the module registered.
    private static IList<McpAssembledRole> AssembleRoles(IServiceCollection services)
    {
        using var provider = services.BuildServiceProvider();

        return new McpRoleAssembler(provider.GetServices<McpRole>(), provider.GetServices<McpRoleAddition>(), provider.GetServices<IMcpRoleSource>()).GetRoles();
    }
}
