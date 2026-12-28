using VirtoCommerce.ContentModule.Core;
using VirtoCommerce.MCP.Core.Roles;
using VirtoCommerce.Platform.Core;
using VirtoCommerce.SiteBuilder.Core;
using CustomerPermissions = VirtoCommerce.CustomerModule.Core.ModuleConstants.Security.Permissions;
using SiteBuilderPermissions = VirtoCommerce.SiteBuilder.Core.ModuleConstants.Security.Permissions;

namespace VirtoCommerce.SiteBuilder.MCP.Roles;

// The role of a site designer who works through an AI agent, for the MCP module's Agent setup. The AI agents guide's
// Production setup (docs/ai-agents.md) lists the same permissions, and a test compares the two.
public static class SiteDesignerRole
{
    public const string Id = "site-designer";

    public static McpRole Create()
    {
        return new McpRole
        {
            Id = Id,
            ModuleId = ModuleConstants.ModuleId,
            Name = "Site designer (AI agents)",
            Description = "Owns how the site looks, through an AI agent: product, category and page templates and the rules that choose them, " +
                "the header, footer, brand, palette and styles, and the menus that the header and footer name.",
            Permissions =
            [
                Permission(SiteBuilderPermissions.Access, "Access to Site Builder: the module's access permission."),
                Permission(SiteBuilderPermissions.Read, "Every read tool, the prompts, and the schema and rule-condition resources, in the stores it covers."),
                Permission(SiteBuilderPermissions.Update, "The template and theme edits, with builder:templates or builder:theme, and restoring versions and discarding drafts."),
                Permission(SiteBuilderPermissions.Publish, "publish_theme, as a request for approval."),
                Permission(SiteBuilderPermissions.Templates, "With builder:update, edit_template, delete_template and edit_template_rules."),
                Permission(SiteBuilderPermissions.Theme, "With builder:update, edit_theme_draft, create_section_type and change_section_type."),
                Permission(ContentConstants.Security.Permissions.Read, "search_link_lists: the store's link lists, the menus that the header and footer name, belong to the Content module."),
                Permission(ContentConstants.Security.Permissions.Update, "change_link_lists: the links of those menus, which show once approved."),
                Permission(PlatformConstants.Security.Permissions.AssetRead, "search_assets: the images and files of the store's asset library."),
                Permission(PlatformConstants.Security.Permissions.AssetCreate, "With builder:update, upload_asset: logos, the favicon and font files."),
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
