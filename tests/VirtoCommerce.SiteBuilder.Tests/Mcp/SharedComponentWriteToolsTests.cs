using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Moq;
using VirtoCommerce.MCP.Testing;
using VirtoCommerce.SiteBuilder.Core.Models;
using VirtoCommerce.SiteBuilder.MCP.Tools;
using Xunit;
using static VirtoCommerce.SiteBuilder.Tests.Mcp.McpTestContext;
using Permissions = VirtoCommerce.SiteBuilder.Core.ModuleConstants.Security.Permissions;

namespace VirtoCommerce.SiteBuilder.Tests.Mcp;

public sealed class SharedComponentWriteToolsTests : IAsyncDisposable
{
    private const string Content = """{ "settings": {}, "content": [ { "id": "bar", "type": "announcement-bar", "text": "Free shipping" } ] }""";

    private readonly McpTestContext _context = new();
    private readonly List<SiteBuilderSharedComponent> _components = [Component("sc-a", StoreA), Component("sc-b", StoreB)];
    private readonly Dictionary<string, string> _contents = new() { ["sc-a"] = Content, ["sc-b"] = Content };
    private readonly List<string> _renamed = [];
    private readonly PublishedRenameContentPreservationTests.FakeGroupedPageService _pages;
    private SiteBuilderSharedComponent _created;
    private Action _beforeSave;

    public SharedComponentWriteToolsTests()
    {
        _pages = _context.UsePageStore();
        _context.SeedPage("home", StoreA, published: true, draft: false);
        _context.SeedPage("promo", StoreA, published: false, draft: true);

        _context.SharedComponents
            .Setup(x => x.GetAsync(It.IsAny<IList<string>>(), It.IsAny<string>(), It.IsAny<bool>()))
            .ReturnsAsync((IList<string> ids, string _, bool _) => _components.Where(x => ids.Contains(x.Id)).Select(Copy).ToList());
        _context.SharedComponents
            .Setup(x => x.SaveWithContentAsync(It.IsAny<SiteBuilderSharedComponent>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Callback((SiteBuilderSharedComponent component, string content, CancellationToken _) =>
            {
                component.Id = "sc-new";
                _created = component;
                _contents[component.Id] = content;
            })
            .Returns(Task.CompletedTask);
        _context.SharedComponents
            .Setup(x => x.UpdateMetadataAsync(It.IsAny<SiteBuilderSharedComponent>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((SiteBuilderSharedComponent component, CancellationToken _) =>
            {
                _renamed.Add(component.Name);
                return component;
            });
        _context.SharedComponentContents
            .Setup(x => x.TryLoadContentAsync(It.IsAny<SiteBuilderSharedComponent>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((SiteBuilderSharedComponent component, CancellationToken _) => _contents.GetValueOrDefault(component.Id));
        _context.SharedComponentContents
            .Setup(x => x.TrySaveContentAsync(It.IsAny<SiteBuilderSharedComponent>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((SiteBuilderSharedComponent component, string content, string expectedVersion, CancellationToken _) =>
            {
                _beforeSave?.Invoke();
                if (expectedVersion != null && expectedVersion != SiteBuilderContentVersion.CreateForFileContent(_contents.GetValueOrDefault(component.Id)))
                {
                    throw new SiteBuilderContentConflictException();
                }

                _contents[component.Id] = content;
                return true;
            });
        _context.SharedComponentUsages
            .Setup(x => x.GetUsageAsync(It.IsAny<IEnumerable<string>>(), It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((IEnumerable<string> ids, string _, bool _, CancellationToken _) => ids.Select(id => new SiteBuilderSharedComponentUsage
            {
                SharedComponentId = id,
                UsageCount = 2,
                Pages =
                [
                    new SiteBuilderSharedComponentUsagePage { Id = "home", Name = "Home", Status = "Published" },
                    new SiteBuilderSharedComponentUsagePage { Id = "sale", Name = "Sale", Status = "Draft" },
                ],
            }).ToList());
    }

    public ValueTask DisposeAsync() => _context.DisposeAsync();

    private static McpTestUser Creator() =>
        McpTestUser.Create("creator").WithPermissions(Permissions.Read, Permissions.SharedComponentsRead, Permissions.SharedComponentsCreate);

    private static McpTestUser Reviser() =>
        McpTestUser.Create("reviser").WithPermissions(Permissions.Read, Permissions.SharedComponentsRead, Permissions.SharedComponentsUpdate);

    private static McpTestUser StoreAReviser() =>
        McpTestUser.Create("store-a-reviser")
            .WithScopedPermission(Permissions.Read, StoreScope, StoreA)
            .WithScopedPermission(Permissions.SharedComponentsRead, StoreScope, StoreA)
            .WithPermissions(Permissions.SharedComponentsUpdate, Permissions.SharedComponentsCreate);

    [Fact]
    public void EachWrite_NeedsItsOwnPermission_AndSharedComponentsRead()
    {
        var reader = McpTestUser.Create("components").WithPermissions(Permissions.Read, Permissions.SharedComponentsRead);
        var withoutRead = McpTestUser.Create("no-read").WithPermissions(Permissions.Read, Permissions.SharedComponentsCreate, Permissions.SharedComponentsUpdate);
        string[] writes = ["create_shared_component", "change_shared_component"];

        Assert.Equal(["create_shared_component"], _context.Harness.GetVisibleToolNames(Creator()).Intersect(writes));
        Assert.Equal(["change_shared_component"], _context.Harness.GetVisibleToolNames(Reviser()).Intersect(writes));
        Assert.Empty(_context.Harness.GetVisibleToolNames(reader).Intersect(writes));
        Assert.Empty(_context.Harness.GetVisibleToolNames(withoutRead).Intersect(writes));
    }

    [Fact]
    public async Task ACreate_RunsAtOnce_FromSectionsAndCopiedOnes()
    {
        var result = await _context.CallAsync(Creator(), "create_shared_component", new
        {
            store_id = StoreA,
            name = "Spring banner",
            source_page_id = "home",
            sections = new[] { new { type = "text", settings = new { text = "Hello" } } },
        });

        var change = result.EnsureSucceeded().Read<SharedComponentChange>();
        Assert.Equal(McpToolCallOutcome.Succeeded, result.Outcome);
        Assert.Equal("sc-new", change.SharedComponentId);
        Assert.Equal(["hero-banner", "text"], change.Sections.Select(x => x.Type));
        Assert.Equal("Spring banner", _created.Name);
        Assert.Contains("Hello", _contents["sc-new"], StringComparison.Ordinal);
    }

    [Fact]
    public async Task ACreateDryRun_CreatesNothing()
    {
        var change = (await _context.CallAsync(Creator(), "create_shared_component",
            new { store_id = StoreA, name = "Banner", sections = new[] { new { type = "text" } }, dryRun = true })).EnsureSucceeded().Read<SharedComponentChange>();

        Assert.True(change.DryRun);
        Assert.Contains(change.Changes, x => x.Field == "name" && x.To?.ToString() == "Banner");
        Assert.Null(_created);
    }

    [Fact]
    public async Task ACreateWithSections_OnAStoreWhoseStorefrontSentNoSchemaCatalog_WarnsThatTheyStartWithoutTheirDefaults()
    {
        var change = (await _context.CallAsync(Creator(), "create_shared_component",
            new { store_id = StoreA, name = "Banner", sections = new[] { new { type = "faq" } }, dryRun = true })).EnsureSucceeded().Read<SharedComponentChange>();

        Assert.Contains(change.Warnings, x => x.StartsWith($"The storefront of store '{StoreA}' has not sent its schema catalog", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ACreateWithMoreThanAHundredSections_IsRefused()
    {
        var sections = Enumerable.Range(0, 101).Select(_ => new { type = "text" }).ToArray();

        var result = await _context.CallAsync(Creator(), "create_shared_component", new { store_id = StoreA, name = "Banner", sections, dryRun = true });

        Assert.Equal(McpToolCallOutcome.Failed, result.Outcome);
        Assert.Contains("at most 100", result.Error, StringComparison.Ordinal);
        Assert.Null(_created);
    }

    [Fact]
    public async Task ACreateWithATextPerLanguage_IsRefused_AsTheComponentShowsOneText()
    {
        var result = await _context.CallAsync(Creator(), "create_shared_component", new
        {
            store_id = StoreA,
            name = "Why us",
            sections = new[] { new { type = "features", settings = new { title = new Dictionary<string, string> { ["en-US"] = "Why us", ["de-DE"] = "Warum wir" } } } },
            dryRun = true,
        });

        Assert.Equal(McpToolCallOutcome.Failed, result.Outcome);
        Assert.Contains("'title' takes one text", result.Error, StringComparison.Ordinal);
        Assert.Null(_created);
    }

    [Fact]
    public async Task ACreateInAnotherStore_IsForbidden()
    {
        var result = await _context.CallAsync(StoreAReviser(), "create_shared_component", new { store_id = StoreB, name = "Banner", sections = new[] { new { type = "text" } } });

        Assert.Equal(McpToolCallOutcome.Forbidden, result.Outcome);
        Assert.Null(_created);
    }

    [Fact]
    public async Task AContentChange_WaitsForApproval_AndListsThePagesItReaches()
    {
        var result = await _context.CallAsync(Reviser(), "change_shared_component", await ReviewAsync(Revise(SetText("Free returns"))));

        var change = result.Read<SharedComponentChange>();
        Assert.Equal(McpToolCallOutcome.PendingApproval, result.Outcome);
        Assert.True(change.AffectsPublished);
        Assert.Equal(["home", "sale"], change.PlacedOnPages);
        Assert.Contains(change.Changes, x => x.Field == "section announcement-bar 'bar': text" && x.To?.ToString() == "Free returns");
        Assert.Equal(Content, _contents["sc-a"]);
    }

    [Fact]
    public async Task AContentChangeWithoutTheReviewedVersions_IsRefused_AndNeverWaitsForApproval()
    {
        var result = await _context.CallAsync(Reviser(), "change_shared_component", Revise(SetText("Free returns")));

        Assert.Equal(McpToolCallOutcome.Failed, result.Outcome);
        Assert.Contains("expected_versions", result.Error, StringComparison.Ordinal);
        Assert.Equal(Content, _contents["sc-a"]);
    }

    [Fact]
    public async Task AnApprovedContentChange_SavesTheContent()
    {
        var change = (await _context.CallAsync(Reviser(), "change_shared_component", await ReviewAsync(Revise(SetText("Free returns"))), Approved))
            .EnsureSucceeded().Read<SharedComponentChange>();

        Assert.False(change.DryRun);
        Assert.Contains("Free returns", _contents["sc-a"], StringComparison.Ordinal);
    }

    [Fact]
    public async Task ASectionAdded_KeepsTheTextOfTheStoresDefaultLanguage()
    {
        await _context.SeedGreetingAsync(StoreA, storeLanguage: "de-DE");

        (await _context.CallAsync(Reviser(), "change_shared_component", await ReviewAsync(Revise(new { op = "add_section", type = "greeting" })), Approved))
            .EnsureSucceeded();

        Assert.Equal("Hallo", JsonNode.Parse(_contents["sc-a"])["content"][1]["title"].GetValue<string>());
    }

    [Fact]
    public async Task ADryRunThatAddsASection_PinsTheSchemasAndTheLanguageItIsMadeFrom()
    {
        await _context.SeedGreetingAsync(StoreA, storeLanguage: "de-DE");

        var versions = (IDictionary<string, string>)(await ReviewAsync(Revise(new { op = "add_section", type = "greeting" })))["expected_versions"];

        Assert.Equal(["schemas", "shared_component:sc-a", "store_language"], versions.Keys.Order(StringComparer.Ordinal));
        Assert.Equal("de-DE", versions["store_language"]);
    }

    [Fact]
    public async Task ADryRunThatAddsASection_OnAStoreWithNoSchemaCatalog_PinsNoSchemas()
    {
        var versions = (IDictionary<string, string>)(await ReviewAsync(Revise(new { op = "add_section", type = "faq" })))["expected_versions"];

        Assert.Equal(["shared_component:sc-a"], versions.Keys);
    }

    [Fact]
    public async Task AnApprovedAdd_AfterTheSchemasChanged_IsRefused_AndSavesNothing()
    {
        await _context.SeedGreetingAsync(StoreA, storeLanguage: "de-DE");
        var call = await ReviewAsync(Revise(new { op = "add_section", type = "greeting" }));
        await _context.SaveCatalogAsync(StoreA, """
            { "sections": { "greeting": { "settings": [ { "id": "title", "type": "string", "translatable": true, "default": { "en-US": "Hi", "de-DE": "Servus" } } ] } } }
            """);

        var result = await _context.CallAsync(Reviser(), "change_shared_component", call, Approved);

        Assert.Equal(McpToolCallOutcome.Failed, result.Outcome);
        Assert.Contains("changed since the dry run", result.Error, StringComparison.Ordinal);
        Assert.Equal(Content, _contents["sc-a"]);
    }

    [Fact]
    public async Task AnApprovedAdd_AfterTheStoresDefaultLanguageChanged_IsRefused_AndSavesNothing()
    {
        await _context.SeedGreetingAsync(StoreA, storeLanguage: "de-DE");
        var call = await ReviewAsync(Revise(new { op = "add_section", type = "greeting" }));
        (await _context.Stores.GetAsync([StoreA])).Single().DefaultLanguage = "en-US";

        var result = await _context.CallAsync(Reviser(), "change_shared_component", call, Approved);

        Assert.Equal(McpToolCallOutcome.Failed, result.Outcome);
        Assert.Contains("changed since the dry run", result.Error, StringComparison.Ordinal);
        Assert.Equal(Content, _contents["sc-a"]);
    }

    [Fact]
    public async Task AnAddWithNoTextPerLanguage_PinsNoLanguage_SoItsApprovalOutlivesALanguageChange()
    {
        await _context.SeedGreetingAsync(StoreA, storeLanguage: "de-DE");
        await _context.SaveCatalogAsync(StoreA, """{ "sections": { "plain": { "settings": [ { "id": "title", "type": "string", "default": "Hi" } ] } } }""");
        var call = await ReviewAsync(Revise(new { op = "add_section", type = "plain" }));
        (await _context.Stores.GetAsync([StoreA])).Single().DefaultLanguage = "en-US";

        var result = await _context.CallAsync(Reviser(), "change_shared_component", call, Approved);

        Assert.DoesNotContain("store_language", ((IDictionary<string, string>)call["expected_versions"]).Keys);
        result.EnsureSucceeded();
        Assert.Equal("Hi", JsonNode.Parse(_contents["sc-a"])["content"][1]["title"].GetValue<string>());
    }

    [Fact]
    public async Task AnApprovedAdd_AfterACustomSectionTypeItDoesNotAddChanged_IsSaved()
    {
        await _context.SeedThemeAsync(StoreA);
        _context.SeedThemeFile(StoreA, "custom-sections/custom-stats.json", StatsSectionType);
        _context.SeedThemeFile(StoreA, "custom-sections/custom-quotes.json", StatsSectionType);
        var call = await ReviewAsync(Revise(new { op = "add_section", type = "custom-stats" }));
        _context.SeedThemeFile(StoreA, "custom-sections/custom-quotes.json",
            StatsSectionType.Replace("\"translatable\": true", "\"translatable\": true, \"default\": \"Our quotes\"", StringComparison.Ordinal));

        (await _context.CallAsync(Reviser(), "change_shared_component", call, Approved)).EnsureSucceeded();

        Assert.Equal("custom-stats", JsonNode.Parse(_contents["sc-a"])["content"][1]["type"].GetValue<string>());
    }

    [Fact]
    public async Task AnApprovedAdd_AfterACustomSectionTypeItAddsChanged_IsRefused_AndSavesNothing()
    {
        await _context.SeedThemeAsync(StoreA);
        _context.SeedThemeFile(StoreA, "custom-sections/custom-stats.json", StatsSectionType);
        var call = await ReviewAsync(Revise(new { op = "add_section", type = "custom-stats" }));
        _context.SeedThemeFile(StoreA, "custom-sections/custom-stats.json",
            StatsSectionType.Replace("\"translatable\": true", "\"translatable\": true, \"default\": \"Our year\"", StringComparison.Ordinal));

        var result = await _context.CallAsync(Reviser(), "change_shared_component", call, Approved);

        Assert.Equal(McpToolCallOutcome.Failed, result.Outcome);
        Assert.Contains("changed since the dry run", result.Error, StringComparison.Ordinal);
        Assert.Equal(Content, _contents["sc-a"]);
    }

    [Fact]
    public async Task AContentChangeThatAddsASection_OnAStoreWhoseStorefrontSentNoSchemaCatalog_WarnsThatItStartsWithoutItsDefaults()
    {
        var change = (await _context.CallAsync(Reviser(), "change_shared_component",
            new { shared_component_id = "sc-a", operations = new[] { new { op = "add_section", type = "faq" } }, dryRun = true })).EnsureSucceeded().Read<SharedComponentChange>();

        Assert.Contains(change.Warnings, x => x.StartsWith($"The storefront of store '{StoreA}' has not sent its schema catalog", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AContentChangeThatAddsASection_OnAStoreWithASchemaCatalog_HasNoSchemaCatalogWarning()
    {
        await _context.SeedThemeAsync(StoreA);

        var change = (await _context.CallAsync(Reviser(), "change_shared_component",
            new { shared_component_id = "sc-a", operations = new[] { new { op = "add_section", type = "text" } }, dryRun = true })).EnsureSucceeded().Read<SharedComponentChange>();

        Assert.DoesNotContain(change.Warnings, x => x.Contains("schema catalog", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ADryRunWithCopiedSections_PinsTheComponentAndEveryPageCopiedFrom()
    {
        var call = await ReviewAsync(Revise(CopyFrom("promo")));

        var versions = (IDictionary<string, string>)call["expected_versions"];
        Assert.Equal(["page:promo", "shared_component:sc-a"], versions.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(await _context.DraftVersionAsync("promo"), versions["page:promo"]);
    }

    [Fact]
    public async Task AnApprovedCopy_OfAPageChangedSinceTheReview_IsRefused_AndSavesNothing()
    {
        var call = await ReviewAsync(Revise(CopyFrom("promo")));
        _pages.SeedContent("promo-draft", SampleContent.Replace("Spring", "Autumn", StringComparison.Ordinal));

        var result = await _context.CallAsync(Reviser(), "change_shared_component", call, Approved);

        Assert.Equal(McpToolCallOutcome.Failed, result.Outcome);
        Assert.Contains("changed since the dry run", result.Error, StringComparison.Ordinal);
        Assert.Equal(Content, _contents["sc-a"]);
    }

    [Fact]
    public async Task AnApprovedChange_OfAComponentChangedSinceTheReview_IsRefused()
    {
        var call = await ReviewAsync(Revise(CopyFrom("promo")));
        _contents["sc-a"] = Content.Replace("Free shipping", "Gift wrap", StringComparison.Ordinal);

        var result = await _context.CallAsync(Reviser(), "change_shared_component", call, Approved);

        Assert.Equal(McpToolCallOutcome.Failed, result.Outcome);
        Assert.Contains("changed since the dry run", result.Error, StringComparison.Ordinal);
        Assert.Contains("Gift wrap", _contents["sc-a"], StringComparison.Ordinal);
    }

    [Fact]
    public async Task AComponentSavedRightBeforeTheWrite_IsNotOverwritten()
    {
        var call = await ReviewAsync(Revise(CopyFrom("promo")));
        _beforeSave = () => _contents["sc-a"] = Content.Replace("Free shipping", "Gift wrap", StringComparison.Ordinal);

        var result = await _context.CallAsync(Reviser(), "change_shared_component", call, Approved);

        Assert.Equal(McpToolCallOutcome.Failed, result.Outcome);
        Assert.Contains("changed since the dry run", result.Error, StringComparison.Ordinal);
        Assert.Contains("Gift wrap", _contents["sc-a"], StringComparison.Ordinal);
    }

    [Fact]
    public async Task ARename_RunsAtOnce_WithoutApproval()
    {
        var result = await _context.CallAsync(Reviser(), "change_shared_component", new { shared_component_id = "sc-a", name = "Top bar" });

        var change = result.EnsureSucceeded().Read<SharedComponentChange>();
        Assert.False(change.DryRun);
        Assert.Contains(change.Changes, x => x.Field == "name" && x.From?.ToString() == "Component sc-a" && x.To?.ToString() == "Top bar");
        Assert.Equal(["Top bar"], _renamed);
        Assert.Equal(Content, _contents["sc-a"]);
    }

    [Fact]
    public async Task ARenameWithAContentChange_WaitsForApproval_AndRenamesNothing()
    {
        var arguments = Revise(SetText("Free returns"));
        arguments["name"] = "Top bar";
        var result = await _context.CallAsync(Reviser(), "change_shared_component", await ReviewAsync(arguments));

        Assert.Equal(McpToolCallOutcome.PendingApproval, result.Outcome);
        Assert.Empty(_renamed);
    }

    [Fact]
    public async Task AComponentOfAnotherStore_IsForbidden()
    {
        var result = await _context.CallAsync(StoreAReviser(), "change_shared_component", new { shared_component_id = "sc-b", name = "Top bar" });

        Assert.Equal(McpToolCallOutcome.Forbidden, result.Outcome);
        Assert.Empty(_renamed);
    }

    [Fact]
    public async Task AnAddToAComponent_NeedsBuilderReadInItsStore_WhileARenameDoesNot()
    {
        var reviser = McpTestUser.Create("store-b-reviser")
            .WithScopedPermission(Permissions.Read, StoreScope, StoreA)
            .WithScopedPermission(Permissions.SharedComponentsRead, StoreScope, StoreB)
            .WithPermissions(Permissions.SharedComponentsUpdate);

        var add = await _context.CallAsync(reviser, "change_shared_component",
            new { shared_component_id = "sc-b", operations = new[] { new { op = "add_section", type = "text" } }, dryRun = true });
        var rename = await _context.CallAsync(reviser, "change_shared_component", new { shared_component_id = "sc-b", name = "Top bar" });

        Assert.Equal(McpToolCallOutcome.Forbidden, add.Outcome);
        Assert.Contains($"Your {Permissions.Read} permission does not cover store '{StoreB}'", add.Error, StringComparison.Ordinal);
        rename.EnsureSucceeded();
        Assert.Equal(["Top bar"], _renamed);
    }

    [Fact]
    public async Task AComponent_HoldsNoOtherComponent()
    {
        var result = await _context.CallAsync(Reviser(), "change_shared_component",
            new { shared_component_id = "sc-a", operations = new[] { new { op = "place_shared_component", shared_component_id = "sc-a" } } }, Approved);

        Assert.Equal(McpToolCallOutcome.Failed, result.Outcome);
        Assert.Contains("cannot hold a Shared Component", result.Error, StringComparison.Ordinal);
        Assert.Equal(Content, _contents["sc-a"]);
    }

    [Fact]
    public async Task UpdateSectionsBulk_NamesTheToolForComponentSections()
    {
        var tool = _context.Harness.GetTool("update_sections_bulk");

        Assert.Contains("change_shared_component", tool.ProtocolTool.Description, StringComparison.Ordinal);
    }

    private static Dictionary<string, object> Revise(params object[] operations) =>
        new() { ["shared_component_id"] = "sc-a", ["operations"] = operations };

    private Task<Dictionary<string, object>> ReviewAsync(Dictionary<string, object> arguments) =>
        _context.ReviewAsync(Reviser(), "change_shared_component", arguments);

    private static object CopyFrom(string pageId) => new { op = "copy_sections_from", source_page_id = pageId };

    private static object SetText(string text) => new { op = "set_section_settings", section_id = "bar", settings = new { text } };

    private static SiteBuilderSharedComponent Component(string id, string storeId) => new() { Id = id, StoreId = storeId, Name = $"Component {id}" };

    private static SiteBuilderSharedComponent Copy(SiteBuilderSharedComponent component) =>
        new() { Id = component.Id, StoreId = component.StoreId, Name = component.Name };
}
