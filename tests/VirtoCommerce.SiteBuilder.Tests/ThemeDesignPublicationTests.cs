using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Newtonsoft.Json.Linq;
using VirtoCommerce.AssetsModule.Core.Services;
using VirtoCommerce.SiteBuilder.Core.Models;
using VirtoCommerce.SiteBuilder.Core.Theme;
using VirtoCommerce.SiteBuilder.Data.Theme;
using VirtoCommerce.SiteBuilder.Data.Validation;
using Xunit;

namespace VirtoCommerce.SiteBuilder.Tests;

/// <summary>What a publication does with a theme's own designs: their folders, the CSS it publishes by its hash and the design the store shows.</summary>
public sealed class ThemeDesignPublicationTests() : ThemeDesignTestBase(StoreName)
{
    private const string StoreName = "design-publication";

    [Fact]
    public async Task PublishAsync_Design_PublishesItsCssByHashAndTheSnapshotLinksIt()
    {
        var catalog = await SaveCatalogAsync();
        Storage.Files[Theme("design/choice.json")] = ThemeDesignState.SerializeChoice(Name);
        var service = CreateService();
        var sources = await service.SaveSourcesAsync(StoreId, SourcesRequest(), Ct);
        var build = await service.SaveCssAsync(StoreId, CssRequest(sources.SourcesHash), Ct);

        await CreatePublisher().PublishAsync(StoreId, catalog, null, Ct);

        Assert.True(Storage.Files.ContainsKey(Theme("design/sb-acme/meta.json")));
        Assert.True(Storage.Files.ContainsKey(Theme("design/sb-acme/sources.json")));
        Assert.True(Storage.Files.ContainsKey(Theme("design/sb-acme/build.json")));
        Assert.DoesNotContain(Storage.Files.Keys, x => x.EndsWith("-draft", StringComparison.Ordinal));
        Assert.Equal(Css, JObject.Parse(Storage.Files[Theme($"design/published/{build.CssHash}.json")]).Value<string>("css"));
        Assert.DoesNotContain(Storage.Files.Keys, x => x.EndsWith(".css", StringComparison.Ordinal) || x.EndsWith(".scss", StringComparison.Ordinal));

        var snapshot = await CreateSnapshotService().GetPublishedAsync(StoreId, "en-US", Ct);
        Assert.Equal($"/api/site-builder/theme/css/{StoreId}/{build.CssHash}.css", JObject.Parse(snapshot.Content)["design"]!.Value<string>("cssUrl"));
    }

    [Fact]
    public async Task PublishAsync_SourcesCutShort_IsRefused()
    {
        var catalog = await SaveCatalogAsync();
        Storage.Files[Theme("design/choice.json")] = ThemeDesignState.SerializeChoice(Name);
        Storage.Files[Theme("design/sb-acme/meta.json-draft")] = ThemeDesignState.SerializeMeta("Acme", "soft", "2026-12-01T00:00:00.000Z");
        Storage.Files[Theme("design/sb-acme/sources.json-draft")] = "{\"files\":{\"assets/pre";

        var exception = await Assert.ThrowsAsync<ThemeValidationException>(() => CreatePublisher().PublishAsync(StoreId, catalog, null, Ct));

        Assert.Contains("design/sb-acme/sources.json: not valid JSON", exception.Errors);
        Assert.False(Storage.Files.ContainsKey(Theme("design/sb-acme/sources.json")));
    }

    [Fact]
    public async Task ABrokenDesign_IsListedAndDeletable_AndHoldsBackNoPublicationOfAnother()
    {
        const string brokenSources = "{\"files\":{\"assets/pre";
        var catalog = await SaveCatalogAsync();
        await PutLiveDesignAsync();
        var service = CreateService();
        await service.SaveChoiceAsync(StoreId, new ThemeDesignChoiceSaveRequest { Name = Name }, Ct);
        Storage.Files[Theme("design/sb-broken/meta.json-draft")] = ThemeDesignState.SerializeMeta("Broken", "soft", "2026-12-01T00:00:00.000Z");
        Storage.Files[Theme("design/sb-broken/sources.json-draft")] = brokenSources;

        var listed = Assert.Single((await service.ListAsync(StoreId, Ct)).Designs, x => x.Name == "sb-broken");
        Assert.Equal((ThemeDesignStatus.Broken, "Broken", (string)null), (listed.Status, listed.Title, listed.SourcesHash));

        await CreatePublisher().PublishAsync(StoreId, catalog, null, Ct);
        Assert.Equal(Name, JObject.Parse(Storage.Files[Theme("design/choice.json")]).Value<string>("name"));
        Assert.Equal(brokenSources, Storage.Files[Theme("design/sb-broken/sources.json-draft")]);

        await service.DeleteAsync(StoreId, "sb-broken", string.Empty, dryRun: false, Ct);
        Assert.DoesNotContain((await service.ListAsync(StoreId, Ct)).Designs, x => x.Name == "sb-broken");
        await CreatePublisher().PublishAsync(StoreId, catalog, null, Ct);
        Assert.DoesNotContain(Storage.Files.Keys, x => x.Contains("/design/sb-broken/", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("sb-broken", true)]
    [InlineData(Name, false)]
    public async Task PreviewPublishAsync_DesignNotShownThatDoesNotRead_WarnsThatItsDraftsStay(string damaged, bool isWarned)
    {
        var catalog = await SaveCatalogAsync();
        await PutLiveDesignAsync();
        Storage.Files[Theme("design/choice.json")] = ThemeDesignState.SerializeChoice(Name);
        Storage.Files[Theme($"design/{damaged}/meta.json-draft")] = ThemeDesignState.SerializeMeta("Broken", "soft", "2026-12-01T00:00:00.000Z");
        if (isWarned)
        {
            Storage.Files[Theme($"design/{damaged}/sources.json-draft")] = "{\"files\":{\"assets/pre";
        }

        var preview = await CreatePublisher().PreviewPublishAsync(StoreId, catalog, Ct);

        Assert.Equal(isWarned ? ["The design \"Broken\" cannot be read, so its drafts are not published and stay drafts."] : [], preview.Warnings);
    }

    [Theory]
    [InlineData(Name, "light", "assets/presets/sb-acme.json")]
    [InlineData(Name, "dark", "assets/presets/sb-acme.dark.json")]
    // the store shows a built-in design, so the colors of the own one are not seen
    [InlineData("soft", "light", null)]
    public async Task PreviewPublishAsync_PresetOfTheDesignShownBelowContrast_WarnsAsTheDesignServiceDoes(string shown, string scheme, string file)
    {
        const string failing = """{ "color_additional_50": "#ffffff", "color_price": "#eeeeee" }""";
        var catalog = await new SchemaCatalogService(StorageFactory).SaveAsync(StoreId,
            $$"""{ "hash": "abc12345", "sections": {}, "blocks": {}, "shared": {}, "theme": { "frontendVersion": "{{FrontendVersion}}", "designs": ["soft"] } }""", Ct);
        var files = new Dictionary<string, string>(Sources)
        {
            ["assets/presets/sb-acme.json"] = scheme == "light" ? failing : """{ "color_additional_50": "#ffffff", "color_price": "#000000" }""",
            ["assets/presets/sb-acme.dark.json"] = scheme == "dark" ? failing : """{ "color_additional_50": "#000000", "color_price": "#ffffff" }""",
        };
        var build = LiveBuild();
        build.SourcesHash = ThemeDesignFiles.ComputeSourcesHash(files);
        await PutLiveDesignAsync();
        Storage.Files[Theme("design/sb-acme/sources.json")] = ThemeDesignState.SerializeSources(files);
        Storage.Files[Theme("design/sb-acme/build.json")] = ThemeDesignState.SerializeBuild(Css, build);
        Storage.Files[Theme("design/choice.json-draft")] = ThemeDesignState.SerializeChoice(shown);

        var preview = await CreatePublisher().PreviewPublishAsync(StoreId, catalog, Ct);
        var failures = await CreateService().CheckColorsAsync(StoreId, Name, files, Ct);

        Assert.NotEmpty(failures);
        Assert.All(failures, x => Assert.Contains("less than the", x, StringComparison.Ordinal));
        if (file == null)
        {
            Assert.Empty(preview.Warnings);

            return;
        }

        Assert.All(failures, x => Assert.StartsWith(file + ": ", x, StringComparison.Ordinal));
        Assert.Equal(
            [$"The colors of the design \"{Name}\", which the store is to show, fail WCAG 2.2 AA and are published as they are: {string.Join("; ", failures)}"],
            preview.Warnings);
    }

    [Theory]
    [InlineData(Name, false)]
    [InlineData("soft", true)]
    public async Task PublishAsync_PaletteDraftBelowContrast_IsRefusedOnlyWhenTheStoreShowsThePalette(string shown, bool isRefused)
    {
        var catalog = await new SchemaCatalogService(StorageFactory).SaveAsync(StoreId,
            $$"""{ "hash": "abc12345", "sections": {}, "blocks": {}, "shared": {}, "theme": { "frontendVersion": "{{FrontendVersion}}", "designs": ["soft"] } }""", Ct);
        await PutLiveDesignAsync();
        Storage.Files[Theme("design/choice.json")] = ThemeDesignState.SerializeChoice(shown);
        Storage.Files[Theme("config/palette.json-draft")] = """{ "color_additional_50": "#ffffff", "color_price": "#eeeeee" }""";
        var publisher = CreatePublisher();

        if (isRefused)
        {
            await Assert.ThrowsAsync<ThemeValidationException>(() => publisher.PreviewPublishAsync(StoreId, catalog, Ct));
            await Assert.ThrowsAsync<ThemeValidationException>(() => publisher.PublishAsync(StoreId, catalog, null, Ct));

            return;
        }

        var preview = await publisher.PreviewPublishAsync(StoreId, catalog, Ct);
        await publisher.PublishAsync(StoreId, catalog, null, Ct);

        Assert.StartsWith($"The palette, which the design \"{Name}\" hides, fails WCAG 2.2 AA and is published as it is: config/palette.json",
            Assert.Single(preview.Warnings), StringComparison.Ordinal);
        Assert.True(Storage.Files.ContainsKey(Theme("config/palette.json")));
    }

    [Theory]
    // the theme's palette passes and the design's preset fails, and the other way round
    [InlineData("header", "#ffffff", "#000000", "#777777", "#ffffff", "sections/header-group.json: 'bar' has a contrast of 4.48:1 in the design's light palette")]
    [InlineData("header", "#ffffff", "#777777", "#ffffff", "#000000", null)]
    // the header stays live and its colors change with the sources of the design, or with the design shown
    [InlineData("sources", "#ffffff", "#000000", "#777777", "#ffffff", "sections/header-group.json: 'bar' has a contrast of 4.48:1 in the design's light palette")]
    [InlineData("choice", "#ffffff", "#000000", "#777777", "#ffffff", "sections/header-group.json: 'bar' has a contrast of 4.48:1 in the design's light palette")]
    // a live header that fails under the design already shown holds nothing back
    [InlineData("palette", "#ffffff", "#000000", "#777777", "#ffffff", null)]
    public async Task PreviewPublishAsync_SectionColors_AreCheckedInThePresetOfTheDesignShown(string draft, string themeText, string themeBackground,
        string designText, string designBackground, string error)
    {
        var catalog = await new SchemaCatalogService(StorageFactory).SaveAsync(StoreId,
            $$"""{ "hash": "abc12345", "sections": { "announcement-bar": {} }, "blocks": {}, "shared": {}, "theme": { "frontendVersion": "{{FrontendVersion}}", "designs": ["soft"] } }""", Ct);
        var files = new Dictionary<string, string>(Sources) { ["assets/presets/sb-acme.json"] = GetPalette(designText, designBackground) };
        var build = LiveBuild();
        build.SourcesHash = ThemeDesignFiles.ComputeSourcesHash(files);
        Storage.Files[Theme("config/palette.json" + DraftOf("palette"))] = GetPalette(themeText, themeBackground);
        Storage.Files[Theme("sections/header-group.json" + DraftOf("header"))] =
            """{ "content": [ { "id": "bar", "type": "announcement-bar", "background": "bar_bg", "color": "bar_text" } ] }""";
        Storage.Files[Theme("design/sb-acme/sources.json")] = ThemeDesignState.SerializeSources(draft == "sources" ? Sources : files);
        Storage.Files[Theme("design/sb-acme/sources.json" + DraftOf("sources"))] = ThemeDesignState.SerializeSources(files);
        Storage.Files[Theme("design/sb-acme/build.json")] = ThemeDesignState.SerializeBuild(Css, build);
        Storage.Files[Theme("design/choice.json")] = ThemeDesignState.SerializeChoice(draft == "choice" ? "soft" : Name);
        Storage.Files[Theme("design/choice.json" + DraftOf("choice"))] = ThemeDesignState.SerializeChoice(Name);

        var exception = await Record.ExceptionAsync(() => CreatePublisher().PreviewPublishAsync(StoreId, catalog, Ct));

        Assert.Equal(error == null ? [] : [error], (exception as ThemeValidationException)?.Errors.Select(x => x.Split(" (")[0]) ?? []);

        string DraftOf(string file) => file == draft ? "-draft" : string.Empty;
    }

    private static string GetPalette(string text, string background) => $$"""{ "bar_text": "{{text}}", "bar_bg": "{{background}}" }""";

    [Fact]
    public async Task PublishAsync_DesignChosenNotBuiltOrChangedSince_IsRefusedNamingIt()
    {
        var catalog = await SaveCatalogAsync();
        Storage.Files[Theme("design/choice.json")] = ThemeDesignState.SerializeChoice(Name);
        var service = CreateService();
        var request = SourcesRequest();
        request.Title = "Acme spring";
        var sources = await service.SaveSourcesAsync(StoreId, request, Ct);

        var unbuilt = await Assert.ThrowsAsync<ThemeValidationException>(() => CreatePublisher().PublishAsync(StoreId, catalog, null, Ct));
        Assert.Contains(unbuilt.Errors, x => x.StartsWith("design: the design \"Acme spring\" the store is to show is not built", StringComparison.Ordinal));

        await service.SaveCssAsync(StoreId, CssRequest(sources.SourcesHash), Ct);
        await service.SaveSourcesAsync(StoreId, SourcesRequest(sources.SourcesHash, "$a: 1;"), Ct);

        var stale = await Assert.ThrowsAsync<ThemeValidationException>(() => CreatePublisher().PublishAsync(StoreId, catalog, null, Ct));
        Assert.Contains(stale.Errors, x => x.StartsWith("design: the design \"Acme spring\" the store is to show changed since its CSS was built", StringComparison.Ordinal));
        Assert.False(Storage.Files.ContainsKey(Theme("design/sb-acme/sources.json")));
    }

    [Fact]
    public async Task PublishAsync_UnbuiltDesignWithAnUnknownStyleToken_IsRefusedForBothAtOnce()
    {
        var catalog = await new SchemaCatalogService(StorageFactory).SaveAsync(StoreId,
            $$$"""
            {
              "hash": "abc12345", "sections": {}, "blocks": {}, "shared": {},
              "styleTokens": { "vc_radius": { "type": "length", "level": "basic" } },
              "theme": { "frontendVersion": "{{{FrontendVersion}}}", "designs": ["classic", "soft"] }
            }
            """, Ct);
        var request = SourcesRequest();
        request.Files["designs/sb-acme/styles.json"] = """{ "tokens": { "vc_radius": "4px", "vc_card_radius_big": "4px" } }""";
        await CreateService().SaveSourcesAsync(StoreId, request, Ct);
        await CreateService().SaveChoiceAsync(StoreId, new ThemeDesignChoiceSaveRequest { Name = Name }, Ct);

        var refused = await Assert.ThrowsAsync<ThemeValidationException>(() => CreatePublisher().PublishAsync(StoreId, catalog, null, Ct));

        Assert.Equal(2, refused.Errors.Count);
        Assert.Contains("is not built", refused.Errors[0], StringComparison.Ordinal);
        Assert.Contains("vc_card_radius_big", refused.Errors[1], StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(StoreName, "2.41.0", Css, Name, "design: rebuild needed: the CSS was built by storefront 2.40.0, the storefront is 2.41.0")]
    [InlineData(StoreName, null, Css, Name, "design: the storefront does not say its version")]
    [InlineData(StoreName, FrontendVersion, "body { color: red; }", Name, "design: the theme's CSS: line 1: ")]
    [InlineData("design publication", FrontendVersion, Css, Name, "design: the store id \"design publication\" cannot be in the address")]
    [InlineData(StoreName, FrontendVersion, Css, "modern", "design: the storefront has no built-in design \"modern\"")]
    public async Task PublishAsync_ShownDesignTheStorefrontCannotServe_IsRefusedBeforeAnyWrite(string storeId, string frontendVersion, string css,
        string choice, string error)
    {
        Store.Id = storeId;
        var catalog = new JObject
        {
            ["hash"] = "abc12345",
            ["sections"] = new JObject(),
            ["blocks"] = new JObject(),
            ["shared"] = new JObject(),
            ["theme"] = new JObject { ["frontendVersion"] = frontendVersion, ["designs"] = new JArray("classic", "soft") },
        };
        var catalogHash = await new SchemaCatalogService(StorageFactory).SaveAsync(storeId, catalog.ToString(), Ct);
        var build = LiveBuild();
        build.CssHash = ThemeDesignFiles.ComputeHash(css);
        var folder = $"sitebuilder/{storeId}/default/";
        Storage.Files[$"{folder}design/sb-acme/sources.json-draft"] = ThemeDesignState.SerializeSources(Sources);
        Storage.Files[$"{folder}design/sb-acme/build.json-draft"] = ThemeDesignState.SerializeBuild(css, build);
        Storage.Files[$"{folder}design/choice.json-draft"] = ThemeDesignState.SerializeChoice(choice);
        Storage.Written.Clear();

        var exception = await Assert.ThrowsAsync<ThemeValidationException>(() => CreatePublisher().PublishAsync(storeId, catalogHash, null, Ct));

        Assert.StartsWith(error, Assert.Single(exception.Errors), StringComparison.Ordinal);
        Assert.Empty(Storage.Written);
    }

    [Fact]
    public async Task PublishAsync_StorefrontWithoutTheBuiltInDesignChosen_PassesOnceTheDefaultIsChosen()
    {
        Storage.Files[Theme("design/choice.json")] = ThemeDesignState.SerializeChoice("soft");
        var catalog = await new SchemaCatalogService(StorageFactory).SaveAsync(StoreId,
            """{ "hash": "abc12345", "sections": {}, "blocks": {}, "shared": {} }""", Ct);
        var service = CreateService();

        var refused = await Assert.ThrowsAsync<ThemeValidationException>(() => CreatePublisher().PublishAsync(StoreId, catalog, null, Ct));
        Assert.StartsWith("design: the storefront has no built-in design \"soft\"", Assert.Single(refused.Errors), StringComparison.Ordinal);

        await service.SaveChoiceAsync(StoreId, new ThemeDesignChoiceSaveRequest { Name = string.Empty }, Ct);
        await CreatePublisher().PublishAsync(StoreId, catalog, null, Ct);

        Assert.False(Storage.Files.ContainsKey(Theme("design/choice.json")));
        Assert.False(Storage.Files.ContainsKey(Theme("design/choice.json-draft")));
        Assert.Null((await service.GetSourcesAsync(StoreId, null, Ct)).Choice);
        Assert.Null(JObject.Parse((await CreateSnapshotService().GetPublishedAsync(StoreId, "en-US", Ct)).Content)["design"]);
    }

    [Fact]
    public async Task PublishAsync_ExtensionTheWhitelistRefuses_IsRefusedBeforeAnyWrite()
    {
        var catalog = await SaveCatalogAsync();
        Storage.Files[Theme("design/choice.json")] = ThemeDesignState.SerializeChoice(Name);
        var service = CreateService();
        var sources = await service.SaveSourcesAsync(StoreId, SourcesRequest(), Ct);
        var build = await service.SaveCssAsync(StoreId, CssRequest(sources.SourcesHash), Ct);
        Storage.Written.Clear();

        var exception = await Assert.ThrowsAsync<ThemeValidationException>(() =>
            CreatePublisher(TestServices.FileExtensions(".json-draft")).PublishAsync(StoreId, catalog, null, Ct));

        string[] refused = ["design/sb-acme/meta.json", "design/sb-acme/sources.json", "design/sb-acme/build.json", $"design/published/{build.CssHash}.json"];
        Assert.Equal(refused.Select(ThemeFileExtensions.GetRefusedError).Order(StringComparer.Ordinal), exception.Errors.Order(StringComparer.Ordinal));
        Assert.Empty(Storage.Written);
        Assert.True(Storage.Files.ContainsKey(Theme("design/sb-acme/sources.json-draft")));
        Assert.True(Storage.Files.ContainsKey(Theme("design/sb-acme/build.json-draft")));
    }

    [Theory]
    [InlineData("design/sb-acme/sources.json")]
    [InlineData("design/sb-acme/build.json")]
    public async Task PublishAsync_WriteOfTheDesignStopsHalfway_KeepsTheLiveDesignAndItsDrafts(string file)
    {
        var catalog = await SaveCatalogAsync();
        var service = CreateService();
        var sources = await service.SaveSourcesAsync(StoreId, SourcesRequest(), Ct);
        await service.SaveCssAsync(StoreId, CssRequest(sources.SourcesHash), Ct);
        var publisher = CreatePublisher();
        await publisher.PublishAsync(StoreId, catalog, null, Ct);
        const string newCss = """@layer theme { html[data-design="sb-acme"] { color: blue; } }""";
        sources = await service.SaveSourcesAsync(StoreId, SourcesRequest(sources.SourcesHash, "$a: 1;"), Ct);
        await service.SaveCssAsync(StoreId, CssRequest(sources.SourcesHash, css: newCss), Ct);
        var before = GetDesignFiles();
        var cut = false;
        Storage.CutWrite = path => !cut && path == Theme(file) && (cut = true);

        await Assert.ThrowsAsync<IOException>(() => publisher.PublishAsync(StoreId, catalog, null, Ct));

        Assert.Equal(before, GetDesignFiles());
        Assert.Equal(1, (await publisher.GetStatusAsync(StoreId, Ct)).Publication);

        await publisher.PublishAsync(StoreId, catalog, null, Ct);
        Assert.Contains("color: blue", Storage.Files[Theme("design/sb-acme/build.json")], StringComparison.Ordinal);
    }

    [Fact]
    public async Task PublishAsync_DeletedDesign_RemovesItsFolderAndKeepsTheOthers()
    {
        var catalog = await SaveCatalogAsync();
        var service = CreateService();
        var kept = await service.CreateAsync(StoreId, new ThemeDesignCreateRequest { Base = "soft", Title = "Kept" }, Ct);
        await service.SaveCssAsync(StoreId, CssRequest(kept.SourcesHash, css: Css.Replace(Name, kept.Name, StringComparison.Ordinal)), Ct);
        var gone = await service.CreateAsync(StoreId, new ThemeDesignCreateRequest { Base = "soft", Title = "Gone" }, Ct);
        await service.SaveChoiceAsync(StoreId, new ThemeDesignChoiceSaveRequest { Name = "sb-kept" }, Ct);
        await CreatePublisher().PublishAsync(StoreId, catalog, null, Ct);
        Assert.True(Storage.Files.ContainsKey(Theme("design/sb-gone/sources.json")));

        var deleted = await service.DeleteAsync(StoreId, "sb-gone", gone.SourcesHash, dryRun: false, Ct);
        Assert.Equal(("sb-gone", "sb-kept", "sb-gone"), (deleted.Name, deleted.Choice, deleted.Deleted.Name));
        await CreatePublisher().PublishAsync(StoreId, catalog, null, Ct);

        Assert.DoesNotContain(Storage.Files.Keys, x => x.Contains("/design/sb-gone/", StringComparison.Ordinal));
        Assert.True(Storage.Files.ContainsKey(Theme("design/sb-kept/sources.json")));
        Assert.Equal("sb-kept", JObject.Parse(Storage.Files[Theme("design/choice.json")]).Value<string>("name"));
        await Assert.ThrowsAsync<ThemeValidationException>(() => service.RestoreAsync(StoreId, null, dryRun: false, Ct));
    }

    [Theory]
    [InlineData("{\"files\":{\"assets/pre")]
    [InlineData(null)]
    public async Task PublishAsync_OnlyDesignNeverChosen_IsNeitherShownNorHoldsBackTheRest(string damagedSources)
    {
        var catalog = await SaveCatalogAsync();
        var service = CreateService();
        await service.SaveSourcesAsync(StoreId, SourcesRequest(), Ct);
        if (damagedSources != null)
        {
            Storage.Files[Theme("design/sb-acme/sources.json-draft")] = damagedSources;
        }

        await CreatePublisher().PublishAsync(StoreId, catalog, null, Ct);

        Assert.Equal(damagedSources == null, Storage.Files.ContainsKey(Theme("design/sb-acme/sources.json")));
        Assert.Null(JObject.Parse((await CreateSnapshotService().GetPublishedAsync(StoreId, "en-US", Ct)).Content)["design"]);
    }

    [Fact]
    public async Task PublishAsync_ChosenDesignDeleted_ShowsItsBase()
    {
        var catalog = await SaveCatalogAsync();
        var service = CreateService();
        var created = await service.CreateAsync(StoreId, new ThemeDesignCreateRequest { Base = "soft", Title = "Acme" }, Ct);

        var deleted = await service.DeleteAsync(StoreId, null, created.SourcesHash, dryRun: false, Ct);
        Assert.Equal(("soft", "sb-acme"), (deleted.Choice, deleted.Deleted.Name));
        await CreatePublisher().PublishAsync(StoreId, catalog, null, Ct);

        Assert.DoesNotContain(Storage.Files.Keys, x => x.Contains("/design/sb-acme/", StringComparison.Ordinal));
        Assert.Equal("soft", JObject.Parse(Storage.Files[Theme("design/choice.json")]).Value<string>("name"));
        Assert.Equal("soft", JObject.Parse((await CreateSnapshotService().GetPublishedAsync(StoreId, "en-US", Ct)).Content)["design"]!.Value<string>("name"));
    }

    [Fact]
    public async Task PublishAsync_ChosenDesignWithoutABaseDeleted_NeverShowsTheOnlyOneLeft()
    {
        await PutLiveDesignAsync();
        var catalog = await SaveCatalogAsync();
        var service = CreateService();
        await service.CreateAsync(StoreId, new ThemeDesignCreateRequest { CopyOf = Name }, Ct);
        await service.SaveChoiceAsync(StoreId, new ThemeDesignChoiceSaveRequest { Name = Name }, Ct);
        await service.DeleteAsync(StoreId, Name, ThemeDesignFiles.ComputeSourcesHash(Sources), dryRun: false, Ct);

        // the copy is not built, which would refuse its publication were it shown
        await CreatePublisher().PublishAsync(StoreId, catalog, null, Ct);
        await service.CreateAsync(StoreId, new ThemeDesignCreateRequest { Base = "soft", Title = "Next", KeepChoice = true }, Ct);
        await CreatePublisher().PublishAsync(StoreId, catalog, null, Ct);

        Assert.False(Storage.Files.ContainsKey(Theme("design/choice.json")));
        var list = await service.ListAsync(StoreId, Ct);
        Assert.Equal((null, null), (list.Choice.Draft, list.Choice.Live));
        Assert.Null(JObject.Parse((await CreateSnapshotService().GetPublishedAsync(StoreId, "en-US", Ct)).Content)["design"]?.Value<string>("name"));
    }

    [Fact]
    public async Task PublishAsync_DesignDeletedSinceTheStatusReviewed_IsRefusedUntilTheStatusIsReadAgain()
    {
        await PutLiveDesignAsync();
        var catalog = await SaveCatalogAsync();
        var service = CreateService();
        await service.RenameAsync(StoreId, new ThemeDesignRenameRequest { Name = Name, Title = "Acme winter", BaseHash = ThemeDesignFiles.ComputeSourcesHash(Sources) }, Ct);
        var publisher = CreatePublisher();
        var reviewed = await publisher.GetStatusAsync(StoreId, Ct);

        await service.DeleteAsync(StoreId, Name, ThemeDesignFiles.ComputeSourcesHash(Sources), dryRun: false, Ct);

        await Assert.ThrowsAsync<SiteBuilderContentConflictException>(() => publisher.PublishAsync(StoreId, catalog, reviewed.DraftVersions, null, Ct));
        Assert.True(Storage.Files.ContainsKey(Theme("design/sb-acme/sources.json")));
        Assert.Null((await publisher.GetStatusAsync(StoreId, Ct)).Publication);

        await publisher.PublishAsync(StoreId, catalog, (await publisher.GetStatusAsync(StoreId, Ct)).DraftVersions, null, Ct);
        Assert.False(Storage.Files.ContainsKey(Theme("design/sb-acme/sources.json")));
    }

    [Theory]
    [InlineData("design/choice.json-draft")]
    [InlineData("design/sb-other/meta.json-draft")]
    [InlineData("config/palette.json-draft")]
    public async Task GetStatusAsync_Drafts_HaveTheVersionsOfThePublicationWithoutAReadOfTheLiveTheme(string draft)
    {
        var catalog = await SaveCatalogAsync();
        await PutLiveDesignAsync();
        PutLiveOtherDesign();
        Storage.Files[Theme("config/palette.json")] = """{ "color_body_bg": "#ffffff" }""";
        Storage.Files[Theme("config/styles.json")] = "{}";
        Storage.Files[Theme("templates/product.json")] = """{ "content": [] }""";
        Storage.Files[Theme(draft)] = draft.StartsWith("config/", StringComparison.Ordinal)
            ? """{ "color_body_bg": "#fefefe" }"""
            : """{ "name": "sb-acme", "title": "Acme" }""";
        var publisher = CreatePublisher();
        await publisher.GetStatusAsync(StoreId, Ct);
        Storage.Read.Clear();

        var status = await publisher.GetStatusAsync(StoreId, Ct);

        Assert.DoesNotContain(Theme("config/palette.json"), Storage.Read);
        Assert.DoesNotContain(Theme("config/styles.json"), Storage.Read);
        Assert.DoesNotContain(Theme("templates/product.json"), Storage.Read);
        Assert.Equal(!draft.StartsWith("design/", StringComparison.Ordinal), !Storage.Read.Contains(Theme("design/sb-other/sources.json")));
        Assert.Equal((await publisher.PreviewPublishAsync(StoreId, catalog, Ct)).Drafts.ToDictionary(x => x.Path, x => x.ETag), status.DraftVersions);
        Assert.Single(status.DraftVersions);
    }

    [Fact]
    public async Task GetStatusAsync_ChosenDesignThatDoesNotReadLive_HasTheVersionsThePublicationAccepts()
    {
        await PutLiveDesignAsync();
        PutLiveOtherDesign();
        Storage.Files[Theme("design/choice.json")] = ThemeDesignState.SerializeChoice("sb-other");
        Storage.Files[Theme("design/sb-other/meta.json")] = ThemeDesignState.SerializeMeta("Other", "soft", "2026-12-01T00:00:00.000Z");
        Storage.Files[Theme("design/sb-other/sources.json")] = "{}";
        Storage.Files[Theme("config/palette.json-draft")] = """{ "color_body_bg": "#ffffff" }""";
        var catalog = await SaveCatalogAsync();
        var publisher = CreatePublisher();

        var status = await publisher.GetStatusAsync(StoreId, Ct);

        // refused for the design, not for the versions
        var exception = await Assert.ThrowsAsync<ThemeValidationException>(() =>
            publisher.PublishAsync(StoreId, catalog, status.DraftVersions, null, Ct));
        Assert.Contains("design/sb-other/sources.json", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task PreviewPublishAsync_ExtensionTheWhitelistRefuses_IsRefusedAsThePublicationIs()
    {
        var catalog = await SaveCatalogAsync();
        var service = CreateService();
        var sources = await service.SaveSourcesAsync(StoreId, SourcesRequest(), Ct);
        await service.SaveCssAsync(StoreId, CssRequest(sources.SourcesHash), Ct);
        var publisher = CreatePublisher(TestServices.FileExtensions(".json-draft"));

        var preview = await Assert.ThrowsAsync<ThemeValidationException>(() => publisher.PreviewPublishAsync(StoreId, catalog, Ct));
        var publication = await Assert.ThrowsAsync<ThemeValidationException>(() => publisher.PublishAsync(StoreId, catalog, null, Ct));

        Assert.Equal(publication.Errors, preview.Errors);
    }

    [Fact]
    public async Task PublishAsync_ProjectsOwnCssValidator_ChecksThePublicationAsTheSave()
    {
        var catalog = await SaveCatalogAsync();
        Storage.Files[Theme("design/choice.json")] = ThemeDesignState.SerializeChoice(Name);
        var validator = new ThemeCssValidatorOfAProject();
        var service = CreateService(cssValidator: validator);
        var sources = await service.SaveSourcesAsync(StoreId, SourcesRequest(), Ct);
        await service.SaveCssAsync(StoreId, CssRequest(sources.SourcesHash), Ct);
        Assert.Equal([Css], validator.Checked);

        validator.Error = "refused by the project";
        var exception = await Assert.ThrowsAsync<ThemeValidationException>(() =>
            CreatePublisher(TestServices.FileExtensions(), validator).PublishAsync(StoreId, catalog, null, Ct));

        Assert.Equal(["design: the theme's CSS: refused by the project"], exception.Errors);
    }

    [Fact]
    public async Task PublishAsync_WriteOfADesignFails_IsFinishedByTheNextPublication()
    {
        var catalog = await SaveCatalogAsync();
        var service = CreateService();
        var sources = await service.SaveSourcesAsync(StoreId, SourcesRequest(), Ct);
        await service.SaveCssAsync(StoreId, CssRequest(sources.SourcesHash), Ct);
        var build = Theme("design/sb-acme/build.json");
        Storage.BeforeWrite = path =>
        {
            if (path == build)
            {
                throw new IOException("The disk is full.");
            }
        };

        await Assert.ThrowsAsync<IOException>(() => CreatePublisher().PublishAsync(StoreId, catalog, null, Ct));
        Assert.True(Storage.Files.ContainsKey(build + "-draft"));

        Storage.BeforeWrite = null;
        await CreatePublisher().PublishAsync(StoreId, catalog, null, Ct);

        Assert.True(Storage.Files.ContainsKey(build));
        Assert.DoesNotContain(Storage.Files.Keys, x => x.EndsWith("-draft", StringComparison.Ordinal));
    }

    [Fact]
    public async Task PublishAsync_DesignNotBuiltWithAWrongStyle_NamesBoth()
    {
        var catalog = await new SchemaCatalogService(StorageFactory).SaveAsync(StoreId,
            """{ "hash": "abc12345", "sections": {}, "blocks": {}, "shared": {}, "styleTokens": { "vc_radius": { "type": "length" } }, "theme": { "frontendVersion": "2.40.0", "designs": ["soft"] } }""",
            Ct);
        var request = SourcesRequest();
        request.Files["designs/sb-acme/styles.json"] = """{ "tokens": { "vc_made_up": "4px" } }""";
        await CreateService().SaveSourcesAsync(StoreId, request, Ct);
        await CreateService().SaveChoiceAsync(StoreId, new ThemeDesignChoiceSaveRequest { Name = Name }, Ct);

        var exception = await Assert.ThrowsAsync<ThemeValidationException>(() => CreatePublisher().PublishAsync(StoreId, catalog, null, Ct));

        Assert.Contains(exception.Errors, x => x.Contains("is not built", StringComparison.Ordinal));
        Assert.Contains(exception.Errors, x => x.Contains("vc_made_up", StringComparison.Ordinal));
    }

    [Fact]
    public async Task GetStatusAsync_WithoutDraftVersions_ListsTheDraftsAndReadsNoDesign()
    {
        await PutLiveDesignAsync();
        await CreateService().RenameAsync(StoreId, new ThemeDesignRenameRequest { Name = Name, Title = "Acme winter", BaseHash = ThemeDesignFiles.ComputeSourcesHash(Sources) }, Ct);
        var publisher = CreatePublisher();
        Storage.Read.Clear();

        var status = await publisher.GetStatusAsync(StoreId, includeDraftVersions: false, Ct);

        Assert.NotEmpty(status.Drafts);
        Assert.Empty(status.DraftVersions ?? new Dictionary<string, string>());
        Assert.DoesNotContain(Storage.Read, x => x.Contains("/design/", StringComparison.Ordinal));
    }

    [Fact]
    public async Task RemoveAsync_FileThatIsGone_RemovesTheOthers()
    {
        var storage = await OpenThemeAsync();
        await storage.WriteAsync(ThemeStorage.PaletteFile, "{}");
        Storage.Removed.Clear();

        await storage.RemoveAsync([ThemeStorage.StylesFile, ThemeStorage.PaletteFile]);
        await storage.RemoveAsync([ThemeStorage.PaletteFile]);

        Assert.Equal([Theme(ThemeStorage.PaletteFile)], Storage.Removed);
    }

    // the design's own files and drafts, without the CSS published by its hash, which no snapshot names after a failure
    private SortedDictionary<string, string> GetDesignFiles() =>
        new(Storage.Files.Where(x => x.Key.StartsWith(Theme("design/sb-acme/"), StringComparison.Ordinal)).ToDictionary(), StringComparer.Ordinal);

    private ThemePublisher CreatePublisher() => CreatePublisher(TestServices.FileExtensions());

    private ThemePublisher CreatePublisher(IFileExtensionService fileExtensions, ThemeCssValidator cssValidator = null) =>
        new(StorageFactory, TestServices.ThemeSnapshotBuilder(), new ThemeValidator(), Stores, new SchemaCatalogService(StorageFactory), Lock, Storage,
            new NoContentHistory(), Options.Create(new ThemeSnapshotOptions()), NullLogger<ThemePublisher>.Instance, new SiteBuilderContentGuard(),
            new ThemePaletteService(), TestServices.CustomSectionValidator(), new TestServices.NoTemplatePageReferences(), () => TestServices.CustomSectionUrlPolicy(),
            fileExtensions, cssValidator ?? TestServices.ThemeCssValidator());

    private ThemeSnapshotService CreateSnapshotService() =>
        new(Stores, StorageFactory, CreatePublisher(), Cache, Options.Create(new ThemeSnapshotOptions()));

    private sealed class ThemeCssValidatorOfAProject() : ThemeCssValidator(TestServices.CustomSectionUrlPolicy())
    {
        public List<string> Checked { get; } = [];

        public string Error { get; set; }

        public override IList<string> Validate(string css, string name)
        {
            Checked.Add(css);

            return Error == null ? [] : [Error];
        }
    }
}
