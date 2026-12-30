using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Moq;
using Newtonsoft.Json.Linq;
using VirtoCommerce.Platform.Core.Settings;
using VirtoCommerce.SiteBuilder.Core;
using VirtoCommerce.SiteBuilder.Core.Events;
using VirtoCommerce.SiteBuilder.Core.Models;
using VirtoCommerce.SiteBuilder.Core.Theme;
using VirtoCommerce.SiteBuilder.Data.Theme;
using VirtoCommerce.StoreModule.Core.Model;
using Xunit;

namespace VirtoCommerce.SiteBuilder.Tests;

/// <summary>A theme's own designs, each kept as three JSON files of its folder: its title, its sources and its build.</summary>
public sealed class ThemeDesignServiceTests() : ThemeDesignTestBase("design-service")
{
    [Fact]
    public async Task SaveSourcesAsync_NewDesign_IsItsMetaAndOneDraftOfTheFolderThatReadsBackWithTheSameHash()
    {
        await OpenThemeAsync();
        var service = CreateService();

        var saved = await service.SaveSourcesAsync(StoreId, SourcesRequest(), Ct);

        Assert.Equal([Theme("design/sb-acme/meta.json-draft"), Theme("design/sb-acme/sources.json-draft")], Storage.Written);
        Assert.False(string.IsNullOrEmpty(JObject.Parse(Storage.Files[Theme("design/sb-acme/meta.json-draft")]).Value<string>("created")));
        var draft = JObject.Parse(Storage.Files[Theme("design/sb-acme/sources.json-draft")]);
        Assert.Equal(Sources, ((JObject)draft["files"]!).Properties().ToDictionary(x => x.Name, x => (string)x.Value));

        var read = await service.GetSourcesAsync(StoreId, null, Ct);
        Assert.Equal(Name, read.Name);
        Assert.Equal(Sources, read.Files);
        Assert.Equal(ThemeDesignFiles.ComputeSourcesHash(Sources), read.SourcesHash);
        Assert.Equal(read.SourcesHash, saved.SourcesHash);
        Assert.True(read.Stale);

        Storage.Written.Clear();
        await service.SaveSourcesAsync(StoreId, SourcesRequest(saved.SourcesHash, "$a: 1;"), Ct);
        Assert.Equal([Theme("design/sb-acme/sources.json-draft")], Storage.Written);
    }

    [Fact]
    public async Task GetDesignCssAsync_BuiltDesign_IsItsLastCssAndNoneForAnother()
    {
        var service = CreateService();
        var sources = await service.SaveSourcesAsync(StoreId, SourcesRequest(), Ct);
        Assert.Null(await service.GetDesignCssAsync(StoreId, "sb-acme", Ct));

        await service.SaveCssAsync(StoreId, CssRequest(sources.SourcesHash), Ct);

        Assert.Equal(Css, await service.GetDesignCssAsync(StoreId, "sb-acme", Ct));
        Assert.Equal(Css, await service.GetDesignCssAsync(StoreId, null, Ct));
        Assert.Null(await service.GetDesignCssAsync(StoreId, "sb-other", Ct));
    }

    [Fact]
    public async Task SaveCssAsync_Css_IsOneDraftWithWhatItWasBuiltFrom()
    {
        var service = CreateService();
        var sources = await service.SaveSourcesAsync(StoreId, SourcesRequest(), Ct);
        Storage.Written.Clear();

        var build = await service.SaveCssAsync(StoreId, CssRequest(sources.SourcesHash), Ct);

        Assert.Equal([Theme("design/sb-acme/build.json-draft")], Storage.Written);
        var draft = JObject.Parse(Storage.Files[Theme("design/sb-acme/build.json-draft")]);
        Assert.Equal(Css, draft.Value<string>("css"));
        Assert.Equal(sources.SourcesHash, draft.Value<string>("sourcesHash"));
        Assert.Equal(ThemeDesignFiles.ComputeHash(Css), draft.Value<string>("cssHash"));
        Assert.Equal(FrontendVersion, draft.Value<string>("builtWith"));
        Assert.Equal(ThemeDesignFiles.ComputeHash(Css), build.CssHash);

        var read = await service.GetSourcesAsync(StoreId, null, Ct);
        Assert.False(read.Stale);
        Assert.Equal(build.CssHash, read.Build.CssHash);
    }

    [Fact]
    public async Task DeleteAsync_LiveDesign_MarksTheDesignDeletedAndKeepsItsFiles()
    {
        await PutLiveDesignAsync();
        var service = CreateService();

        var saved = await service.DeleteAsync(StoreId, null, ThemeDesignFiles.ComputeSourcesHash(Sources), dryRun: false, Ct);

        Assert.Null(saved.Name);
        Assert.Empty(saved.Files);
        Assert.Equal(Name, saved.Deleted.Name);
        Assert.True(JObject.Parse(Storage.Files[Theme("design/sb-acme/meta.json-draft")]).Value<bool>("deleted"));
        // it stays chosen, so a restore shows it again
        Assert.False(Storage.Files.ContainsKey(Theme("design/choice.json-draft")));
        Assert.False(Storage.Files.ContainsKey(Theme("design/sb-acme/sources.json-draft")));
        Assert.True(Storage.Files.ContainsKey(Theme("design/sb-acme/sources.json")));
    }

    [Fact]
    public async Task SaveSourcesAsync_SecondWriteFails_PutsTheFirstDraftBack()
    {
        await PutLiveDesignAsync();
        var draft = ThemeDesignState.SerializeMeta("Acme spring", "soft", "2026-12-01T00:00:00.000Z");
        Storage.Files[Theme("design/sb-acme/meta.json-draft")] = draft;
        Storage.BeforeWrite = path =>
        {
            if (path == Theme("design/sb-acme/sources.json-draft"))
            {
                throw new IOException("The connection drops.");
            }
        };
        var service = CreateService();
        var request = SourcesRequest(ThemeDesignFiles.ComputeSourcesHash(Sources), "$a: 1;");
        request.Title = "Acme summer";

        await Assert.ThrowsAsync<IOException>(() => service.SaveSourcesAsync(StoreId, request, Ct));

        Assert.Equal(draft, Storage.Files[Theme("design/sb-acme/meta.json-draft")]);
        Assert.False(Storage.Files.ContainsKey(Theme("design/sb-acme/sources.json-draft")));
    }

    [Theory]
    [InlineData("soft", "soft", false)]
    [InlineData(Name, Name, false)]
    // a deleted design chosen shows its base
    [InlineData("sb-gone", "soft", false)]
    // nothing chosen is the storefront's default, though the theme has an own design
    [InlineData(null, null, false)]
    public async Task GetChoiceAsync_AnswersAsTheSourcesDo_ReadingOnlyTheDesignsItDependsOn(string chosen, string expected, bool readsAll)
    {
        await PutLiveDesignAsync();
        Storage.Files[Theme("design/sb-gone/meta.json")] = ThemeDesignState.SerializeMeta("Gone", "soft", "2026-12-01T00:00:00.000Z");
        Storage.Files[Theme("design/sb-gone/sources.json")] = ThemeDesignState.SerializeSources(Sources);
        var service = CreateService();
        await service.DeleteAsync(StoreId, "sb-gone", ThemeDesignFiles.ComputeSourcesHash(Sources), dryRun: false, Ct);
        Storage.Files.Remove(Theme("design/choice.json"));
        if (chosen != null)
        {
            Storage.Files[Theme("design/choice.json-draft")] = ThemeDesignState.SerializeChoice(chosen);
        }

        var sources = await service.GetSourcesAsync(StoreId, null, Ct);
        Storage.Read.Clear();

        Assert.Equal(expected, await service.GetChoiceAsync(StoreId, Ct));

        Assert.Equal(expected, sources.Choice);
        var read = new[] { Name, "sb-gone" }.Where(x => Storage.Read.Any(file => file.StartsWith(Theme($"design/{x}/"), StringComparison.Ordinal)));
        Assert.Equal(readsAll ? [Name, "sb-gone"] : new[] { Name, "sb-gone" }.Where(x => x == chosen), read);
    }

    [Fact]
    public async Task GetSourcesAsync_BuildCutShort_ReadsAsNotBuilt()
    {
        var service = CreateService();
        await service.SaveSourcesAsync(StoreId, SourcesRequest(), Ct);
        Storage.Files[Theme("design/sb-acme/build.json-draft")] = "{\"css\":\"@layer theme {";

        var read = await service.GetSourcesAsync(StoreId, null, Ct);

        Assert.Equal(Name, read.Name);
        Assert.Null(read.Build);
        Assert.True(read.Stale);
    }

    [Fact]
    public async Task GetSourcesAsync_SourcesCutShort_ReadsAsNoDesignThatASaveReplaces()
    {
        Storage.Files[Theme("design/sb-acme/sources.json-draft")] = "{\"files\":{\"assets/pre";
        var service = CreateService();

        var read = await service.GetSourcesAsync(StoreId, null, Ct);
        Assert.Null(read.Name);
        Assert.Empty(read.Files);

        var saved = await service.SaveSourcesAsync(StoreId, SourcesRequest(), Ct);
        Assert.Equal(Sources, saved.Files);
    }

    [Theory]
    [InlineData("""{ "fonts": [ { "source": "google", "family": "Fraunces", "weights": [400, 800] }, { "source": "google", "family": "Manrope" } ] }""")]
    [InlineData("""{ "fonts": [ { "source": "file", "family": "Acme", "files": [ { "url": "https://cdn.example/assets/acme.woff2" } ] } ] }""")]
    [InlineData("""{ "fonts": [ { "source": "file", "family": "Acme", "files": [ { "url": "https://x.example/acme.woff2" } ] } ] }""")]
    [InlineData("""{ "fonts": [ { "source": "adobe", "family": "Acme" } ] }""")]
    public void ValidateSources_StylesFonts_PassOrFailAsTheThemesStyles(string styles)
    {
        var files = new Dictionary<string, string>(Sources) { ["designs/sb-acme/styles.json"] = styles };

        var design = CreateService().ValidateSources(Name, files).Select(x => x["designs/sb-acme/styles.json: ".Length..]);
        var theme = TestServices.ContentGuard.GuardThemeFile(ThemeStorage.StylesFile, JToken.Parse(styles), null).Errors
            .Select(x => x[$"{ThemeStorage.StylesFile}: ".Length..]);

        Assert.Equal(theme, design);
    }

    [Fact]
    public void Validate_DesignFileGoogleFonts_Pass()
    {
        var files = new Dictionary<string, string>(Sources)
        {
            ["designs/sb-acme/design.json"] =
                """{ "fonts": ["https://fonts.googleapis.com/css2?family=Fraunces:opsz,wght@9..144,400..800&family=Manrope:wght@400..800&display=swap"] }""",
        };

        Assert.Empty(ThemeDesignValidator.Validate(Name, files));
    }

    [Fact]
    public async Task SaveSourcesAndDeleteAsync_SentAgain_Pass()
    {
        var service = CreateService();
        var first = await service.SaveSourcesAsync(StoreId, SourcesRequest(), Ct);

        var second = await service.SaveSourcesAsync(StoreId, SourcesRequest(), Ct);
        await service.DeleteAsync(StoreId, Name, first.SourcesHash, dryRun: false, Ct);
        Storage.Written.Clear();
        var deleted = await service.DeleteAsync(StoreId, Name, first.SourcesHash, dryRun: false, Ct);

        Assert.Equal(first.SourcesHash, second.SourcesHash);
        Assert.Equal(Name, deleted.Deleted.Name);
        Assert.Empty(Storage.Written);
    }

    [Theory]
    [InlineData("assets/presets/sb-acme.json", "{ // brand\n\"primary\": \"#112233\" }", 1)]
    [InlineData("assets/presets/sb-acme.dark.json", "{\n'primary': '#112233' }", 2)]
    [InlineData("designs/sb-acme/design.json", "{\n\"fonts\": [],\n}", 3)]
    [InlineData("designs/sb-acme/styles.json", "{\n\"shadow\": \"none\", // flat\n}", 2)]
    public void ValidateSources_JsonTheStorefrontCannotRead_NamesTheLine(string path, string content, int line)
    {
        var files = new Dictionary<string, string>(Sources) { [path] = content };

        var error = Assert.Single(CreateService().ValidateSources(Name, files));

        Assert.StartsWith($"{path}: not standard JSON at line {line}:", error);
    }

    [Fact]
    public async Task CreateAsync_TwoDesigns_EachHasItsFolderAndTheLastIsChosen()
    {
        await SaveCatalogAsync();
        var service = CreateService();

        var first = await service.CreateAsync(StoreId, new ThemeDesignCreateRequest { Base = "soft", Title = "Acme spring" }, Ct);
        var second = await service.CreateAsync(StoreId, new ThemeDesignCreateRequest { Base = "soft", Title = "Acme spring" }, Ct);

        Assert.Equal("sb-acme-spring", first.Name);
        Assert.Equal("sb-acme-spring-2", second.Name);
        Assert.Equal("sb-acme-spring-2", second.Choice);
        Assert.Contains("designs/sb-acme-spring-2/index.scss", second.Files.Keys);
        Assert.Contains("html[data-design=\"sb-acme-spring-2\"]", second.Files["designs/sb-acme-spring-2/index.scss"]);
        var meta = JObject.Parse(Storage.Files[Theme("design/sb-acme-spring/meta.json-draft")]);
        Assert.Equal(("Acme spring", "soft"), (meta.Value<string>("title"), meta.Value<string>("base")));

        // with several designs a request that names none is of the one the store shows
        Assert.Equal("sb-acme-spring-2", (await service.GetSourcesAsync(StoreId, null, Ct)).Name);
        var chosen = await service.SaveChoiceAsync(StoreId, new ThemeDesignChoiceSaveRequest { Name = "sb-acme-spring" }, Ct);
        Assert.Equal("sb-acme-spring", chosen.Name);
        Assert.Equal("sb-acme-spring", (await service.GetSourcesAsync(StoreId, null, Ct)).Name);
    }

    [Fact]
    public async Task CreateAsync_FromBuiltIn_TakesTheThemesColorsOverThePresetsAndItsStyles()
    {
        await SaveCatalogAsync();
        var storage = await OpenThemeAsync();
        await storage.WriteAsync(storage.GetDraftPath(ThemeStorage.PaletteFile), """{ "color_primary_500": "#aa0000" }""");
        await storage.WriteAsync(ThemeStorage.PaletteFile, """{ "color_primary_500": "#000000", "color_accent_500": "#00aa00" }""");
        await storage.WriteAsync(ThemeStorage.StylesFile, """{ "tokens": { "vc_radius": "4px" }, "shadow": "none" }""");
        var service = CreateService();

        var created = await service.CreateAsync(StoreId, new ThemeDesignCreateRequest { Base = "soft", Title = "Acme" }, Ct);

        // the draft is what the store shows: the live palette under it is not taken, and the dark preset without a dark palette stays
        var light = JObject.Parse(created.Files["assets/presets/sb-acme.json"]);
        Assert.Equal(("#112233", "#aa0000", (string)null), (light.Value<string>("primary"), light.Value<string>("color_primary_500"), light.Value<string>("color_accent_500")));
        Assert.Equal("""{ "primary": "#445566" }""", created.Files["assets/presets/sb-acme.dark.json"]);
        Assert.True(JToken.DeepEquals(JObject.Parse("""{ "tokens": { "vc_radius": "4px" }, "shadow": "none" }"""),
            JObject.Parse(created.Files["designs/sb-acme/styles.json"])));
    }

    [Fact]
    public void Validate_StylesFile_IsADesignFileOfTheThemesStylesShape()
    {
        var files = new Dictionary<string, string>(Sources) { ["designs/sb-acme/styles.json"] = """{ "tokens": { "vc_radius": "4px" }, "shadow": "none" }""" };
        Assert.Empty(ThemeDesignValidator.Validate(Name, files));

        files["designs/sb-acme/styles.json"] = """{ "shadow": "soft", "colors": {} }""";
        var errors = ThemeDesignValidator.Validate(Name, files);
        Assert.Equal(2, errors.Count);
        Assert.All(errors, x => Assert.StartsWith("designs/sb-acme/styles.json: ", x, StringComparison.Ordinal));

        files["designs/sb-acme/styles.json"] = "[]";
        Assert.Contains("designs/sb-acme/styles.json: not a JSON object", Assert.Single(ThemeDesignValidator.Validate(Name, files)), StringComparison.Ordinal);
        Assert.Null(ThemeDesignFiles.ReadStyles(files, Name));
    }

    [Fact]
    public async Task CreateAsync_AsManyDesignsAsTheStoreKeeps_IsRefused()
    {
        Store.Settings.Add(new ObjectSettingEntry(ModuleConstants.Settings.StoreLevelSettings.DesignLimit) { Value = 1 });
        await SaveCatalogAsync();
        var service = CreateService();
        var created = await service.CreateAsync(StoreId, new ThemeDesignCreateRequest { Base = "soft", Title = "Acme" }, Ct);
        await service.DeleteAsync(StoreId, null, created.SourcesHash, dryRun: false, Ct);
        Storage.Written.Clear();

        var exception = await Assert.ThrowsAsync<ThemeValidationException>(() =>
            service.CreateAsync(StoreId, new ThemeDesignCreateRequest { Base = "soft", Title = "Other" }, Ct));

        Assert.Contains(ModuleConstants.Settings.StoreLevelSettings.DesignLimit.Name, Assert.Single(exception.Errors));
        Assert.Empty(Storage.Written);
    }

    [Fact]
    public async Task CreateAsync_CatalogWithoutExamples_IsRefusedAndWritesNothing()
    {
        await OpenThemeAsync();
        await new SchemaCatalogService(StorageFactory).SaveAsync(StoreId,
            $$"""{ "hash": "abc12345", "sections": {}, "theme": { "designs": ["classic", "soft"], "example": {{Example}} } }""", Ct);
        Storage.Written.Clear();

        var exception = await Assert.ThrowsAsync<ThemeValidationException>(() =>
            CreateService().CreateAsync(StoreId, new ThemeDesignCreateRequest { Base = "soft", Title = "Acme" }, Ct));

        Assert.StartsWith("base: the storefront has no example", Assert.Single(exception.Errors), StringComparison.Ordinal);
        Assert.Empty(Storage.Written);
    }

    [Fact]
    public async Task DeleteAsync_OneOfTwoWithNothingChosen_LeavesTheOtherNotShown()
    {
        await PutLiveDesignAsync();
        await SaveCatalogAsync();
        var service = CreateService();
        var copy = await service.CreateAsync(StoreId, new ThemeDesignCreateRequest { CopyOf = Name }, Ct);
        Storage.Files.Remove(Theme("design/choice.json"));
        Assert.Null((await service.ListAsync(StoreId, Ct)).Choice.Draft);

        await service.DeleteAsync(StoreId, copy.Name, copy.SourcesHash, dryRun: false, Ct);

        Assert.Null((await service.ListAsync(StoreId, Ct)).Choice.Draft);
    }

    [Fact]
    public async Task CreateAsync_KeepChoiceOfTheFirstDesign_LeavesTheStorefrontsDefault()
    {
        await SaveCatalogAsync();
        var service = CreateService();
        var request = new ThemeDesignCreateRequest { Base = "soft", Title = "Acme", KeepChoice = true, DryRun = true };

        Assert.Null((await service.CreateAsync(StoreId, request, Ct)).Choice);
        request.DryRun = false;

        Assert.Null((await service.CreateAsync(StoreId, request, Ct)).Choice);
        Assert.Null((await service.ListAsync(StoreId, Ct)).Choice.Draft);
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("""{"name":"soft"}""", "soft")]
    public async Task SaveSourcesAsync_NewDesign_LeavesWhatWasChosen(string choice, string expected)
    {
        if (choice != null)
        {
            Storage.Files[Theme("design/choice.json")] = choice;
        }

        var service = CreateService();
        var request = SourcesRequest(string.Empty);
        request.DryRun = true;
        var preview = await service.SaveSourcesAsync(StoreId, request, Ct);
        request.DryRun = false;
        var saved = await service.SaveSourcesAsync(StoreId, request, Ct);

        Assert.Equal((expected, expected), (preview.Choice, saved.Choice));
    }

    [Fact]
    public async Task ListAsync_OnlyDesignLiveAndNeverChosen_ShowsTheStorefrontsDefaultInBothAnswers()
    {
        await PutLiveDesignAsync();
        Storage.Files.Remove(Theme("design/choice.json"));
        var service = CreateService();

        var choice = (await service.ListAsync(StoreId, Ct)).Choice;

        Assert.Equal((null, null), (choice.Draft, choice.Live));
        // a request that names no design is still of the only one
        Assert.Equal(Name, (await service.GetSourcesAsync(StoreId, null, Ct)).Name);
    }

    [Fact]
    public async Task RestoreAsync_DeletedDesign_ComesBackChosenAsItWas()
    {
        await PutLiveDesignAsync();
        var service = CreateService();
        await service.DeleteAsync(StoreId, null, ThemeDesignFiles.ComputeSourcesHash(Sources), dryRun: false, Ct);

        var preview = await service.RestoreAsync(StoreId, null, dryRun: true, Ct);
        var restored = await service.RestoreAsync(StoreId, null, dryRun: false, Ct);

        Assert.Equal(Name, preview.Choice);
        Assert.Equal(Name, restored.Name);
        Assert.Equal(Name, restored.Choice);
        Assert.Equal(Sources, restored.Files);
        Assert.Null(restored.Deleted);
        Assert.False(restored.Stale);
    }

    [Fact]
    public async Task ListAsync_LiveDesignAndANewOne_ListsTheBuiltInsAndEachDesignWithWhatTheStoreShows()
    {
        await PutLiveDesignAsync();
        await SaveCatalogAsync();
        var service = CreateService();
        await service.SaveSourcesAsync(StoreId, SourcesRequest(ThemeDesignFiles.ComputeSourcesHash(Sources), "$a: 1;"), Ct);
        await service.CreateAsync(StoreId, new ThemeDesignCreateRequest { Base = "soft", Title = "Acme spring" }, Ct);

        var list = await service.ListAsync(StoreId, Ct);

        Assert.Equal(("sb-acme-spring", Name), (list.Choice.Draft, list.Choice.Live));
        Assert.Equal(50, list.Limit);
        Assert.Equal(["classic", "soft"], list.BuiltIns.Select(x => x.Name));
        var live = Assert.Single(list.Designs, x => x.Name == Name);
        Assert.Equal((ThemeDesignStatus.Changed, true, true), (live.Status, live.IsLive, live.HasDraft));
        var created = Assert.Single(list.Designs, x => x.Name == "sb-acme-spring");
        Assert.Equal((ThemeDesignStatus.New, "Acme spring", "soft", false), (created.Status, created.Title, created.Base, created.IsLive));
    }

    [Fact]
    public async Task ListAsync_ChosenDesignDeleted_NamesItBesideItsBaseUntilItIsRestored()
    {
        await SaveCatalogAsync();
        var service = CreateService();
        var created = await service.CreateAsync(StoreId, new ThemeDesignCreateRequest { Base = "soft", Title = "Acme" }, Ct);

        await service.DeleteAsync(StoreId, Name, created.SourcesHash, dryRun: false, Ct);
        var deleted = (await service.ListAsync(StoreId, Ct)).Choice;
        await service.RestoreAsync(StoreId, Name, dryRun: false, Ct);
        var restored = (await service.ListAsync(StoreId, Ct)).Choice;

        Assert.Equal(("soft", Name), (deleted.Draft, deleted.Deleted));
        Assert.Equal(Name, restored.Draft);
        Assert.Null(restored.Deleted);
    }

    [Theory]
    [InlineData(true, null, true)]
    [InlineData(true, "", true)]
    [InlineData(false, "", true)]
    [InlineData(true, CutShort, false)]
    [InlineData(false, CutShort, false)]
    public async Task ListAsync_CanUndoDelete_IsWhatADeletionAndARestoreDo(bool isLive, string draft, bool expected)
    {
        if (isLive)
        {
            await PutLiveDesignAsync();
        }

        if (draft != null)
        {
            Storage.Files[Theme("design/sb-acme/sources.json-draft")] = draft.Length > 0 ? draft : ThemeDesignState.SerializeSources(Sources);
        }

        await CheckUndoDeleteAsync(expected);
    }

    [Fact]
    public async Task ListAsync_CanUndoDelete_IsFalseForADesignWhoseLiveSourcesDoNotRead()
    {
        await PutLiveDesignAsync();
        Storage.Files[Theme("design/sb-acme/sources.json")] = CutShort;

        await CheckUndoDeleteAsync(expected: false);
    }

    private async Task CheckUndoDeleteAsync(bool expected)
    {
        await SaveCatalogAsync();
        var service = CreateService();
        var design = Assert.Single((await service.ListAsync(StoreId, Ct)).Designs);

        await service.DeleteAsync(StoreId, Name, design.SourcesHash, dryRun: false, Ct);
        // a deleted design is listed only while it can be brought back
        var deleted = (await service.ListAsync(StoreId, Ct)).Designs.Select(x => (x.Deleted, x.CanUndoDelete));
        var error = await Record.ExceptionAsync(() => service.RestoreAsync(StoreId, Name, dryRun: false, Ct));

        Assert.Equal(expected, design.CanUndoDelete);
        Assert.Equal(expected ? [(true, true)] : [], deleted);
        Assert.Equal(expected, error == null);
        Assert.Equal(expected, (await service.GetSourcesAsync(StoreId, Name, Ct)).Files?.Count > 0);
    }

    [Fact]
    public async Task CreateAsync_KeepChoice_LeavesTheStoreShowingTheOnlyDesignItShowed()
    {
        await PutLiveDesignAsync();
        await SaveCatalogAsync();
        var service = CreateService();

        var created = await service.CreateAsync(StoreId, new ThemeDesignCreateRequest { Base = "soft", Title = "Acme spring", KeepChoice = true }, Ct);

        Assert.Equal(("sb-acme-spring", Name), (created.Name, created.Choice));
        Assert.Equal(Name, (await service.ListAsync(StoreId, Ct)).Choice.Draft);
    }

    [Fact]
    public async Task CreateAsync_CopyOf_IsANewFolderUnderItsOwnNameThatLeavesTheChoice()
    {
        await SaveCatalogAsync();
        var service = CreateService();
        await service.CreateAsync(StoreId, new ThemeDesignCreateRequest { Base = "soft", Title = "Acme" }, Ct);

        var copy = await service.CreateAsync(StoreId, new ThemeDesignCreateRequest { CopyOf = Name }, Ct);

        Assert.Equal(("sb-acme-copy", "Acme (copy)", "soft", Name), (copy.Name, copy.Title, copy.Base, copy.Choice));
        Assert.Contains("html[data-design=\"sb-acme-copy\"]", copy.Files["designs/sb-acme-copy/index.scss"]);
        Assert.DoesNotContain(copy.Files.Keys, x => x.Contains("/sb-acme/", StringComparison.Ordinal));
        Assert.True(copy.Stale);
        Assert.Equal(Name, (await service.GetSourcesAsync(StoreId, null, Ct)).Name);
    }

    [Theory]
    [InlineData(52, 52)]
    [InlineData(53, 53)]
    [InlineData(54, 53)]
    public async Task CreateAsync_CopyOfALongTitle_CutsNoCharacterInHalf(int lettersBefore, int lettersKept)
    {
        await SaveCatalogAsync();
        var service = CreateService();
        var title = new string('a', lettersBefore) + "\U0001F3A8" + "bbbb";
        var source = await service.CreateAsync(StoreId, new ThemeDesignCreateRequest { Base = "soft", Title = title }, Ct);

        var copy = await service.CreateAsync(StoreId, new ThemeDesignCreateRequest { CopyOf = source.Name }, Ct);

        Assert.Equal(new string('a', lettersKept) + " (copy)", copy.Title);
    }

    [Fact]
    public async Task CreateAsync_CopyOfDeletedDesign_IsRefusedAndWritesNothing()
    {
        await SaveCatalogAsync();
        var service = CreateService();
        var created = await service.CreateAsync(StoreId, new ThemeDesignCreateRequest { Base = "soft", Title = "Acme" }, Ct);
        await service.DeleteAsync(StoreId, null, created.SourcesHash, dryRun: false, Ct);
        Storage.Written.Clear();

        var exception = await Assert.ThrowsAsync<ThemeValidationException>(() =>
            service.CreateAsync(StoreId, new ThemeDesignCreateRequest { CopyOf = Name, Title = "Other" }, Ct));

        Assert.Contains("bring it back", Assert.Single(exception.Errors), StringComparison.Ordinal);
        Assert.Empty(Storage.Written);
    }

    [Fact]
    public async Task RenameAsync_Design_ChangesTheTitleInItsMetaDraftAndKeepsItsName()
    {
        await PutLiveDesignAsync();
        var service = CreateService();

        var renamed = await service.RenameAsync(StoreId, new ThemeDesignRenameRequest { Name = Name, Title = "  Acme winter ", BaseHash = ThemeDesignFiles.ComputeSourcesHash(Sources) }, Ct);

        Assert.Equal((Name, "Acme winter"), (renamed.Name, renamed.Title));
        Assert.Equal([Theme("design/sb-acme/meta.json-draft")], Storage.Written);
        Assert.Equal(Sources, renamed.Files);
        Assert.False(renamed.Stale);
    }

    [Fact]
    public async Task SaveSourcesAsync_Title_RenamesTheDesignWithItsFiles()
    {
        await PutLiveDesignAsync();
        var service = CreateService();
        var request = SourcesRequest(ThemeDesignFiles.ComputeSourcesHash(Sources), "$a: 1;");
        request.Title = "Acme winter";

        var saved = await service.SaveSourcesAsync(StoreId, request, Ct);

        Assert.Equal((Name, "Acme winter"), (saved.Name, saved.Title));
        Assert.Equal("Acme winter", JObject.Parse(Storage.Files[Theme("design/sb-acme/meta.json-draft")]).Value<string>("title"));
    }

    [Fact]
    public async Task NamedDesign_ReadDeletedAndRestored_LeavesTheOtherAsItWas()
    {
        await SaveCatalogAsync();
        var service = CreateService();
        var created = await service.CreateAsync(StoreId, new ThemeDesignCreateRequest { Base = "soft", Title = "Acme" }, Ct);
        var other = await service.CreateAsync(StoreId, new ThemeDesignCreateRequest { Base = "soft", Title = "Other" }, Ct);

        Assert.Equal(("Acme", "sb-other"), ((await service.GetSourcesAsync(StoreId, Name, Ct)).Title, other.Choice));
        Assert.Null((await service.GetSourcesAsync(StoreId, "sb-none", Ct)).Name);

        var deleted = await service.DeleteAsync(StoreId, Name, created.SourcesHash, dryRun: false, Ct);
        Assert.Equal(Name, deleted.Deleted.Name);
        Assert.Equal("sb-other", deleted.Choice);
        await Assert.ThrowsAsync<ThemeValidationException>(() =>
            service.SaveCssAsync(StoreId, new ThemeDesignCssSaveRequest { Name = Name, Css = Css, SourcesHash = deleted.SourcesHash, BuiltWith = FrontendVersion }, Ct));

        var restored = await service.RestoreAsync(StoreId, Name, dryRun: false, Ct);
        Assert.Equal((Name, "sb-other"), (restored.Name, restored.Choice));
        Assert.Null(restored.Deleted);
        Assert.All((await service.ListAsync(StoreId, Ct)).Designs, x => Assert.False(x.Deleted));
    }

    [Fact]
    public async Task ResetLookAsync_LiveDesign_TakesBackEveryFileAndItsCssAndKeepsItsTitle()
    {
        await PutLiveDesignAsync();
        var service = CreateService();
        var edited = SourcesRequest(ThemeDesignFiles.ComputeSourcesHash(Sources), "$a: 1;");
        edited.Files["assets/presets/sb-acme.json"] = """{ "primary": "#ff0000" }""";
        edited.Files["designs/sb-acme/styles.json"] = """{ "shadow": "none" }""";
        edited.Title = "Acme spring";
        var saved = await service.SaveSourcesAsync(StoreId, edited, Ct);
        await service.SaveCssAsync(StoreId, CssRequest(saved.SourcesHash), Ct);

        await Assert.ThrowsAsync<SiteBuilderContentConflictException>(() => service.ResetLookAsync(StoreId, Name, "other", dryRun: false, Ct));
        var reset = await service.ResetLookAsync(StoreId, Name, saved.SourcesHash, dryRun: false, Ct);

        Assert.Equal(Sources, reset.Files);
        Assert.Equal(reset.SourcesHash, (await service.ResetLookAsync(StoreId, Name, saved.SourcesHash, dryRun: false, Ct)).SourcesHash);
        Assert.Equal(("Acme spring", false), (reset.Title, reset.Stale));
        Assert.False(Storage.Files.ContainsKey(Theme("design/sb-acme/sources.json-draft")));
        Assert.False(Storage.Files.ContainsKey(Theme("design/sb-acme/build.json-draft")));
    }

    [Fact]
    public async Task ResetLookAsync_DesignNeverPublished_IsRefused()
    {
        var service = CreateService();
        var saved = await service.SaveSourcesAsync(StoreId, SourcesRequest(), Ct);

        await Assert.ThrowsAsync<ThemeValidationException>(() => service.ResetLookAsync(StoreId, Name, saved.SourcesHash, dryRun: false, Ct));
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData(null)]
    public async Task SaveChoiceAsync_EmptyName_IsTheStorefrontsDefaultAndNeedsNoCatalog(string name)
    {
        await PutLiveDesignAsync();
        Storage.Files[Theme("design/choice.json")] = ThemeDesignState.SerializeChoice("soft");
        var service = CreateService();
        Storage.Written.Clear();

        var preview = await service.SaveChoiceAsync(StoreId, new ThemeDesignChoiceSaveRequest { Name = name, DryRun = true }, Ct);

        Assert.Empty(Storage.Written);
        Assert.Equal("soft", (await service.GetSourcesAsync(StoreId, null, Ct)).Choice);

        var chosen = await service.SaveChoiceAsync(StoreId, new ThemeDesignChoiceSaveRequest { Name = name }, Ct);

        Assert.Null(chosen.Choice);
        Assert.Equal(Name, chosen.Name);
        Assert.Equal(JObject.FromObject(chosen).ToString(), JObject.FromObject(preview).ToString());
        Assert.Null((await service.GetSourcesAsync(StoreId, null, Ct)).Choice);
        Assert.True(ThemeTemplateDeletion.IsTombstone(Storage.Files[Theme("design/choice.json-draft")]));
        Assert.True(Storage.Files.ContainsKey(Theme("design/choice.json")));
    }

    [Fact]
    public async Task SaveChoiceAsync_EmptyNameOverAChoiceNeverPublished_LeavesNoDraft()
    {
        Storage.Files[Theme("design/choice.json-draft")] = ThemeDesignState.SerializeChoice("soft");

        var chosen = await CreateService().SaveChoiceAsync(StoreId, new ThemeDesignChoiceSaveRequest { Name = string.Empty }, Ct);

        Assert.Null(chosen.Choice);
        Assert.False(Storage.Files.ContainsKey(Theme("design/choice.json-draft")));
    }

    [Fact]
    public async Task ListDraftsAsync_SeveralDesigns_ListsTheirFoldersAtOnce()
    {
        var listed = new List<string>();
        var folder = new TaskCompletionSource<IList<string>>();
        var storage = new Mock<IThemeStorage>();
        storage.Setup(x => x.GetDraftPath(It.IsAny<string>())).Returns((string file) => $"{file}-draft");
        storage.Setup(x => x.ListFoldersAsync(ThemeStorage.DesignFolder)).ReturnsAsync(["sb-b", "sb-a"]);
        storage.Setup(x => x.ListFilesAsync(ThemeStorage.DesignFolder)).ReturnsAsync([]);
        storage.Setup(x => x.ListFilesAsync(It.Is<string>(path => path != ThemeStorage.DesignFolder)))
            .Returns((string path) =>
            {
                listed.Add(path);
                return folder.Task;
            });

        var drafts = ThemeDesigns.ListDraftsAsync(storage.Object);

        Assert.Equal([ThemeDesignFiles.GetFolder("sb-a"), ThemeDesignFiles.GetFolder("sb-b")], listed);

        folder.SetResult(["meta.json-draft"]);

        Assert.Equal([ThemeDesignFiles.GetMetaFile("sb-a"), ThemeDesignFiles.GetMetaFile("sb-b")], await drafts);
    }

    [Fact]
    public async Task DryRuns_AnswerWhatTheCallWouldDo_AndWriteNothing()
    {
        await SaveCatalogAsync();
        await PutLiveDesignAsync();
        var service = CreateService();
        var edited = SourcesRequest(ThemeDesignFiles.ComputeSourcesHash(Sources));
        edited.Files["assets/presets/sb-acme.json"] = """{ "primary": "#ff0000" }""";
        var saved = await service.SaveSourcesAsync(StoreId, edited, Ct);
        Storage.Written.Clear();

        var created = await service.CreateAsync(StoreId, new ThemeDesignCreateRequest { Base = "soft", Title = "Acme", DryRun = true }, Ct);
        var copied = await service.CreateAsync(StoreId, new ThemeDesignCreateRequest { CopyOf = Name, DryRun = true }, Ct);
        var chosen = await service.SaveChoiceAsync(StoreId, new ThemeDesignChoiceSaveRequest { Name = "classic", DryRun = true }, Ct);
        var reset = await service.ResetLookAsync(StoreId, Name, saved.SourcesHash, dryRun: true, Ct);

        Assert.Equal(("sb-acme-2", "sb-acme-2", true), (created.Name, created.Choice, created.Stale));
        Assert.NotEqual(Name, copied.Name);
        Assert.Equal("classic", chosen.Choice);
        Assert.Equal(Sources["assets/presets/sb-acme.json"], reset.Files["assets/presets/sb-acme.json"]);
        Assert.Empty(Storage.Written);

        await service.DeleteAsync(StoreId, Name, saved.SourcesHash, dryRun: false, Ct);
        Storage.Written.Clear();

        Assert.Equal(Name, (await service.RestoreAsync(StoreId, Name, dryRun: true, Ct)).Name);
        Assert.Empty(Storage.Written);
        Assert.Equal(Name, (await service.GetSourcesAsync(StoreId, Name, Ct)).Deleted.Name);
    }

    [Fact]
    public async Task DryRuns_OfASaveAndARenaming_RefuseWhatTheCallsWould_AndWriteNothing()
    {
        Store.Settings.Add(new ObjectSettingEntry(ModuleConstants.Settings.StoreLevelSettings.DesignLimit) { Value = 1 });
        await PutLiveDesignAsync();
        var service = CreateService();
        var other = new ThemeDesignSourcesSaveRequest { Name = "sb-other", Files = ThemeDesignFiles.RenameDesign(Sources, Name, "sb-other"), BaseHash = string.Empty, DryRun = true };

        var pastLimit = await Assert.ThrowsAsync<ThemeValidationException>(() => service.SaveSourcesAsync(StoreId, other, Ct));
        Assert.Contains(ModuleConstants.Settings.StoreLevelSettings.DesignLimit.Name, Assert.Single(pastLimit.Errors));

        var edited = SourcesRequest(ThemeDesignFiles.ComputeSourcesHash(Sources), "$a: 1;");
        edited.DryRun = true;
        Assert.True((await service.SaveSourcesAsync(StoreId, edited, Ct)).Stale);
        Assert.Equal("Acme", (await service.RenameAsync(StoreId, new ThemeDesignRenameRequest { Name = Name, Title = "Acme", BaseHash = edited.BaseHash, DryRun = true }, Ct)).Title);
        Assert.Empty(Storage.Written);

        await service.DeleteAsync(StoreId, Name, ThemeDesignFiles.ComputeSourcesHash(Sources), dryRun: false, Ct);
        Storage.Written.Clear();
        await Assert.ThrowsAsync<ThemeValidationException>(() => service.SaveSourcesAsync(StoreId, edited, Ct));
        await Assert.ThrowsAsync<ThemeValidationException>(() =>
            service.RenameAsync(StoreId, new ThemeDesignRenameRequest { Name = Name, Title = "Acme", BaseHash = edited.BaseHash, DryRun = true }, Ct));
        Assert.Empty(Storage.Written);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CreateAsync_CopyWhoseLongerNameTakesAFileOverItsLimit_IsRefusedAndWritesNothing(bool dryRun)
    {
        await SaveCatalogAsync();
        var service = CreateService();
        var rule = """html[data-design="sb-acme"] { color: red; }""";
        await service.SaveSourcesAsync(StoreId, SourcesRequest(tokens: rule + $"/*{new string('x', ThemeDesignFiles.MaxFileSize - rule.Length - 4)}*/"), Ct);
        Storage.Written.Clear();

        var exception = await Assert.ThrowsAsync<ThemeValidationException>(() =>
            service.CreateAsync(StoreId, new ThemeDesignCreateRequest { CopyOf = Name, DryRun = dryRun }, Ct));

        Assert.Contains("designs/sb-sb-acme-copy/_tokens.scss", Assert.Single(exception.Errors), StringComparison.Ordinal);
        Assert.Empty(Storage.Written);
    }

    [Fact]
    public async Task NamedDesign_Read_LooksAtNoOtherDesignsFolder()
    {
        await PutLiveDesignAsync();
        PutLiveOtherDesign();
        var service = CreateService();

        Assert.Equal(Name, (await service.GetSourcesAsync(StoreId, Name, Ct)).Name);
        Assert.Equal(Css, await service.GetDesignCssAsync(StoreId, Name, Ct));

        Assert.False(IsOtherDesignRead());
    }

    [Fact]
    public async Task SaveCssAsync_NamedDesign_LooksAtNoOtherDesignsFolder()
    {
        await PutLiveDesignAsync();
        PutLiveOtherDesign();
        var request = CssRequest(ThemeDesignFiles.ComputeSourcesHash(Sources));
        request.Name = Name;

        await CreateService().SaveCssAsync(StoreId, request, Ct);

        Assert.False(IsOtherDesignRead());
    }

    [Theory]
    [InlineData("save")]
    [InlineData("delete")]
    [InlineData("reset")]
    [InlineData("restore")]
    public async Task AnEditOfOneDesign_StoreWithTwo_DoesNotReadTheOther(string operation)
    {
        await PutLiveDesignAsync();
        PutLiveOtherDesign();
        var hash = ThemeDesignFiles.ComputeSourcesHash(Sources);
        var service = CreateService();

        await (operation switch
        {
            "save" => service.SaveSourcesAsync(StoreId, SourcesRequest(hash, "$a: 1;"), Ct),
            "delete" => service.DeleteAsync(StoreId, Name, hash, dryRun: false, Ct),
            "reset" => service.ResetLookAsync(StoreId, Name, hash, dryRun: false, Ct),
            _ => service.RestoreAsync(StoreId, Name, dryRun: false, Ct),
        });

        Assert.False(IsOtherDesignRead());
    }

    [Fact]
    public async Task RenameAsync_StoreWithTwoDesigns_DoesNotReadTheOther()
    {
        await PutLiveDesignAsync();
        PutLiveOtherDesign();

        await CreateService().RenameAsync(StoreId, new ThemeDesignRenameRequest { Name = Name, Title = "Acme", BaseHash = ThemeDesignFiles.ComputeSourcesHash(Sources) }, Ct);

        Assert.DoesNotContain(Storage.LookedUp, x => x == Theme("design/sb-other/sources.json"));
    }

    [Theory]
    [InlineData("save")]
    [InlineData("delete")]
    [InlineData("choose")]
    [InlineData("create")]
    [InlineData("copy")]
    [InlineData("rename")]
    [InlineData("reset")]
    [InlineData("restore")]
    public async Task DryRun_ExtensionTheWhitelistRefuses_IsRefusedAsTheCallIs(string operation)
    {
        await SaveCatalogAsync();
        await PutLiveDesignAsync();
        var editor = CreateService();
        var hash = (await editor.SaveSourcesAsync(StoreId, SourcesRequest(ThemeDesignFiles.ComputeSourcesHash(Sources), "$a: 1;"), Ct)).SourcesHash;
        if (operation == "restore")
        {
            await editor.DeleteAsync(StoreId, Name, hash, dryRun: false, Ct);
        }

        Storage.Written.Clear();
        var service = CreateService(TestServices.FileExtensions(".json"));

        var dryRun = await Assert.ThrowsAsync<ThemeValidationException>(() => CallAsync(service, operation, hash, dryRun: true));
        var call = await Assert.ThrowsAsync<ThemeValidationException>(() => CallAsync(service, operation, hash, dryRun: false));

        Assert.All(dryRun.Errors, x => Assert.Contains("\".json-draft\"", x, StringComparison.Ordinal));
        Assert.Equal(call.Errors, dryRun.Errors);
        Assert.Empty(Storage.Written);
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData(null, true)]
    [InlineData("0123", false)]
    [InlineData("0123", true)]
    public async Task RenameAsync_NoOrStaleBaseHash_IsRefusedAndWritesNothing(string baseHash, bool dryRun)
    {
        await PutLiveDesignAsync();
        var request = new ThemeDesignRenameRequest { Name = Name, Title = "Acme", BaseHash = baseHash, DryRun = dryRun };

        await AssertVersionRefusedAsync(baseHash, () => CreateService().RenameAsync(StoreId, request, Ct));
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData(null, false)]
    [InlineData("sb-none", true)]
    [InlineData("sb-none", false)]
    public async Task DeleteAsync_DesignThereIsNot_IsRefusedAndWritesNothing(string theme, bool dryRun)
    {
        await OpenThemeAsync();

        await Assert.ThrowsAsync<ThemeValidationException>(() => CreateService().DeleteAsync(StoreId, theme, string.Empty, dryRun, Ct));

        Assert.Empty(Storage.Written);
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public async Task SaveSourcesAsync_NoFiles_IsRefusedAndKeepsTheDesign(bool withEmptyList, bool dryRun)
    {
        await PutLiveDesignAsync();
        var service = CreateService();
        var request = new ThemeDesignSourcesSaveRequest
        {
            Name = Name,
            Files = withEmptyList ? new Dictionary<string, string>() : null,
            BaseHash = ThemeDesignFiles.ComputeSourcesHash(Sources),
            DryRun = dryRun,
        };

        var exception = await Assert.ThrowsAsync<ThemeValidationException>(() => service.SaveSourcesAsync(StoreId, request, Ct));

        Assert.StartsWith("files: missing;", Assert.Single(exception.Errors), StringComparison.Ordinal);
        Assert.Empty(Storage.Written);
        Assert.Equal(Name, (await service.GetSourcesAsync(StoreId, null, Ct)).Name);
    }

    [Theory]
    [InlineData("acme", false)]
    [InlineData("sb-Acme", false)]
    [InlineData("sb-acme/../other", false)]
    [InlineData("sb-Acme", true)]
    public async Task SaveSourcesAsync_BadName_IsRefusedAndWritesNothing(string name, bool dryRun)
    {
        await PutLiveDesignAsync();
        var request = SourcesRequest();
        request.Name = name;
        request.DryRun = dryRun;

        var exception = await Assert.ThrowsAsync<ThemeValidationException>(() => CreateService().SaveSourcesAsync(StoreId, request, Ct));

        Assert.StartsWith($"\"{name}\" is not a theme name", Assert.Single(exception.Errors), StringComparison.Ordinal);
        Assert.Empty(Storage.Written);
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData(null, true)]
    [InlineData("0123", false)]
    [InlineData("0123", true)]
    public async Task SaveSourcesAsync_NoOrStaleBaseHash_IsRefusedAndWritesNothing(string baseHash, bool dryRun)
    {
        await PutLiveDesignAsync();
        var request = SourcesRequest(baseHash, "$a: 1;");
        request.DryRun = dryRun;

        await AssertVersionRefusedAsync(baseHash, () => CreateService().SaveSourcesAsync(StoreId, request, Ct));
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData(null, true)]
    [InlineData("", false)]
    [InlineData("0123", false)]
    [InlineData("0123", true)]
    public async Task DeleteAsync_NoOrStaleBaseHash_IsRefusedAndWritesNothing(string baseHash, bool dryRun)
    {
        await PutLiveDesignAsync();

        await AssertVersionRefusedAsync(baseHash, () => CreateService().DeleteAsync(StoreId, Name, baseHash, dryRun, Ct));
    }

    [Fact]
    public async Task SaveCssAsync_BuiltFromOtherSources_IsAConflictAndWritesNothing()
    {
        await PutLiveDesignAsync();

        await Assert.ThrowsAsync<SiteBuilderContentConflictException>(() =>
            CreateService().SaveCssAsync(StoreId, CssRequest(ThemeDesignFiles.ComputeHash("other sources")), Ct));

        Assert.Empty(Storage.Written);
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData(Name, false)]
    [InlineData(Name, true)]
    [InlineData("classic", true)]
    public async Task DeleteAsync_DryRun_AnswersWhatTheDeletionDoes(string choice, bool withOther)
    {
        await PutLiveDesignAsync();
        if (withOther)
        {
            PutLiveOtherDesign();
        }

        if (choice != null)
        {
            Storage.Files[Theme(ThemeDesignFiles.ChoiceFile)] = ThemeDesignState.SerializeChoice(choice);
        }

        Storage.Files[Theme("design/sb-acme/meta.json")] = ThemeDesignState.SerializeMeta("Acme", "soft", "2026-12-01T00:00:00.000Z");
        var service = CreateService();
        var hash = ThemeDesignFiles.ComputeSourcesHash(Sources);

        var preview = await service.DeleteAsync(StoreId, Name, hash, dryRun: true, Ct);
        Assert.Empty(Storage.Written);

        var deleted = await service.DeleteAsync(StoreId, Name, hash, dryRun: false, Ct);
        Assert.Equal(Name, deleted.Deleted.Name);
        Assert.Equal(JObject.FromObject(deleted).ToString(), JObject.FromObject(preview).ToString());
    }

    [Fact]
    public async Task ResetLookAsync_DryRunThatTakesTheLiveCss_AnswersTheLiveBuild()
    {
        await PutLiveDesignAsync();
        var service = CreateService();
        var saved = await service.SaveSourcesAsync(StoreId, SourcesRequest(ThemeDesignFiles.ComputeSourcesHash(Sources), "$a: 1;"), Ct);
        await service.SaveCssAsync(StoreId, CssRequest(saved.SourcesHash, "9.9.9"), Ct);

        var preview = await service.ResetLookAsync(StoreId, Name, saved.SourcesHash, dryRun: true, Ct);

        Assert.Equal((FrontendVersion, false), (preview.Build.BuiltWith, preview.Stale));
    }

    [Fact]
    public async Task DeleteAsync_BrokenDesignTwice_LeavesItDeletedAndNotToBringBack()
    {
        await OpenThemeAsync();
        Storage.Files[Theme("design/sb-acme/sources.json")] = "{\"files\":{\"assets/pre";
        var service = CreateService();
        await service.DeleteAsync(StoreId, Name, null, dryRun: false, Ct);
        Storage.Written.Clear();

        var again = await service.DeleteAsync(StoreId, Name, null, dryRun: false, Ct);

        Assert.Null(again.Deleted);
        Assert.Empty(Storage.Written);
        await Assert.ThrowsAsync<ThemeValidationException>(() => service.RestoreAsync(StoreId, Name, dryRun: false, Ct));
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("", true)]
    public async Task ResetLookAsync_DraftCutShortOverALiveDesign_TakesTheLiveOneBack(string baseHash, bool isBuildCutShort)
    {
        await PutLiveDesignAsync();
        Storage.Files[Theme("design/sb-acme/sources.json-draft")] = CutShort;
        if (isBuildCutShort)
        {
            Storage.Files[Theme("design/sb-acme/build.json-draft")] = CutShort;
        }

        var service = CreateService();

        var preview = await service.ResetLookAsync(StoreId, Name, baseHash, dryRun: true, Ct);
        Assert.Empty(Storage.Written);
        Assert.Empty(Storage.Removed);
        var reset = await service.ResetLookAsync(StoreId, Name, baseHash, dryRun: false, Ct);

        Assert.Equal(Sources, reset.Files);
        Assert.Equal((Name, false, true), (reset.Name, reset.Stale, reset.IsLive));
        Assert.Equal(JObject.FromObject(reset).ToString(), JObject.FromObject(preview).ToString());
        Assert.DoesNotContain(Storage.Files.Keys, x => x.EndsWith("-draft", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ResetLookAsync_DraftCutShortSinceBaseHash_IsAConflict()
    {
        await PutLiveDesignAsync();
        Storage.Files[Theme("design/sb-acme/sources.json-draft")] = CutShort;

        await Assert.ThrowsAsync<SiteBuilderContentConflictException>(() =>
            CreateService().ResetLookAsync(StoreId, Name, ThemeDesignFiles.ComputeSourcesHash(Sources), dryRun: false, Ct));

        Assert.Empty(Storage.Removed);
    }

    [Theory]
    [InlineData("sources.json-draft", "reset it")]
    [InlineData("sources.json", "delete it")]
    public async Task RenameAsync_DesignCutShort_SaysWhatHelps(string damaged, string expected)
    {
        await PutLiveDesignAsync();
        Storage.Files[Theme($"design/sb-acme/{damaged}")] = CutShort;

        var exception = await Assert.ThrowsAsync<ThemeValidationException>(() =>
            CreateService().RenameAsync(StoreId, new ThemeDesignRenameRequest { Name = Name, Title = "Acme", BaseHash = string.Empty }, Ct));

        Assert.Contains(expected, Assert.Single(exception.Errors), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Designs_StoreIdInAnotherCase_AreReadAndWrittenAtTheStoresOwn()
    {
        await PutLiveDesignAsync();
        var service = CreateService();
        var storeId = StoreId.ToUpperInvariant();
        Assert.NotEqual(StoreId, storeId);
        var catalogHash = await SaveCatalogAsync();
        Storage.Written.Clear();

        Assert.Equal(Name, (await service.GetSourcesAsync(storeId, Name, Ct)).Name);
        Assert.Single((await service.ListAsync(storeId, Ct)).Designs);
        await service.CreateAsync(storeId, new ThemeDesignCreateRequest { CopyOf = Name, Title = "Copy" }, Ct);
        await service.CreateAsync(storeId, new ThemeDesignCreateRequest { Base = "soft", Title = "Fresh", CatalogHash = catalogHash }, Ct);
        await service.SaveChoiceAsync(storeId, new ThemeDesignChoiceSaveRequest { Name = Name }, Ct);
        var saved = await service.SaveSourcesAsync(storeId, SourcesRequest(ThemeDesignFiles.ComputeSourcesHash(Sources), "$a: 1;"), Ct);
        await service.SaveCssAsync(storeId, CssRequest(saved.SourcesHash), Ct);
        var reset = await service.ResetLookAsync(storeId, Name, saved.SourcesHash, dryRun: false, Ct);
        await service.DeleteAsync(storeId, Name, reset.SourcesHash, dryRun: false, Ct);
        await service.RestoreAsync(storeId, Name, dryRun: false, Ct);

        Assert.NotEmpty(Storage.Written);
        Assert.All(Storage.Written, x => Assert.StartsWith(Theme(string.Empty), x, StringComparison.Ordinal));
    }

    [Fact]
    public async Task RenameAsync_StoreIdInAnotherCase_WaitsForTheStoresLock()
    {
        await PutLiveDesignAsync();
        var request = new ThemeDesignRenameRequest { Name = Name, Title = "Acme", BaseHash = ThemeDesignFiles.ComputeSourcesHash(Sources) };
        var held = await Lock.AcquireAsync(ThemeStorage.GetLockResource(StoreId), cancellationToken: Ct);

        var renaming = CreateService().RenameAsync(StoreId.ToUpperInvariant(), request, Ct);
        await Task.WhenAny(Lock.Blocked.Task, renaming);
        await held.DisposeAsync();
        await renaming;

        Assert.True(Lock.Blocked.Task.IsCompleted);
    }

    [Fact]
    public async Task DesignWrites_ChangedDrafts_ArePublishedOnceTheLockIsReleased()
    {
        await PutLiveDesignAsync();
        var isLockFree = new List<bool>();
        Storage.BeforePublish = async () =>
        {
            await using var handle = await Lock.TryAcquireAsync(ThemeStorage.GetLockResource(StoreId), cancellationToken: Ct);
            isLockFree.Add(handle != null);
        };
        var service = CreateService();

        var saved = await service.SaveSourcesAsync(StoreId, SourcesRequest(ThemeDesignFiles.ComputeSourcesHash(Sources), "$a: 1;"), Ct);
        await service.SaveCssAsync(StoreId, CssRequest(saved.SourcesHash), Ct);
        await service.RenameAsync(StoreId, new ThemeDesignRenameRequest { Name = Name, Title = "Acme", BaseHash = saved.SourcesHash }, Ct);
        await service.ResetLookAsync(StoreId, Name, saved.SourcesHash, dryRun: false, Ct);

        Assert.Equal(
            [
                "default/design/sb-acme/sources.json",
                "default/design/sb-acme/build.json",
                "default/design/sb-acme/meta.json",
                "default/design/sb-acme/sources.json default/design/sb-acme/build.json",
            ],
            GetChangedPaths());
        Assert.Equal([true, true, true, true], isLockFree);
    }

    [Fact]
    public async Task DesignWrites_DryRunNoChangeOrFailure_PublishNoEvent()
    {
        await PutLiveDesignAsync();
        var service = CreateService();
        var request = new ThemeDesignRenameRequest { Name = Name, Title = "Acme", BaseHash = ThemeDesignFiles.ComputeSourcesHash(Sources), DryRun = true };

        await service.RenameAsync(StoreId, request, Ct);
        await service.SaveSourcesAsync(StoreId, SourcesRequest(request.BaseHash), Ct);
        request.DryRun = false;
        Storage.BeforeWrite = _ => throw new IOException("The connection drops.");
        await Assert.ThrowsAsync<IOException>(() => service.RenameAsync(StoreId, request, Ct));

        Assert.Empty(GetChangedPaths());
        // the draft that was not made is not removed: a file system throws on a file that is not there
        Assert.Empty(Storage.Removed);
    }

    private const string CutShort = "{\"files\":{\"assets/pre";

    // the paths each event names, as one text
    private List<string> GetChangedPaths() =>
        Storage.Events.OfType<SiteBuilderContentChangedEvent>().Select(x => string.Join(' ', x.ChangedEntries.Select(entry => entry.NewEntry.Path))).ToList();

    private async Task AssertVersionRefusedAsync(string baseHash, Func<Task> call)
    {
        if (baseHash == null)
        {
            await Assert.ThrowsAsync<SiteBuilderContentVersionRequiredException>(call);
        }
        else
        {
            await Assert.ThrowsAsync<SiteBuilderContentConflictException>(call);
        }

        Assert.Empty(Storage.Written);
    }

    private Task<ThemeDesignSources> CallAsync(ThemeDesignService service, string operation, string hash, bool dryRun)
    {
        switch (operation)
        {
            case "save":
                var request = SourcesRequest(hash, "$b: 2;");
                request.DryRun = dryRun;

                return service.SaveSourcesAsync(StoreId, request, Ct);
            case "delete":
                return service.DeleteAsync(StoreId, Name, hash, dryRun, Ct);
            case "choose":
                return service.SaveChoiceAsync(StoreId, new ThemeDesignChoiceSaveRequest { Name = "classic", DryRun = dryRun }, Ct);
            case "create":
                return service.CreateAsync(StoreId, new ThemeDesignCreateRequest { Base = "soft", Title = "Acme", DryRun = dryRun }, Ct);
            case "copy":
                return service.CreateAsync(StoreId, new ThemeDesignCreateRequest { CopyOf = Name, DryRun = dryRun }, Ct);
            case "rename":
                return service.RenameAsync(StoreId, new ThemeDesignRenameRequest { Name = Name, Title = "Acme", BaseHash = hash, DryRun = dryRun }, Ct);
            case "reset":
                return service.ResetLookAsync(StoreId, Name, hash, dryRun, Ct);
            default:
                return service.RestoreAsync(StoreId, Name, dryRun, Ct);
        }
    }
}
