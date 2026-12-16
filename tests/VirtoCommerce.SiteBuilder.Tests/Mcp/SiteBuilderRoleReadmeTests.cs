using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Extensions.DependencyInjection;
using VirtoCommerce.MCP.Core.Roles;
using VirtoCommerce.MCP.Testing;
using VirtoCommerce.SiteBuilder.MCP.Extensions;
using Xunit;

namespace VirtoCommerce.SiteBuilder.Tests.Mcp;

// README.md's "### Production setup" gives each role a heading of its name, "#### Content author" and "#### Site designer",
// then its description and a ```json block of its permissions. These tests read them under the heading of each role that
// AddSiteBuilderMcp declares, the roles Agent setup creates, so the README cannot drift from them.
public sealed class SiteBuilderRoleReadmeTests
{
    private const string SectionHeading = "### Production setup";
    private const string RoleHeadingPrefix = "#### ";

    public static TheoryData<string> DeclaredRoleIds => new(DeclaredRoles().Select(x => x.Id));

    [Theory]
    [MemberData(nameof(DeclaredRoleIds))]
    public void TheReadme_ListsTheDeclaredPermissions(string roleId)
    {
        var role = DeclaredRoles().Single(x => x.Id == roleId);

        McpReadme.Find().VerifyPermissions(RoleHeadingPrefix + role.Name, role.Permissions.Select(x => x.Name), SectionHeading);
    }

    [Theory]
    [MemberData(nameof(DeclaredRoleIds))]
    public void TheReadme_DescribesTheRoleAsDeclared(string roleId)
    {
        var role = DeclaredRoles().Single(x => x.Id == roleId);

        Assert.Contains(role.Description, McpReadme.Find().GetSection(RoleHeadingPrefix + role.Name, SectionHeading).Text, StringComparison.Ordinal);
    }

    private static IEnumerable<McpRole> DeclaredRoles() =>
        new ServiceCollection()
            .AddSiteBuilderMcp()
            .Where(x => x.ServiceType == typeof(McpRole))
            .Select(x => (McpRole)x.ImplementationInstance);
}
