using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using VirtoCommerce.MCP.Core.Roles;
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
    private const string Fence = "```";

    public static TheoryData<string> DeclaredRoleIds => new(DeclaredRoles().Select(x => x.Id));

    [Theory]
    [MemberData(nameof(DeclaredRoleIds))]
    public void TheReadme_ListsTheDeclaredPermissions(string roleId)
    {
        var role = DeclaredRoles().Single(x => x.Id == roleId);
        var listed = JsonSerializer.Deserialize<string[]>(ReadRoleSection(role.Name).Json);
        var declared = role.Permissions.Select(x => x.Name).ToArray();

        var notDeclared = listed.Except(declared, StringComparer.Ordinal).ToArray();
        var notListed = declared.Except(listed, StringComparer.Ordinal).ToArray();

        Assert.True(notDeclared.Length == 0 && notListed.Length == 0,
            $"The json block under '{RoleHeadingPrefix}{role.Name}' in README.md differs from the declared role. " +
            $"In README.md, not declared: [{string.Join(", ", notDeclared)}]. Declared, not in README.md: [{string.Join(", ", notListed)}].");
    }

    [Theory]
    [MemberData(nameof(DeclaredRoleIds))]
    public void TheReadme_DescribesTheRoleAsDeclared(string roleId)
    {
        var role = DeclaredRoles().Single(x => x.Id == roleId);

        Assert.Contains(role.Description, ReadRoleSection(role.Name).Text, StringComparison.Ordinal);
    }

    private static IEnumerable<McpRole> DeclaredRoles() =>
        new ServiceCollection()
            .AddSiteBuilderMcp()
            .Where(x => x.ServiceType == typeof(McpRole))
            .Select(x => (McpRole)x.ImplementationInstance);

    // The text between the role's heading and its json block, and the block.
    private static (string Text, string Json) ReadRoleSection(string roleName)
    {
        var lines = ReadReadme();
        var setup = lines.FindIndex(x => !x.InCode && x.Line == SectionHeading);
        Assert.True(setup >= 0, $"README.md has no '{SectionHeading}' heading.");

        var heading = RoleHeadingPrefix + roleName;
        var start = lines.FindIndex(setup + 1, x => !x.InCode && (x.Line == heading || IsHeading(x.Line, maxLevel: 3)));
        Assert.True(start >= 0 && lines[start].Line == heading, $"README.md has no '{heading}' heading under '{SectionHeading}'.");

        var end = lines.FindIndex(start + 1, x => !x.InCode && IsHeading(x.Line, maxLevel: 4));
        var section = lines.GetRange(start + 1, (end < 0 ? lines.Count : end) - start - 1).Select(x => x.Line.Trim()).ToList();
        var open = section.IndexOf(Fence + "json");
        var close = open < 0 ? -1 : section.IndexOf(Fence, open + 1);
        Assert.True(open >= 0 && close > open, $"README.md has no closed ```json block under '{heading}'.");

        return (string.Join(' ', section.Take(open).Where(x => x.Length > 0)), string.Join('\n', section.Skip(open + 1).Take(close - open - 1)));
    }

    // Each line of README.md with whether it belongs to a code block, where a '#' starts no heading.
    private static List<(string Line, bool InCode)> ReadReadme()
    {
        var result = new List<(string Line, bool InCode)>();
        var inCode = false;

        foreach (var line in File.ReadAllLines(FindReadme()))
        {
            var isFence = line.TrimStart().StartsWith(Fence, StringComparison.Ordinal);
            result.Add((line.TrimEnd(), inCode || isFence));
            inCode ^= isFence;
        }

        return result;
    }

    private static bool IsHeading(string line, int maxLevel)
    {
        var level = line.TakeWhile(x => x == '#').Count();

        return level > 0 && level <= maxLevel && line.Length > level && line[level] == ' ';
    }

    private static string FindReadme()
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder != null; folder = folder.Parent)
        {
            if (File.Exists(Path.Combine(folder.FullName, "VirtoCommerce.SiteBuilder.sln")))
            {
                return Path.Combine(folder.FullName, "README.md");
            }
        }

        throw new InvalidOperationException($"No folder above '{AppContext.BaseDirectory}' holds VirtoCommerce.SiteBuilder.sln.");
    }
}
