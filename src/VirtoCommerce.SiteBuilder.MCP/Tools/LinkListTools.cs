using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authorization;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using VirtoCommerce.ContentModule.Core;
using VirtoCommerce.ContentModule.Core.Extensions;
using VirtoCommerce.ContentModule.Core.Model;
using VirtoCommerce.ContentModule.Core.Services;
using VirtoCommerce.MCP.Core;
using VirtoCommerce.MCP.Core.Attributes;
using VirtoCommerce.MCP.Core.Extensions;
using VirtoCommerce.MCP.Core.Models;
using VirtoCommerce.MCP.Core.Services;
using VirtoCommerce.Platform.Core.Common;
using VirtoCommerce.SiteBuilder.MCP.Extensions;
using VirtoCommerce.SiteBuilder.MCP.Services;
using VirtoCommerce.StoreModule.Core.Services;
using static VirtoCommerce.SiteBuilder.Core.ModuleConstants.Security.Permissions;

namespace VirtoCommerce.SiteBuilder.MCP.Tools;

[McpServerToolType]
[McpScope(McpScopes.Admin)]
public class LinkListTools(
    IAuthorizationService authorizationService,
    IStoreService storeService,
    IMenuLinkListService linkListService,
    IMenuLinkListSearchService linkListSearchService)
{
    public const string ObjectType = "link-lists";
    private const string ChangeAction = "change_link_lists";

    [McpServerTool(Name = "search_link_lists", ReadOnly = true, Destructive = false, Idempotent = true)]
    [McpPermission(Read)]
    [Authorize(ContentConstants.Security.Permissions.Read)]
    [Description("List a store's link lists, the menus that header and footer settings of the type 'menu' name: each with its " +
        "language and its links in order. A link's links are its sub-links: the list named as the link's title, in the same " +
        "language. A menu has one list per language, under one name.")]
    public async Task<McpPage<LinkListRow>> SearchLinkLists(
        RequestContext<CallToolRequestParams> context,
        IMcpPageSizeResolver pageSizeResolver,
        [Description("Store id.")] string store_id,
        [Description("Text in the list's name.")] string name = null,
        [Description("Only lists of this language, for example 'en-US'.")] string language = null,
        [Description("Rows to skip, from 0. Use next_skip of the previous page.")] int? skip = null,
        [Description("Rows to return. Omit it for the default page size.")] int? take = null)
    {
        await EnsureStoreAllowedAsync(context, store_id);

        var lists = await linkListSearchService.SearchAllNoClone(store_id.Trim());
        var rows = lists
            .Where(x => string.IsNullOrWhiteSpace(name) || x.Name.Contains(name.Trim(), StringComparison.OrdinalIgnoreCase))
            .Where(x => string.IsNullOrWhiteSpace(language) || x.Language.EqualsIgnoreCase(language.Trim()))
            .OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(x => x.Language, StringComparer.OrdinalIgnoreCase)
            .Select(x => LinkListRow.From(x, lists))
            .ToList();

        return McpPage<LinkListRow>.FromList(rows, await pageSizeResolver.GetPagingAsync(skip, take));
    }

    [McpServerTool(Name = ChangeAction, ReadOnly = false, Destructive = true, Idempotent = false)]
    [McpPermission(Read)]
    [Authorize(ContentConstants.Security.Permissions.Update)]
    [McpRequiresApproval(Condition = nameof(NeedsApproval))]
    [Description("Create or change link lists, the menus of the header and the footer. Pass every list of the change in one call, " +
        "so that it waits for one approval: the header's menu with its sub-links, the footer's columns, each language. The links " +
        "you pass replace all links of the list, so read it first with search_link_lists. A list has no draft: once a second " +
        "person approves the call, the storefront shows the links at once wherever the list is named. Sub-links show in the " +
        "full-screen catalog menu and on phones; the horizontal menu and the footer show the first level only. A new list shows " +
        "nowhere until a header or footer setting names it (edit_theme_draft). Call it with dryRun first: it shows the change and answers " +
        "expected_versions. Then call it with those expected_versions unchanged; it is refused if a list changed since. The tool " +
        "deletes no list.")]
    public async Task<LinkListsChange> ChangeLinkLists(
        RequestContext<CallToolRequestParams> context,
        [Description("Store id.")] string store_id,
        [Description("The lists to create or change.")] LinkListInput[] link_lists,
        [Description("The expected_versions of the dry run, unchanged. Required without dryRun, so that exactly what was reviewed is changed.")] Dictionary<string, string> expected_versions = null,
        [Description("true to return what would change, without saving it.")] bool dryRun = false)
    {
        await EnsureStoreAllowedAsync(context, store_id);
        if (link_lists is not { Length: > 0 })
        {
            throw new McpException("Pass link_lists: each with its name and links.");
        }

        var storeId = store_id.Trim();
        var store = await storeService.GetNoCloneAsync(storeId) ?? throw new McpException($"Store '{storeId}' was not found.");
        var documents = LinkListDocument.Read(link_lists, store.DefaultLanguage, store.Languages ?? []);
        var lists = await linkListSearchService.SearchAll(store.Id);

        var change = new LinkListsChange
        {
            Action = ChangeAction,
            ObjectType = ObjectType,
            ObjectId = store.Id,
            ObjectName = $"Link lists of store '{store.Id}'",
            DryRun = dryRun,
        };
        ReviewedVersions.Pin(change, documents.Select(x => KeyValuePair.Create(x.Key, LinkListDocument.GetVersion(x.Find(lists)))), expected_versions, dryRun);

        var changed = documents.Where(x => !x.Matches(x.Find(lists))).ToList();
        foreach (var document in changed)
        {
            change.AddChange(document.Key, LinkListDocument.Describe(document.Find(lists)), document.Describe());
        }

        if (changed.Count == 0)
        {
            change.AddWarning("The call changes nothing, so nothing was written.");
            return change;
        }

        AddWarnings(change, documents, changed, lists);
        if (dryRun)
        {
            return change;
        }

        await linkListService.SaveChangesAsync(changed.Select(x => x.Apply(x.Find(lists), store.Id)).ToList());

        return change;
    }

    // Without the reviewed versions a call is a dry run or is refused, so only a call that names them waits for approval.
    public static bool NeedsApproval(IReadOnlyDictionary<string, JsonElement> arguments) => ReviewedVersions.AreGiven(arguments);

    private Task EnsureStoreAllowedAsync(RequestContext<CallToolRequestParams> context, string storeId) =>
        string.IsNullOrWhiteSpace(storeId)
            ? throw new McpException("Pass store_id: a link list belongs to a store.")
            : authorizationService.EnsureStoreAllowedAsync(context.User, storeId.Trim());

    private static void AddWarnings(LinkListsChange change, IList<LinkListDocument> documents, IList<LinkListDocument> changed, IList<MenuLinkList> lists)
    {
        change.AddWarning("A link list has no draft: once approved, the storefront shows the links at once wherever a header, a footer, " +
            "a store setting or white-labeling names the list.");

        // A link's sub-links replace the list of its name, which may show elsewhere too; without them, a list of that name shows under
        // the link by chance.
        foreach (var document in documents)
        {
            foreach (var link in document.Links.Where(x => LinkListDocument.Find(lists, x.Title.Trim(), document.Language) != null))
            {
                var title = link.Title.Trim();
                var key = $"{document.Language}/{title}";
                if (link.Links == null)
                {
                    change.AddWarning($"The link '{title}' of '{document.Key}' has the name of another list, whose links show as its sub-links.");
                }
                else if (changed.Any(x => x.Key.EqualsIgnoreCase(key)))
                {
                    change.AddWarning($"The sub-links of '{title}' replace the list '{key}', which may also show elsewhere (a footer column or a " +
                        "menu setting that names it).");
                }
            }
        }
    }
}

public sealed class LinkListRow
{
    public string Name { get; init; }

    public string Language { get; init; }

    public IList<LinkRow> Links { get; init; }

    public static LinkListRow From(MenuLinkList list, IList<MenuLinkList> lists) => new()
    {
        Name = list.Name,
        Language = list.Language,
        Links = LinkListDocument.InOrder(list).Select(x => LinkRow.From(x, LinkListDocument.Find(lists, x.Title, list.Language))).ToList(),
    };
}

public sealed class LinkRow
{
    public string Title { get; init; }

    public string Url { get; init; }

    public IList<LinkRow> Links { get; init; }

    public static LinkRow From(MenuLink link, MenuLinkList subLinks = null) => new()
    {
        Title = link.Title,
        Url = link.Url,
        Links = subLinks == null ? null : LinkListDocument.InOrder(subLinks).Select(x => From(x)).ToList(),
    };
}

public sealed class LinkListInput
{
    [Description("Name of the list, the one a 'menu' setting holds. The same name in another language is the same menu in that language.")]
    public string Name { get; set; }

    [Description("Language of the list, for example 'en-US'. Omit it for the store's default language.")]
    public string Language { get; set; }

    [Description("All links of the list, in order.")]
    public LinkInput[] Links { get; set; }
}

public sealed class LinkInput
{
    [Description("Text of the link.")]
    public string Title { get; set; }

    [Description("Address: a path of the store such as '/catalog', an http or https address, or a mailto: or tel: link.")]
    public string Url { get; set; }

    [Description("Sub-links, one level; they are saved as the list named as this link's title. Omit it to leave that list as it is, pass an empty list to show none.")]
    public LinkInput[] Links { get; set; }
}

public sealed class LinkListsChange : McpChangePreview, IReviewedChange
{
    [JsonPropertyName("expected_versions")]
    public IDictionary<string, string> ExpectedVersions { get; set; }
}
