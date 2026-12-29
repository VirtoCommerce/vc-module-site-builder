using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Newtonsoft.Json.Linq;
using VirtoCommerce.SiteBuilder.Core;
using VirtoCommerce.SiteBuilder.Core.GitContent;
using VirtoCommerce.SiteBuilder.Core.History;
using VirtoCommerce.SiteBuilder.Core.Models;
using VirtoCommerce.SiteBuilder.Core.Theme;
using VirtoCommerce.SiteBuilder.Data.Services;
using VirtoCommerce.SiteBuilder.Data.Theme;
using VirtoCommerce.SiteBuilder.Data.Validation;
using VirtoCommerce.Platform.Core.Common;
using Xunit;
using Fakes = VirtoCommerce.SiteBuilder.Tests.PublishedRenameContentPreservationTests;

namespace VirtoCommerce.SiteBuilder.Tests;

public class CustomSectionSaveTests
{
    private const string Catalog = "abc12345";
    private const string Hero = "default/custom-sections/custom-hero.json";
    private const string Product = "default/templates/product.json";
    private const string Published = """{"settings":{},"content":[]}""";
    private const string HeroFile = """
        {
          "format": 1,
          "name": "Hero",
          "schema": { "settings": [ { "id": "title", "type": "string", "translatable": true }, { "id": "body", "type": "text" } ] },
          "template": "<section><h2>{{ settings.title }}</h2><div data-html=\"settings.body\"></div></section>",
          "css": ":scope { color: var(--color-neutral-900); }"
        }
        """;

    private const string Kit = """, "kit": { "tags": { "vc-button": { "attributes": { "label": { "type": "string" } } } }, "behaviors": {} }""";

    private readonly FakeBlobStorage _live = new();
    private readonly Fakes.FakeGroupedPageService _pages = new();
    private readonly RecordingContentHistory _history = new();
    private readonly InProcessDistributedLock _lock = new();
    private readonly ThemeStorageFactory _themes;
    private readonly ClaimsPrincipal _user = new(new ClaimsIdentity([new Claim(ClaimTypes.Name, "alice")], "test"));

    public CustomSectionSaveTests()
    {
        _themes = new ThemeStorageFactory(_live.StoreService, _live, _live, _live, TestServices.ThemeMigration());
        _pages.SeedGroup(new GroupedSiteBuilderPage { Id = "g1", StoreId = "s1", Pages = [new SiteBuilderPage { Id = "p1", StoreId = "s1", Status = ModuleConstants.PageStatuses.Published }] });
        _pages.SeedContent("p1", Published);
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task SaveAsync_CustomSectionType_IsSavedAsADraftWithItsWarnings()
    {
        var catalog = await SaveCatalogAsync();
        var hero = HeroWith(template: "<section><h2>Sale</h2><p>{{ settings.title }}</p></section>");

        var result = await Operations().SaveAsync(SaveRequest(Save(null, (Hero, hero)), catalog), _user, Ct);

        Assert.True(result.Succeeded);
        Assert.Equal(hero, _live.Files[Theme($"{Hero}-draft")]);
        var file = Assert.Single(result.Value.ThemeFiles);
        Assert.Equal(Hero, file.Path);
        Assert.Equal(["the template holds text of its own ('Sale'), which is the same in every language: bind it to a translatable setting"], file.Warnings);
    }

    [Fact]
    public async Task SaveAsync_CustomSectionType_IsCheckedOnceBeforeTheWrite()
    {
        var catalog = await SaveCatalogAsync();
        var validator = new CountingValidator(TestServices.CustomSectionValidator());

        var result = await Operations(validator).SaveAsync(SaveRequest(Save(null, (Hero, HeroWith(template: "<section><h2>Sale</h2></section>"))), catalog), _user, Ct);

        Assert.True(result.Succeeded);
        Assert.Equal(1, validator.Checked);
        Assert.NotEmpty(Assert.Single(result.Value.ThemeFiles).Warnings);
    }

    [Fact]
    public async Task SaveAsync_DryRunOfACustomSectionType_AnswersItsWarningsAndWritesNothing()
    {
        var catalog = await SaveCatalogAsync();
        var request = SaveRequest(Save(null, (Hero, HeroWith(css: ":scope { color: #000; }"))), catalog);
        request.DryRun = true;

        var result = await Operations().SaveAsync(request, _user, Ct);

        Assert.True(result.Succeeded);
        Assert.Equal(
            ["custom-sections/custom-hero.json: the CSS sets literal colors (color), which the palette does not change: use var(--color-…) or a color-token setting's variable"],
            result.Preview.Warnings);
        Assert.DoesNotContain(_live.Files.Keys, x => x.EndsWith("-draft"));
    }

    [Fact]
    public async Task SaveAsync_DryRunOfAMaskFromAGradient_AnswersWithNoWarning()
    {
        var catalog = await SaveCatalogAsync();
        var request = SaveRequest(Save(null, (Hero, HeroWith(css: ":scope { mask-image: linear-gradient(to bottom, black 60%, transparent); }"))), catalog);
        request.DryRun = true;

        var result = await Operations().SaveAsync(request, _user, Ct);

        Assert.True(result.Succeeded, result.Error);
        Assert.Empty(result.Preview.Warnings);
    }

    [Fact]
    public async Task SaveAsync_CustomSectionTypeThatBreaksARule_IsInvalidAndWritesNothing()
    {
        var catalog = await SaveCatalogAsync();

        var result = await Operations().SaveAsync(SaveRequest(Save(null, (Hero, HeroWith(template: "<section onclick=\"go()\"></section>"))), catalog), _user, Ct);

        Assert.Equal(SiteBuilderOperationStatus.Invalid, result.Status);
        Assert.Equal(["custom-sections/custom-hero.json: <section> at line 1 has an attribute a custom section cannot use, 'onclick': it runs script"], result.Errors);
        Assert.DoesNotContain(_live.Files.Keys, x => x.EndsWith("-draft"));
    }

    [Fact]
    public async Task SaveAsync_KitTag_IsCheckedAgainstTheKitOfTheCatalogTheSaveNames()
    {
        var catalog = await SaveCatalogAsync(kit: Kit);
        const string button = "<section><vc-button label=\"{{ settings.title }}\"></vc-button></section>";
        const string badge = "<section><vc-badge label=\"{{ settings.title }}\"></vc-badge></section>";

        var saved = await Operations().SaveAsync(SaveRequest(Save(null, (Hero, HeroWith(template: button))), catalog), _user, Ct);
        var refused = await Operations().SaveAsync(SaveRequest(Save(null, ("default/custom-sections/custom-badge.json", HeroWith(template: badge))), catalog), _user, Ct);

        Assert.True(saved.Succeeded, saved.Error);
        Assert.Equal(["custom-sections/custom-badge.json: <vc-badge> at line 1 is not a kit tag the storefront offers"], refused.Errors);
    }

    [Fact]
    public async Task SaveAsync_ThemeHoldingATypeThatBreaksARule_SavesTheFilesThatDoNotWriteIt()
    {
        var catalog = await SaveCatalogAsync(""", "site-header": {}""");
        _live.Files[Theme($"{Hero}-draft")] = HeroWith(template: "<section onclick=\"go()\"></section>");
        const string headerFile = """{ "content": [ { "id": "h", "type": "site-header" } ] }""";

        var header = await Operations().SaveAsync(SaveRequest(Save(null, ("default/sections/header-group.json", headerFile)), catalog), _user, Ct);
        var template = await Operations().SaveAsync(SaveRequest(Save(null, (Product, TemplateOf("product-info", "custom-hero"))), catalog), _user, Ct);

        Assert.True(header.Succeeded, header.Error);
        Assert.True(template.Succeeded, template.Error);
    }

    [Fact]
    public async Task DiscardAsync_DraftOfATypeNeverPublished_RemovesTheType()
    {
        _live.Files[Theme($"{Hero}-draft")] = HeroFile;
        var request = new DesignerDiscardOperationRequest { StoreId = "s1", SaveId = "save-0001", Changes = new DesignerDiscardRequest { ThemeFiles = [Hero] } };
        request.DryRun = true;
        var preview = await Operations().DiscardAsync(request, _user, Ct);
        request.DryRun = false;

        var result = await Operations().DiscardAsync(request, _user, Ct);

        Assert.Empty(preview.Preview.Warnings);
        Assert.Equal((ModuleConstants.ChangePreview.ThemeFile, Hero), (preview.Preview.Objects.Single().ObjectType, preview.Preview.Objects.Single().ObjectId));
        Assert.True(result.Succeeded, result.Error);
        Assert.DoesNotContain(_live.Files.Keys, x => x.Contains("custom-sections/", System.StringComparison.Ordinal));
        Assert.Empty(await new CustomSectionService(_themes, new ThemeDraftService(_themes, _lock, _live, NullLogger<ThemeDraftService>.Instance)).ListTypesAsync("s1", null, Ct));
    }

    [Fact]
    public async Task ValidateThemeFilesAsync_WithoutACatalogHash_RefusesAHeaderThatPlacesACustomType()
    {
        var designer = TestServices.Designer(_history, themeDrafts: new ThemeDraftService(_themes, _lock, _live, NullLogger<ThemeDraftService>.Instance), pages: _pages,
            themes: _themes);
        var header = JObject.Parse("""{ "type": "header", "content": [ { "id": "promo", "type": "custom-hero" } ] }""");

        var exception = await Assert.ThrowsAsync<ThemeValidationException>(() =>
            designer.ValidateThemeFilesAsync("s1", new Dictionary<string, JToken> { ["default/sections/header-group.json"] = header }, draft: true, catalogHash: null, Ct));

        Assert.Equal(["sections/header-group.json: 'promo' places a custom section, which only a page or a template can hold"], exception.Errors);
    }

    [Fact]
    public async Task RestoreAsync_TypeOfASecondThemeThatBreaksARule_IsRefused()
    {
        var restore = Designer().RestoreAsync(new ContentRestoreCommand
        {
            StoreId = "s1",
            SaveId = "restore-0001",
            VersionId = "1234567",
            Contents = new Dictionary<HistoryItem, string>
            {
                [new HistoryItem(HistoryItemType.Theme, "default/templates/product.json")] = """{ "settings": {}, "content": [] }""",
                [new HistoryItem(HistoryItemType.Theme, "other/custom-sections/custom-hero.json")] = HeroWith(template: "<section><script>x()</script></section>"),
            },
        }, _user, Ct);

        var exception = await Assert.ThrowsAsync<ThemeValidationException>(() => restore);

        Assert.Contains("custom-sections/custom-hero.json: <script> at line 1 is not an element a custom section can hold", exception.Errors);
    }

    [Fact]
    public async Task PreviewSaveAsync_PagePlacingATypeOfTheStoresTheme_IsSanitizedWhateverThemeItsFilesAreIn()
    {
        var catalog = await SaveCatalogAsync();
        _live.Files[Theme($"{Hero}-draft")] = HeroFile;
        var command = new DesignerSaveCommand
        {
            StoreId = "s1",
            SaveId = "save-0001",
            Group = await _pages.GetByIdAsync("g1"),
            PageContent = """{"settings":{},"content":[{"id":"a","type":"custom-hero","body":"<p>Hi</p><img src=x onerror=alert(1)>"}]}""",
            ThemeFiles = [new DesignerSaveFile { Path = "other/templates/page.json", Content = """{"settings":{},"content":[]}""" }],
            CatalogHash = catalog,
        };

        await Designer().PreviewSaveAsync(command, _user, Ct);

        Assert.Equal("<p>Hi</p><img src=\"x\">", JObject.Parse(command.PageContent)["content"]![0]!.Value<string>("body"));
    }

    [Fact]
    public async Task RestoreAsync_TypeThatBreaksARule_IsRefusedAndWritesNothing()
    {
        var restore = TestServices.Designer(_history, themeDrafts: new ThemeDraftService(_themes, _lock, _live, NullLogger<ThemeDraftService>.Instance), pages: _pages,
                themes: _themes)
            .RestoreAsync(new ContentRestoreCommand
            {
                StoreId = "s1",
                SaveId = "restore-0001",
                VersionId = "1234567",
                Contents = new Dictionary<HistoryItem, string> { [new HistoryItem(HistoryItemType.Theme, Hero)] = HeroWith(template: "<section><script>x()</script></section>") },
            }, _user, Ct);

        var exception = await Assert.ThrowsAsync<ThemeValidationException>(() => restore);

        Assert.Contains("custom-sections/custom-hero.json: <script> at line 1 is not an element a custom section can hold", exception.Errors);
        Assert.DoesNotContain(_live.Files.Keys, x => x.EndsWith("-draft", System.StringComparison.Ordinal));
    }

    [Fact]
    public async Task SaveAsync_FileOfTheFolderNamedAsNoType_IsInvalid()
    {
        var catalog = await SaveCatalogAsync();

        var result = await Operations().SaveAsync(SaveRequest(Save(null, ("default/custom-sections/Hero.json", HeroFile)), catalog), _user, Ct);

        Assert.Equal(SiteBuilderOperationStatus.Invalid, result.Status);
        Assert.Equal(["custom-sections/Hero.json: 'Hero' is not a custom section type, which matches ^custom-[a-z0-9]+(?:-[a-z0-9]+)*$ and has at most 64 characters"],
            result.Errors);
    }

    [Fact]
    public async Task SaveAsync_TemplatePlacingACustomTypeOfTheDrafts_IsSaved()
    {
        var catalog = await SaveCatalogAsync();
        _live.Files[Theme($"{Hero}-draft")] = HeroFile;

        var result = await Operations().SaveAsync(SaveRequest(Save(null, (Product, TemplateOf("product-info", "custom-hero"))), catalog), _user, Ct);

        Assert.True(result.Succeeded, result.Error);
        Assert.True(_live.Files.ContainsKey(Theme($"{Product}-draft")));
    }

    [Fact]
    public async Task SaveAsync_TypeAndATemplateThatPlacesIt_AreSavedTogether()
    {
        var catalog = await SaveCatalogAsync();

        var result = await Operations().SaveAsync(SaveRequest(Save(null, (Hero, HeroFile), (Product, TemplateOf("product-info", "custom-hero"))), catalog), _user, Ct);

        Assert.True(result.Succeeded, result.Error);
    }

    [Fact]
    public async Task SaveAsync_HeaderGroupPlacingACustomType_IsInvalidAndWritesNothing()
    {
        var catalog = await SaveCatalogAsync(""", "site-header": {}""");
        _live.Files[Theme($"{Hero}-draft")] = HeroFile;
        const string header = """{ "content": [ { "id": "h", "type": "site-header" }, { "id": "promo", "type": "custom-hero" } ] }""";

        var result = await Operations().SaveAsync(SaveRequest(Save(null, ("default/sections/header-group.json", header)), catalog), _user, Ct);

        Assert.Equal(SiteBuilderOperationStatus.Invalid, result.Status);
        Assert.Equal(["sections/header-group.json: 'promo' places a custom section, which only a page or a template can hold"], result.Errors);
        Assert.False(_live.Files.ContainsKey(Theme("default/sections/header-group.json-draft")));
    }

    [Fact]
    public async Task SaveAsync_HeaderGroupPlacingACustomTypeAsABlock_IsInvalidAndWritesNothing()
    {
        var catalog = await SaveCatalogAsync(""", "site-header": {}""");
        _live.Files[Theme($"{Hero}-draft")] = HeroFile;
        const string header = """{ "content": [ { "id": "h", "type": "site-header", "blocks": [ { "id": "promo", "type": "custom-hero" } ] } ] }""";

        var result = await Operations().SaveAsync(SaveRequest(Save(null, ("default/sections/header-group.json", header)), catalog), _user, Ct);

        Assert.Equal(SiteBuilderOperationStatus.Invalid, result.Status);
        Assert.Equal(["sections/header-group.json: 'promo' places a custom section, which only a page or a template can hold"], result.Errors);
        Assert.False(_live.Files.ContainsKey(Theme("default/sections/header-group.json-draft")));
    }

    [Fact]
    public async Task SaveAsync_TemplatePlacingACustomTypeOnlyThePreviewSaw_IsInvalid()
    {
        var catalog = await SaveCatalogAsync(""", "custom-old": { "settings": [], "custom": true }""");

        var result = await Operations().SaveAsync(SaveRequest(Save(null, (Product, TemplateOf("product-info", "custom-old"))), catalog), _user, Ct);

        Assert.Equal(SiteBuilderOperationStatus.Invalid, result.Status);
        Assert.Equal(["templates/product.json: 's1' has a type the storefront does not have, 'custom-old'"], result.Errors);
    }

    [Fact]
    public async Task SaveAsync_TemplateWithASectionList_TakesACustomTypeUnlessItNamesOtherTemplates()
    {
        var catalog = await new SchemaCatalogService(_themes).SaveAsync("s1",
            $$"""
            {
              "hash": "{{Catalog}}",
              "templates": { "product": { "type": "themes", "previewMessage": { "templateKey": "product" }, "sections": [ "product-info" ] } },
              "sections": { "product-info": {} },
              "blocks": {},
              "shared": {}
            }
            """, Ct);
        var listing = JObject.Parse(HeroFile);
        listing["schema"]!["targetTemplates"] = new JArray("category");
        _live.Files[Theme($"{Hero}-draft")] = HeroFile;
        _live.Files[Theme("default/custom-sections/custom-listing.json-draft")] = listing.ToString();

        var result = await Operations().SaveAsync(SaveRequest(Save(null, (Product, TemplateOf("product-info", "custom-hero", "custom-listing"))), catalog), _user, Ct);

        Assert.Equal(SiteBuilderOperationStatus.Invalid, result.Status);
        Assert.Equal(["templates/product.json: a product template cannot hold the section 's2' of type 'custom-listing'"], result.Errors);
    }

    [Fact]
    public async Task SaveAsync_RichTextOfACustomSectionOnAPage_IsSavedSanitized()
    {
        var catalog = await SaveCatalogAsync();
        _live.Files[Theme($"{Hero}-draft")] = HeroFile;
        var page = new DesignerSavePage
        {
            GroupId = "g1",
            ETag = SiteBuilderContentVersion.Create(await _pages.GetByIdAsync("g1"), Published),
            Content = """{"settings":{},"content":[{"id":"a","type":"custom-hero","body":"<p>Hi</p><img src=x onerror=alert(1)>"}]}""",
        };

        var result = await Operations().SaveAsync(SaveRequest(Save(page), catalog), _user, Ct);

        Assert.True(result.Succeeded, result.Error);
        var saved = await _pages.LoadGroupContentAsync(await _pages.GetByIdAsync("g1"), draft: true, Ct);
        Assert.Equal("<p>Hi</p><img src=\"x\">", JObject.Parse(saved.Content)["content"]![0]!.Value<string>("body"));
    }

    [Theory]
    [InlineData("text", 0)]
    [InlineData("custom-hero", 1)]
    public async Task SaveAsync_OfAPage_ReadsTheThemesTypesOnlyWhenItPlacesOne(string type, int reads)
    {
        var catalog = await SaveCatalogAsync(sections: """, "text": {}""");
        _live.Files[Theme($"{Hero}-draft")] = HeroFile;
        var service = new CountingService(new CustomSectionService(_themes, new ThemeDraftService(_themes, _lock, _live, NullLogger<ThemeDraftService>.Instance)));
        var page = new DesignerSavePage
        {
            GroupId = "g1",
            ETag = SiteBuilderContentVersion.Create(await _pages.GetByIdAsync("g1"), Published),
            Content = $$"""{"settings":{},"content":[{"id":"a","type":"{{type}}"}]}""",
        };

        var result = await Operations(customSectionService: service).SaveAsync(SaveRequest(Save(page), catalog), _user, Ct);

        Assert.True(result.Succeeded, result.Error);
        Assert.Equal(reads, service.Reads);
    }

    [Fact]
    public async Task SaveAsync_OfAPage_ReadsOnlyTheTypesItPlaces()
    {
        var catalog = await SaveCatalogAsync();
        _live.Files[Theme($"{Hero}-draft")] = HeroFile;
        _live.Files[Theme("default/custom-sections/custom-other.json")] = HeroFile;
        var page = new DesignerSavePage
        {
            GroupId = "g1",
            ETag = SiteBuilderContentVersion.Create(await _pages.GetByIdAsync("g1"), Published),
            Content = """{"settings":{},"content":[{"id":"a","type":"custom-hero"}]}""",
        };

        var result = await Operations().SaveAsync(SaveRequest(Save(page), catalog), _user, Ct);

        Assert.True(result.Succeeded, result.Error);
        Assert.Equal([Theme($"{Hero}-draft")], _live.Read.Where(x => x.Contains("/custom-sections/", System.StringComparison.Ordinal)));
    }

    [Fact]
    public async Task SaveAsync_OfAPagePlacingTypesTheThemeDoesNotHold_ReadsNoTypeFile()
    {
        var catalog = await SaveCatalogAsync();
        _live.Files[Theme($"{Hero}-draft")] = HeroFile;
        var content = new JObject
        {
            ["settings"] = new JObject(),
            ["content"] = new JArray(Enumerable.Range(0, 200).Select(x => new JObject { ["id"] = $"s{x}", ["type"] = $"custom-planted-{x}" })),
        };
        var page = new DesignerSavePage
        {
            GroupId = "g1",
            ETag = SiteBuilderContentVersion.Create(await _pages.GetByIdAsync("g1"), Published),
            Content = content.ToString(Newtonsoft.Json.Formatting.None),
        };

        var result = await Operations().SaveAsync(SaveRequest(Save(page), catalog), _user, Ct);

        Assert.True(result.Succeeded, result.Error);
        Assert.DoesNotContain(_live.LookedUp, x => x.Contains("/custom-sections/", System.StringComparison.Ordinal));
    }

    [Fact]
    public async Task GetTypesAsync_RequestCancelled_ReadsNoType()
    {
        _live.Files[Theme($"{Hero}-draft")] = HeroFile;
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();
        var service = new CustomSectionService(_themes, new ThemeDraftService(_themes, _lock, _live, NullLogger<ThemeDraftService>.Instance));

        await Assert.ThrowsAnyAsync<System.OperationCanceledException>(() => service.GetTypesAsync("s1", null, cancellationToken: cancelled.Token));

        Assert.DoesNotContain(_live.LookedUp, x => x.Contains("/custom-sections/", System.StringComparison.Ordinal));
    }

    [Fact]
    public async Task SaveAsync_TypeThatGrowsTheTypesPastTheirCount_IsRefusedOnTheirCountBeforeItIsChecked()
    {
        var catalog = await SaveCatalogAsync();
        foreach (var type in Enumerable.Range(0, CustomSectionValidator.MaxTypes).Select(x => $"custom-t{x}"))
        {
            _live.Files[Theme($"default/custom-sections/{type}.json-draft")] = HeroFile;
        }

        var validator = new CountingValidator(TestServices.CustomSectionValidator());

        var result = await Operations(validator).SaveAsync(SaveRequest(Save(null, (Hero, HeroFile)), catalog), _user, Ct);

        Assert.Equal(SiteBuilderOperationStatus.Invalid, result.Status);
        Assert.Equal(["custom-sections: the theme holds 257 custom section types, more than 256: the snapshot carries every type to every page"], result.Errors);
        Assert.Equal(0, validator.Checked);
    }

    [Fact]
    public async Task SaveAsync_TypesAlreadyOverTheirCount_SavesAChangeToOneOfThem()
    {
        var catalog = await SaveCatalogAsync();
        foreach (var type in Enumerable.Range(0, CustomSectionValidator.MaxTypes).Select(x => $"custom-t{x}").Append("custom-hero"))
        {
            _live.Files[Theme($"default/custom-sections/{type}.json-draft")] = HeroFile;
        }

        var result = await Operations().SaveAsync(SaveRequest(Save(null, (Hero, HeroWith(css: ":scope { color: var(--color-neutral-800); }"))), catalog), _user, Ct);

        Assert.True(result.Succeeded, result.Error);
    }

    [Fact]
    public async Task SaveAsync_TypesTogetherOverTheLimit_IsInvalid()
    {
        var catalog = await SaveCatalogAsync();
        var padding = $"/* {new string('x', 60 * 1024)} */";
        foreach (var type in new[] { "custom-a", "custom-b", "custom-c", "custom-d" })
        {
            _live.Files[Theme($"default/custom-sections/{type}.json-draft")] = HeroWith(css: padding);
        }

        var result = await Operations().SaveAsync(SaveRequest(Save(null, (Hero, HeroWith(css: padding))), catalog), _user, Ct);

        Assert.Equal(SiteBuilderOperationStatus.Invalid, result.Status);
        Assert.StartsWith("custom-sections: the custom section types are ", Assert.Single(result.Errors));
        Assert.EndsWith("more than 256 KB: the snapshot carries every type to every page", result.Errors[0]);
    }

    [Fact]
    public async Task SaveAsync_TypeThatGrowsTheTypesPastTheLimit_IsRefusedOnTheirSizeBeforeItIsChecked()
    {
        var catalog = await SaveCatalogAsync();
        var padding = $"/* {new string('x', 60 * 1024)} */";
        var types = new[] { "custom-a", "custom-b", "custom-c", "custom-d" };
        foreach (var type in types)
        {
            _live.Files[Theme($"default/custom-sections/{type}.json-draft")] = HeroWith(css: padding);
        }

        var validator = new CountingValidator(TestServices.CustomSectionValidator());

        var result = await Operations(validator).SaveAsync(SaveRequest(Save(null, (Hero, HeroWith(template: "<section onclick=\"go()\"></section>", css: padding))), catalog),
            _user, Ct);

        Assert.StartsWith("custom-sections: the custom section types are ", Assert.Single(result.Errors));
        Assert.Equal(0, validator.Checked);
        Assert.Equal(types.Select(x => Theme($"default/custom-sections/{x}.json-draft")),
            _live.Read.Where(x => x.Contains("/custom-sections/", System.StringComparison.Ordinal)).Order(System.StringComparer.Ordinal));
    }

    [Fact]
    public async Task SaveAsync_OfACustomSectionType_ReadsEachTypeOfTheThemeOnce()
    {
        var catalog = await SaveCatalogAsync();
        _live.Files[Theme("default/custom-sections/custom-a.json-draft")] = HeroFile;
        _live.Files[Theme("default/custom-sections/custom-b.json")] = HeroFile;

        var result = await Operations().SaveAsync(SaveRequest(Save(null, (Hero, HeroFile)), catalog), _user, Ct);

        Assert.True(result.Succeeded, result.Error);
        Assert.Equal([Theme("default/custom-sections/custom-a.json-draft"), Theme("default/custom-sections/custom-b.json")],
            _live.Read.Where(x => x.Contains("/custom-sections/", System.StringComparison.Ordinal)).Order(System.StringComparer.Ordinal));
    }

    [Fact]
    public async Task SaveAsync_CustomSectionTypeNamedFromTheRoot_AnswersItsWarnings()
    {
        var catalog = await SaveCatalogAsync();

        var result = await Operations().SaveAsync(SaveRequest(Save(null, ($"/{Hero}", HeroWith(template: "<section><h2>Sale</h2></section>"))), catalog), _user, Ct);

        Assert.True(result.Succeeded, result.Error);
        Assert.Equal(["the template holds text of its own ('Sale'), which is the same in every language: bind it to a translatable setting"],
            Assert.Single(result.Value.ThemeFiles).Warnings);
    }

    [Fact]
    public async Task SaveAsync_FooterGroupWithABlockOfTheCatalogNamedLikeACustomType_IsSaved()
    {
        var catalog = await new SchemaCatalogService(_themes).SaveAsync("s1",
            $$"""{ "hash": "{{Catalog}}", "sections": { "site-footer": {} }, "blocks": { "custom-links": {} }, "shared": {} }""", Ct);
        const string footer = """{ "content": [ { "id": "f", "type": "site-footer", "blocks": [ { "id": "b1", "type": "custom-links" } ] } ] }""";

        var result = await Operations().SaveAsync(SaveRequest(Save(null, ("default/sections/footer-group.json", footer)), catalog), _user, Ct);

        Assert.True(result.Succeeded, result.Error);
    }

    [Theory]
    [InlineData(false, SiteBuilderOperationStatus.Succeeded)]
    [InlineData(true, SiteBuilderOperationStatus.Invalid)]
    public async Task SaveAsync_TypesAlreadyOverTheLimit_IsRefusedOnlyWhenItGrowsThem(bool grows, SiteBuilderOperationStatus status)
    {
        var catalog = await SaveCatalogAsync();
        var padding = $"/* {new string('x', 60 * 1024)} */";
        foreach (var type in new[] { "custom-a", "custom-b", "custom-c", "custom-d", "custom-e", "custom-hero" })
        {
            _live.Files[Theme($"default/custom-sections/{type}.json-draft")] = HeroWith(css: padding);
        }

        // each part stays under its own limit, so only the total refuses it
        var result = await Operations().SaveAsync(SaveRequest(Save(null, (Hero, HeroWith(css: grows ? $"/* {new string('x', 62 * 1024)} */" : null))), catalog), _user, Ct);

        Assert.Equal(status, result.Status);
        Assert.Equal(grows, result.Errors?.SingleOrDefault()?.StartsWith("custom-sections: the custom section types are ", System.StringComparison.Ordinal) == true);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RestoreAsync_TypesAlreadyOverTheLimit_IsRefusedOnlyWhenItGrowsThem(bool grows)
    {
        await SaveCatalogAsync();
        var padding = $"/* {new string('x', 60 * 1024)} */";
        foreach (var type in new[] { "custom-a", "custom-b", "custom-c", "custom-d", "custom-e", "custom-hero" })
        {
            _live.Files[Theme($"default/custom-sections/{type}.json-draft")] = HeroWith(css: padding);
        }

        var exception = await Record.ExceptionAsync(() => Designer().RestoreAsync(new ContentRestoreCommand
        {
            StoreId = "s1",
            SaveId = "restore-0001",
            VersionId = "1234567",
            Contents = new Dictionary<HistoryItem, string>
            {
                [new HistoryItem(HistoryItemType.Theme, Hero)] = HeroWith(css: grows ? $"/* {new string('x', 62 * 1024)} */" : null),
            },
        }, _user, Ct));

        Assert.Equal(grows, exception is ThemeValidationException);
    }

    private static string HeroWith(string template = null, string css = null)
    {
        var hero = JObject.Parse(HeroFile);
        hero["template"] = template ?? hero["template"];
        hero["css"] = css ?? hero["css"];

        return hero.ToString();
    }

    private static string TemplateOf(params string[] types) =>
        new JObject
        {
            ["settings"] = new JObject(),
            ["content"] = new JArray(types.Select((x, i) => new JObject { ["id"] = $"s{i}", ["type"] = x })),
        }.ToString(Newtonsoft.Json.Formatting.None);

    private Task<string> SaveCatalogAsync(string sections = "", string kit = "") =>
        new SchemaCatalogService(_themes).SaveAsync("s1",
            $$"""{ "hash": "{{Catalog}}", "sections": { "product-info": {}{{sections}} }, "blocks": {}, "shared": {}{{kit}} }""", Ct);

    private DesignerContentService Designer() =>
        TestServices.Designer(_history, themeDrafts: new ThemeDraftService(_themes, _lock, _live, NullLogger<ThemeDraftService>.Instance), pages: _pages,
            catalogs: new SchemaCatalogService(_themes), themes: _themes);

    private DesignerOperationService Operations(ICustomSectionValidator customSectionValidator = null, ICustomSectionService customSectionService = null)
    {
        var authorization = new FakeAuthorizationService(true);
        var options = Options.Create(new GitContentOptions());
        var policy = GitHubConnections.CreatePolicy(options, new FakeSettingsManager(false), new FakeGitContentOwnership());
        var filePageDrafts = TestServices.FilePageDrafts(_live, options, GitHubConnections.CreateService(options.Value), policy, null, null, new FakeGitContentProvisioner());
        var themeDrafts = new ThemeDraftService(_themes, _lock, _live, NullLogger<ThemeDraftService>.Instance);
        var themePublisher = new ThemePublisher(_themes, TestServices.ThemeSnapshotBuilder(), new ThemeValidator(), _live.StoreService, new SchemaCatalogService(_themes),
            _lock, _live, new NoContentHistory(), Options.Create(new ThemeSnapshotOptions()), NullLogger<ThemePublisher>.Instance, new SiteBuilderContentGuard(), new ThemePaletteService(),
            TestServices.CustomSectionValidator(), new TestServices.NoTemplatePageReferences(), () => TestServices.CustomSectionUrlPolicy(),
            TestServices.FileExtensions(), TestServices.ThemeCssValidator());

        return TestServices.DesignerOperations(
            authorizationService: authorization,
            contentPermissionService: TestServices.Permissions(authorization),
            requestValidator: RequestValidators.Content("s1"),
            designerContentService: TestServices.Designer(_history, filePageDrafts, themeDrafts, _pages, _live, themePublisher, new SchemaCatalogService(_themes), _themes,
                customSectionValidator, customSectionService),
            themeDraftService: themeDrafts,
            groupedPageService: _pages,
            sharedComponentPlacementValidator: new SiteBuilderSharedComponentPlacementValidator(new NoopSharedComponentReferenceIndexService(), authorization));
    }

    private static DesignerSaveOperationRequest SaveRequest(DesignerSaveRequest changes, string catalogHash) =>
        new() { StoreId = "s1", Changes = changes, CatalogHash = catalogHash, SaveId = "save-0001" };

    private DesignerSaveRequest Save(DesignerSavePage page, params (string Path, string Content)[] themeFiles) => new()
    {
        Page = page,
        ThemeFiles = themeFiles.Select(x => new DesignerSaveFile { Path = x.Path, Content = x.Content, ETag = ETagOf(x.Path) }).ToList(),
    };

    private static string Theme(string path) => $"sitebuilder/s1/{path}";

    private string ETagOf(string path) =>
        SiteBuilderContentVersion.CreateForThemeFile("s1", path, _live.Files.GetValueOrDefault(Theme($"{path}-draft")) ?? _live.Files.GetValueOrDefault(Theme(path)));

    private sealed class CountingValidator(ICustomSectionValidator inner) : ICustomSectionValidator
    {
        public int Checked { get; private set; }

        public CustomSectionValidationResult Validate(string type, JToken content, JObject catalog)
        {
            Checked++;
            return inner.Validate(type, content, catalog);
        }

        public IList<CustomSectionValidationResult> ValidateTypes(IDictionary<string, JToken> types, ICollection<string> checkedTypes, JObject catalog)
        {
            Checked += checkedTypes.Count;
            return inner.ValidateTypes(types, checkedTypes, catalog);
        }

        public long GetSize(IDictionary<string, JToken> types) => inner.GetSize(types);

        public CustomSectionRules GetRules() => inner.GetRules();
    }

    private sealed class CountingService(ICustomSectionService inner) : ICustomSectionService
    {
        public int Reads { get; private set; }

        public Task<IList<string>> ListTypesAsync(string storeId, string themeName, CancellationToken cancellationToken = default) =>
            inner.ListTypesAsync(storeId, themeName, cancellationToken);

        public Task<IDictionary<string, JToken>> GetTypesAsync(string storeId, string themeName, IDictionary<string, JToken> files = null,
            ICollection<string> types = null, CancellationToken cancellationToken = default)
        {
            Reads++;
            return inner.GetTypesAsync(storeId, themeName, files, types, cancellationToken);
        }
    }
}
