using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using ModelContextProtocol;
using VirtoCommerce.ContentModule.Core.Model;
using VirtoCommerce.Platform.Core.Common;
using VirtoCommerce.SiteBuilder.Data.Validation;

namespace VirtoCommerce.SiteBuilder.MCP.Services;

/// <summary>The sub-links of a link are another link list, named as the link's title, in the same language.</summary>
public sealed record LinkListDocument(string Name, string Language, IList<LinkInput> Links)
{
    public const int MaxLists = 50;
    public const int MaxLinks = 100;

    // The lengths of the Content module's columns; a list that holds sub-links has the title of a link as its name.
    private const int MaxTitleLength = 1024;
    private const int MaxUrlLength = 2048;

    public string Key => $"{Language}/{Name}";

    public static IList<LinkListDocument> Read(IList<LinkListInput> lists, string defaultLanguage, ICollection<string> languages)
    {
        var documents = lists.SelectMany(x => Read(x, defaultLanguage, languages)).ToList();
        if (documents.Count > MaxLists)
        {
            throw new McpException($"At most {MaxLists} link lists in a call, the sub-links of a link counted as one.");
        }

        var repeated = documents.GroupBy(x => x.Key, StringComparer.OrdinalIgnoreCase).FirstOrDefault(x => x.Count() > 1);

        return repeated == null
            ? documents
            : throw new McpException($"The call sets the list '{repeated.Key}' twice. The sub-links of a link are the list named as the link, so give one of them another name.");
    }

    public MenuLinkList Find(IEnumerable<MenuLinkList> lists) => Find(lists, Name, Language);

    public static MenuLinkList Find(IEnumerable<MenuLinkList> lists, string name, string language) => Named(lists, name, language).FirstOrDefault();

    public IList<MenuLinkList> FindAll(IEnumerable<MenuLinkList> lists) => Named(lists, Name, Language).ToList();

    private static IEnumerable<MenuLinkList> Named(IEnumerable<MenuLinkList> lists, string name, string language) =>
        lists.Where(x => x.Name.EqualsIgnoreCase(name) && x.Language.EqualsIgnoreCase(language));

    public static IEnumerable<MenuLink> InOrder(MenuLinkList list) => (list?.MenuLinks ?? []).OrderByDescending(x => x.Priority);

    public bool Matches(MenuLinkList list) => list == null
        ? Links.Count == 0
        : InOrder(list).Select(x => (x.Title, x.Url)).SequenceEqual(Links.Select(x => (x.Title.Trim(), x.Url.Trim())));

    public static string Describe(MenuLinkList list) =>
        list == null ? null : string.Join(", ", InOrder(list).Select(x => Describe(x.Title, x.Url)));

    public string Describe() => string.Join(", ", Links.Select(x => Describe(x.Title.Trim(), x.Url.Trim())));

    /// <summary>Null for a list the store does not have.</summary>
    public static string GetVersion(MenuLinkList list)
    {
        if (list == null)
        {
            return null;
        }

        var text = new StringBuilder(list.Id);
        // By id: links of the same priority come in any order.
        foreach (var link in (list.MenuLinks ?? []).OrderBy(x => x.Id, StringComparer.Ordinal))
        {
            text.Append(CultureInfo.InvariantCulture, $"\n{link.Id}\t{link.Title}\t{link.Url}\t{link.Priority}\t{link.AssociatedObjectType}\t{link.AssociatedObjectId}");
        }

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())));
    }

    /// <summary>A link that stays keeps its id; what it is associated with belongs to its address.</summary>
    public MenuLinkList Apply(MenuLinkList current, string storeId)
    {
        var list = current;
        if (list == null)
        {
            list = AbstractTypeFactory<MenuLinkList>.TryCreateInstance();
            list.StoreId = storeId;
            list.Name = Name;
            list.Language = Language;
        }

        var unused = InOrder(current).ToList();
        var links = Links.Select(x => (Input: x, Link: Take(unused, link => link.Title.EqualsIgnoreCase(x.Title.Trim())))).ToList();
        list.MenuLinks = links.Select((x, index) => ToLink(
            x.Link ?? Take(unused, link => link.Url == x.Input.Url.Trim()) ?? AbstractTypeFactory<MenuLink>.TryCreateInstance(),
            x.Input,
            links.Count - index)).ToList();

        return list;
    }

    private static MenuLink ToLink(MenuLink link, LinkInput input, int priority)
    {
        var url = input.Url.Trim();
        if (link.Url != url)
        {
            link.AssociatedObjectId = null;
            link.AssociatedObjectName = null;
            link.AssociatedObjectType = null;
        }

        link.Title = input.Title.Trim();
        link.Url = url;
        link.Priority = priority;

        return link;
    }

    private static MenuLink Take(List<MenuLink> links, Predicate<MenuLink> match)
    {
        var link = links.Find(match);
        links.Remove(link);

        return link;
    }

    private static List<LinkListDocument> Read(LinkListInput list, string defaultLanguage, ICollection<string> languages)
    {
        var name = list?.Name?.Trim();
        if (string.IsNullOrEmpty(name) || name.Length > MaxTitleLength)
        {
            throw new McpException($"Every link list needs a name of up to {MaxTitleLength} characters.");
        }

        var language = GetLanguage(list.Language, defaultLanguage, languages);
        if (list.Links is not { Length: > 0 })
        {
            throw new McpException($"'{name}' needs links: they replace the whole list. To delete a list, use Content → Link lists in the back office.");
        }

        var documents = new List<LinkListDocument> { new(name, language, Check(name, list.Links)) };
        foreach (var link in list.Links.Where(x => x.Links != null))
        {
            if (link.Links.Any(x => x?.Links != null))
            {
                throw new McpException($"The sub-links of '{link.Title}' have sub-links: the storefront shows one level of them.");
            }

            documents.Add(new LinkListDocument(link.Title.Trim(), language, Check(link.Title, link.Links)));
        }

        return documents;
    }

    // The store's language as the store spells it; a list without one is in the store's default language.
    private static string GetLanguage(string language, string defaultLanguage, ICollection<string> languages)
    {
        var wanted = string.IsNullOrWhiteSpace(language) ? defaultLanguage : language.Trim();

        return languages.FirstOrDefault(x => x.EqualsIgnoreCase(wanted))
            ?? throw new McpException($"The store has no language '{wanted}'. Its languages: {string.Join(", ", languages)}.");
    }

    private static LinkInput[] Check(string list, LinkInput[] links)
    {
        if (links.Length > MaxLinks)
        {
            throw new McpException($"'{list}' has {links.Length} links, and a list takes at most {MaxLinks}.");
        }

        foreach (var link in links)
        {
            if (string.IsNullOrWhiteSpace(link?.Title) || link.Title.Length > MaxTitleLength)
            {
                throw new McpException($"Every link of '{list}' needs a title of up to {MaxTitleLength} characters.");
            }

            if (string.IsNullOrWhiteSpace(link.Url) || link.Url.Length > MaxUrlLength)
            {
                throw new McpException($"The link '{link.Title}' of '{list}' needs a url of up to {MaxUrlLength} characters, for example '/catalog' or 'https://example.com'.");
            }

            if (ContentUrlScheme.GetSchemes(link.Url).FirstOrDefault(x => ContentUrlScheme.RunsScript(x) || x == ContentUrlScheme.Data) is { } scheme)
            {
                throw new McpException($"The link '{link.Title}' of '{list}' has a {scheme}: url, which a storefront does not open.");
            }
        }

        return links;
    }

    private static string Describe(string title, string url) => $"{title} ({url})";
}
