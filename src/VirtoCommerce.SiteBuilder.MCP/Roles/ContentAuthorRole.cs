using VirtoCommerce.MCP.Core.Roles;
using VirtoCommerce.Platform.Core;
using VirtoCommerce.SiteBuilder.Core;
using CustomerPermissions = VirtoCommerce.CustomerModule.Core.ModuleConstants.Security.Permissions;
using SiteBuilderPermissions = VirtoCommerce.SiteBuilder.Core.ModuleConstants.Security.Permissions;

namespace VirtoCommerce.SiteBuilder.MCP.Roles;

// The role of a content author who works through an AI agent, for the MCP module's Agent setup. The AI agents guide's
// Production setup (docs/ai-agents.md) lists the same permissions, and a test compares the two.
public static class ContentAuthorRole
{
    public const string Id = "content-author";

    public static McpRole Create()
    {
        return new McpRole
        {
            Id = Id,
            ModuleId = ModuleConstants.ModuleId,
            Name = "Content author (AI agents)",
            Description = "Works on the site's content through an AI agent: landing pages and content pages, their translations and SEO, " +
                "the Shared Components they place, and who sees a page.",
            Permissions =
            [
                Permission(SiteBuilderPermissions.Access, "Access to Site Builder: the module's access permission."),
                Permission(SiteBuilderPermissions.Read, "Every read tool, the prompts, and the schema and rule-condition resources, in the stores it covers."),
                Permission(SiteBuilderPermissions.Update, "Editing page drafts, page settings, language links and translations, bulk changes, restoring versions and discarding drafts."),
                Permission(SiteBuilderPermissions.Create, "create_page, and with builder:update, convert_page_to_multilanguage."),
                Permission(SiteBuilderPermissions.Publish, "publish_page and unpublish_page, as requests for approval."),
                Permission(SiteBuilderPermissions.SharedComponentsRead, "search_shared_components, and the pages that place Shared Components, in the stores it covers."),
                Permission(SiteBuilderPermissions.SharedComponentsCreate, "create_shared_component, with builder:shared-components:read."),
                Permission(SiteBuilderPermissions.SharedComponentsUpdate, "change_shared_component, with builder:shared-components:read."),
                Permission(PlatformConstants.Security.Permissions.AssetRead, "search_assets: the images and files of the store's asset library."),
                Permission(PlatformConstants.Security.Permissions.AssetCreate, "With builder:update, upload_asset: the pictures of a page."),
                Permission(PlatformConstants.Security.Permissions.SettingQuery, "The store settings and user groups resources: a store's languages, and the user groups a page's audience names."),
                Permission(CustomerPermissions.Read, "The organizations resource, granted for every organization: the organizations a page's audience names."),
                Permission(VirtoCommerce.MCP.Core.ModuleConstants.Security.Permissions.AuditRead, "The Agent audit log: what the agent did, and why it was refused."),
            ],
        };
    }

    private static McpRolePermission Permission(string name, string reason)
    {
        return new McpRolePermission { Name = name, Reason = reason };
    }
}
