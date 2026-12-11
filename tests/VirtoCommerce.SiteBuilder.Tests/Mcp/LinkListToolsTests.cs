using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using VirtoCommerce.MCP.Core.Models;
using VirtoCommerce.MCP.Testing;
using VirtoCommerce.SiteBuilder.MCP.Tools;
using Xunit;
using static VirtoCommerce.SiteBuilder.Tests.Mcp.McpTestContext;
using Permissions = VirtoCommerce.SiteBuilder.Core.ModuleConstants.Security.Permissions;

namespace VirtoCommerce.SiteBuilder.Tests.Mcp;

public sealed class LinkListToolsTests : IAsyncDisposable
{
    private const string Search = "search_link_lists";
    private const string Change = "change_link_lists";

    private readonly McpTestContext _context = new();

    public ValueTask DisposeAsync() => _context.DisposeAsync();

    private static McpTestUser MenuEditor() =>
        McpTestUser.Create("menu-editor").WithPermissions(Permissions.Read, ContentRead, ContentUpdate);

    private static object Link(string title, string url, params object[] links) =>
        links.Length == 0 ? new { title, url } : new { title, url, links };

    private static Dictionary<string, object> Call(params object[] lists) => new() { ["store_id"] = StoreA, ["link_lists"] = lists };

    private async Task<LinkListsChange> DryRunAsync(Dictionary<string, object> call) =>
        (await _context.CallAsync(MenuEditor(), Change, new Dictionary<string, object>(call) { ["dryRun"] = true })).EnsureSucceeded().Read<LinkListsChange>();

    private async Task<McpToolCallResult> ApproveAsync(Dictionary<string, object> call, IDictionary<string, string> versions) =>
        await _context.CallAsync(MenuEditor(), Change, new Dictionary<string, object>(call) { ["expected_versions"] = versions }, Approved);

    private async Task<LinkListsChange> ChangeAsync(Dictionary<string, object> call) =>
        (await ApproveAsync(call, (await DryRunAsync(call)).ExpectedVersions)).EnsureSucceeded().Read<LinkListsChange>();

    private IEnumerable<string> LinksOf(string name, string language = "en-US") =>
        _context.LinkLists.Get(StoreA, name, language)?.MenuLinks.OrderByDescending(x => x.Priority).Select(x => $"{x.Title} {x.Url}");

    [Fact]
    public void TheTools_NeedTheContentPermissions_AsWellAsBuilderRead()
    {
        Assert.Empty(_context.Harness.GetVisibleToolNames(Reader()).Intersect([Search, Change]));
        Assert.Equal([Search], _context.Harness.GetVisibleToolNames(McpTestUser.Create("reader").WithPermissions(Permissions.Read, ContentRead)).Intersect([Search, Change]));
        Assert.Contains(Change, _context.Harness.GetVisibleToolNames(MenuEditor()));
    }

    [Fact]
    public async Task Search_ListsTheLinksInOrder_WithTheSubLinksOfTheListNamedAsTheLink()
    {
        _context.LinkLists.Seed(StoreA, "Main menu", "en-US", ("Caps", "/caps"), ("Plugs", "/plugs"));
        _context.LinkLists.Seed(StoreA, "caps", "en-US", ("Round", "/caps/round"));
        _context.LinkLists.Seed(StoreB, "Main menu", "en-US", ("Other", "/other"));

        var page = (await _context.CallAsync(MenuEditor(), Search, new { store_id = StoreA, keyword = "main" })).EnsureSucceeded().Read<McpPage<LinkListRow>>();

        var list = Assert.Single(page.Items);
        Assert.Equal("Main menu", list.Name);
        Assert.Equal(["Caps", "Plugs"], list.Links.Select(x => x.Title));
        Assert.Equal(["/caps/round"], list.Links[0].Links.Select(x => x.Url));
        Assert.Null(list.Links[1].Links);
    }

    [Fact]
    public async Task Search_OfAStoreOutsideTheUsersScope_IsForbidden()
    {
        var user = StoreAReader().WithPermissions(ContentRead);

        Assert.Equal(McpToolCallOutcome.Forbidden, (await _context.CallAsync(user, Search, new { store_id = StoreB })).Outcome);
    }

    [Fact]
    public async Task TheDryRun_ShowsTheChange_AndSavesNothing()
    {
        _context.LinkLists.Seed(StoreA, "Main menu", "en-US", ("Caps", "/caps"));

        var change = await DryRunAsync(Call(new { name = "Main menu", links = new[] { Link("Caps", "/new-caps"), Link("Plugs", "/plugs") } }));

        Assert.True(change.DryRun);
        Assert.Equal(0, _context.LinkLists.Saves);
        Assert.Equal(["en-US/Main menu"], change.ExpectedVersions.Keys);
        var field = Assert.Single(change.Changes);
        Assert.Equal("en-US/Main menu", field.Field);
        Assert.Equal("Caps (/caps)", field.From?.ToString());
        Assert.Equal("Caps (/new-caps), Plugs (/plugs)", field.To?.ToString());
        Assert.Contains(change.Warnings, x => x.Contains("no draft", StringComparison.Ordinal));
    }

    [Fact]
    public async Task OneCall_SavesTheMenu_ItsSubLinksAndTheFooter_AtOnce()
    {
        await ChangeAsync(Call(
            new { name = "Main menu", links = new[] { Link("Caps", "/caps", Link("Round", "/caps/round"), Link("Square", "/caps/square")), Link("Plugs", "/plugs") } },
            new { name = "Footer", links = new[] { Link("About", "/about") } }));

        Assert.Equal(1, _context.LinkLists.Saves);
        Assert.Equal(["Caps /caps", "Plugs /plugs"], LinksOf("Main menu"));
        Assert.Equal(["Round /caps/round", "Square /caps/square"], LinksOf("Caps"));
        Assert.Equal(["About /about"], LinksOf("Footer"));
    }

    [Fact]
    public async Task SubLinks_LeftOut_Stay_AndAnEmptyList_ClearsThem()
    {
        _context.LinkLists.Seed(StoreA, "Main menu", "en-US", ("Caps", "/caps"));
        _context.LinkLists.Seed(StoreA, "Caps", "en-US", ("Round", "/caps/round"));

        await ChangeAsync(Call(new { name = "Main menu", links = new[] { Link("Caps", "/new") } }));
        Assert.Equal(["Round /caps/round"], LinksOf("Caps"));

        await ChangeAsync(Call(new { name = "Main menu", links = new object[] { new { title = "Caps", url = "/new", links = Array.Empty<object>() } } }));
        Assert.Empty(LinksOf("Caps"));
    }

    [Fact]
    public async Task ALanguageOfTheStore_GetsAListOfItsOwn()
    {
        (await _context.Stores.GetAsync([StoreA], clone: false))[0].Languages.Add("de-DE");

        await ChangeAsync(Call(
            new { name = "Main menu", links = new[] { Link("Caps", "/caps") } },
            new { name = "Main menu", language = "de-de", links = new[] { Link("Kappen", "/caps") } }));

        Assert.Equal(["Caps /caps"], LinksOf("Main menu"));
        Assert.Equal(["Kappen /caps"], LinksOf("Main menu", "de-DE"));
    }

    [Fact]
    public async Task ALinkThatStays_KeepsItsId_AndItsAssociation_UntilItsAddressChanges()
    {
        var list = _context.LinkLists.Seed(StoreA, "Main menu", "en-US", ("Caps", "/caps"), ("Plugs", "/plugs"));
        foreach (var link in list.MenuLinks)
        {
            link.AssociatedObjectType = "category";
            link.AssociatedObjectId = "c1";
        }

        await ChangeAsync(Call(new { name = "main MENU", links = new[] { Link("Plugs", "/new"), Link("Caps", "/caps") } }));

        var links = _context.LinkLists.Get(StoreA, "Main menu", "en-US").MenuLinks.ToDictionary(x => x.Title);
        Assert.Equal(["Plugs /new", "Caps /caps"], LinksOf("Main menu"));
        Assert.Equal(("Main menu-en-US-0", "c1"), (links["Caps"].Id, links["Caps"].AssociatedObjectId));
        Assert.Equal(("Main menu-en-US-1", null), (links["Plugs"].Id, links["Plugs"].AssociatedObjectId));
    }

    [Fact]
    public async Task ACallWithoutTheReviewedVersions_OrWithOldOnes_IsRefused()
    {
        _context.LinkLists.Seed(StoreA, "Main menu", "en-US", ("Caps", "/caps"));
        var call = Call(new { name = "Main menu", links = new[] { Link("Plugs", "/plugs") } });
        var versions = (await DryRunAsync(call)).ExpectedVersions;

        Assert.Equal(McpToolCallOutcome.Failed, (await _context.CallAsync(MenuEditor(), Change, call)).Outcome);

        _context.LinkLists.Saved[0].MenuLinks.First().Url = "/changed";
        var stale = await ApproveAsync(call, versions);

        Assert.Equal(McpToolCallOutcome.Failed, stale.Outcome);
        Assert.Equal(0, _context.LinkLists.Saves);
    }

    [Fact]
    public async Task TwoApprovedCallsAtOnce_OfOneReview_SaveOnce()
    {
        _context.LinkLists.Seed(StoreA, "Main menu", "en-US", ("Caps", "/caps"));
        var call = Call(new { name = "Main menu", links = new[] { Link("Plugs", "/plugs") } });
        var versions = (await DryRunAsync(call)).ExpectedVersions;
        var other = Call(new { name = "Main menu", links = new[] { Link("Hats", "/hats") } });
        _context.LinkLists.ConcurrentSearches = 2;

        var results = await Task.WhenAll(ApproveAsync(call, versions), ApproveAsync(other, versions));

        Assert.Single(results, x => x.Outcome == McpToolCallOutcome.Succeeded);
        Assert.Single(results, x => x.Outcome == McpToolCallOutcome.Failed);
        Assert.Equal(1, _context.LinkLists.Saves);
    }

    [Fact]
    public async Task AReviewedCall_WaitsForApproval()
    {
        var call = Call(new { name = "Main menu", links = new[] { Link("Plugs", "/plugs") } });
        call["expected_versions"] = (await DryRunAsync(call)).ExpectedVersions;

        var result = await _context.CallAsync(MenuEditor(), Change, call);

        Assert.Equal(0, _context.LinkLists.Saves);
        Assert.Equal(McpToolCallOutcome.PendingApproval, result.Outcome);
    }

    [Fact]
    public async Task ACallThatChangesNothing_SavesNothing()
    {
        _context.LinkLists.Seed(StoreA, "Main menu", "en-US", ("Caps", "/caps"));

        var change = await ChangeAsync(Call(new { name = "Main menu", links = new[] { Link("Caps", "/caps") } }));

        Assert.Equal(0, _context.LinkLists.Saves);
        Assert.False(change.DryRun);
        Assert.Contains(change.Warnings, x => x.Contains("changes nothing", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ALinkNamedAsAnotherList_IsWarnedOf_AsTheListBecomesItsSubLinks()
    {
        _context.LinkLists.Seed(StoreA, "Products", "en-US", ("Caps", "/caps"));

        var change = await DryRunAsync(Call(new { name = "Main menu", links = new[] { Link("Products", "/products") } }));

        Assert.Contains(change.Warnings, x => x.Contains("'Products'", StringComparison.Ordinal) && x.Contains("sub-links", StringComparison.Ordinal));
    }

    [Fact]
    public async Task SubLinksThatReplaceAnExistingList_AreWarnedOf()
    {
        _context.LinkLists.Seed(StoreA, "Support", "en-US", ("Contact", "/contact"));

        var change = await DryRunAsync(Call(new { name = "Main menu", links = new[] { Link("Support", "/support", Link("FAQ", "/faq")) } }));

        Assert.Contains(change.Warnings, x => x.StartsWith("The sub-links of 'Support' replace the list 'en-US/Support'", StringComparison.Ordinal));
    }

    [Fact]
    public async Task SubLinksThatKeepAnExistingList_AreNotWarnedOf()
    {
        _context.LinkLists.Seed(StoreA, "Support", "en-US", ("FAQ", "/faq"));

        var change = await DryRunAsync(Call(new { name = "Main menu", links = new[] { Link("Support", "/support", Link("FAQ", "/faq")) } }));

        Assert.DoesNotContain(change.Warnings, x => x.StartsWith("The sub-links of", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AListWhoseNameAndLanguageTwoListsHave_IsRefused_AndNothingIsSaved()
    {
        var first = _context.LinkLists.Seed(StoreA, "Main menu", "en-US", ("Caps", "/caps"));
        var second = _context.LinkLists.Seed(StoreA, "main menu", "en-US", ("Plugs", "/plugs"));

        var result = await _context.CallAsync(MenuEditor(), Change,
            new Dictionary<string, object>(Call(new { name = "Main menu", links = new[] { Link("Caps", "/new") } })) { ["dryRun"] = true });

        Assert.Equal(McpToolCallOutcome.Failed, result.Outcome);
        Assert.Contains($"2 link lists 'en-US/Main menu' ({first.Id}, {second.Id})", result.Error, StringComparison.Ordinal);
        Assert.Equal(0, _context.LinkLists.Saves);
    }

    public static TheoryData<object, string> Refused => new()
    {
        { new { name = "", links = new[] { Link("A", "/a") } }, "name" },
        { new { name = "Main menu" }, "links" },
        { new { name = "Main menu", links = Array.Empty<object>() }, "links" },
        { new { name = "Main menu", links = new[] { Link("", "/a") } }, "title" },
        { new { name = "Main menu", links = new[] { Link("A", "") } }, "url" },
        { new { name = "Main menu", links = new[] { Link("A", "javascript:alert(1)") } }, "javascript:" },
        { new { name = "Main menu", links = new[] { Link("A", "data:text/html,x") } }, "data:" },
        { new { name = "Main menu", language = "fr-FR", links = new[] { Link("A", "/a") } }, "fr-FR" },
        { new { name = "Main menu", links = new[] { Link("A", "/a", Link("B", "/b", Link("C", "/c"))) } }, "one level" },
        { new { name = "Main menu", links = new[] { Link("Main menu", "/a", Link("B", "/b")) } }, "twice" },
        { new { name = "Main menu", links = Enumerable.Range(1, 101).Select(x => Link($"L{x}", "/a")).ToArray() }, "100" },
    };

    [Theory]
    [MemberData(nameof(Refused), DisableDiscoveryEnumeration = true)]
    public async Task AnInvalidList_IsRefused_WithTheReason(object list, string reason)
    {
        var result = await _context.CallAsync(MenuEditor(), Change, new Dictionary<string, object>(Call(list)) { ["dryRun"] = true });

        Assert.Equal(McpToolCallOutcome.Failed, result.Outcome);
        Assert.Contains(reason, result.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Change_InAStoreOutsideTheUsersScope_IsForbidden()
    {
        var user = StoreAReader().WithPermissions(ContentUpdate);
        var call = new { store_id = StoreB, link_lists = new[] { new { name = "Main menu", links = new[] { Link("A", "/a") } } }, dryRun = true };

        Assert.Equal(McpToolCallOutcome.Forbidden, (await _context.CallAsync(user, Change, call)).Outcome);
    }
}
