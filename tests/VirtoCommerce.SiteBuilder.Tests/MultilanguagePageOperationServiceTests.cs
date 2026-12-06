using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Moq;
using VirtoCommerce.SiteBuilder.Core;
using VirtoCommerce.SiteBuilder.Core.Models;
using VirtoCommerce.SiteBuilder.Core.Services;
using VirtoCommerce.SiteBuilder.Data.Services;
using VirtoCommerce.Platform.Core.Common;
using Xunit;
using static VirtoCommerce.SiteBuilder.Tests.MultilanguagePageServiceTests;

namespace VirtoCommerce.SiteBuilder.Tests;

[Collection(nameof(MultilanguagePageServiceTests))]
public class MultilanguagePageOperationServiceTests
{
    private const string StoreId = "store";
    private const string Content = """{"settings":{},"content":[]}""";

    private static readonly string TooLongName = new('a', 1025);

    private readonly ClaimsPrincipal _user = new(new ClaimsIdentity([new Claim(ClaimTypes.Name, "alice")], "test"));

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task UpdateAsync_RootOfAnotherUser_IsForbiddenBeforeTheUpdateIsChecked()
    {
        await using var fixture = await Fixture.CreateAsync();
        var root = await fixture.CreateRootAsync();

        var request = new MultilanguagePageSaveOperationRequest { Page = new MultilanguagePage { Id = root.Id, Name = TooLongName, Permalink = "/about-us" } };
        var result = await Operations(fixture, new FakeAuthorizationService("other")).UpdateAsync(request, _user, Ct);

        Assert.Equal(SiteBuilderOperationStatus.Forbidden, result.Status);
    }

    [Fact]
    public async Task CreateAsync_InvalidNameInAStoreOfAnotherUser_IsInvalidAsTheRootIsCheckedFirst()
    {
        await using var fixture = await Fixture.CreateAsync();

        var request = new MultilanguagePageSaveOperationRequest { Page = new MultilanguagePage { StoreId = StoreId, Name = TooLongName, Permalink = "/faq" } };
        var result = await Operations(fixture, new FakeAuthorizationService("other")).CreateAsync(request, _user, Ct);

        Assert.Equal((SiteBuilderOperationStatus.Invalid, SiteBuilderPageName.InvalidMessage), (result.Status, result.Error));
    }

    [Fact]
    public async Task CreateAsync_DryRun_SavesNothing()
    {
        await using var fixture = await Fixture.CreateAsync();

        var request = new MultilanguagePageSaveOperationRequest { Page = new MultilanguagePage { StoreId = StoreId, Name = "FAQ", Permalink = "/faq" }, DryRun = true };
        var result = await Operations(fixture).CreateAsync(request, _user, Ct);

        Assert.Equal((true, false), (result.Succeeded, result.AffectsPublished));
        var change = Assert.Single(result.Preview.Objects);
        Assert.Equal((ModuleConstants.ChangePreview.MultilanguagePage, null), (change.ObjectType, change.ObjectId));
        Assert.Contains(change.Fields, x => x.Name == ModuleConstants.ChangePreview.DefaultCultureName && x.To == "en-US");
        Assert.Empty((await fixture.RootSearch.SearchAsync(new MultilanguagePageSearchCriteria { StoreId = StoreId })).Results);
    }

    [Fact]
    public async Task LinkAsync_DraftOnlyPage_DoesNotAffectPublishedAndTheDryRunLinksNothing()
    {
        await using var fixture = await Fixture.CreateAsync();
        var root = await fixture.CreateRootAsync();
        var landing = await fixture.CreateLanguageAsync(null, "nl-NL", permalink: "/over-ons", draftContent: Content);

        var request = new MultilanguagePageLinkOperationRequest { MultilanguagePageId = root.Id, GroupId = landing.Id, DryRun = true };
        var dryRun = await Operations(fixture).LinkAsync(request, _user, Ct);

        Assert.Equal((true, false), (dryRun.Succeeded, dryRun.AffectsPublished));
        var change = Assert.Single(dryRun.Preview.Objects, x => x.ObjectType == ModuleConstants.ChangePreview.Page);
        Assert.Equal(landing.Id, change.ObjectId);
        Assert.Contains(change.Fields, x => x.Name == ModuleConstants.ChangePreview.MultilanguagePageId && x.From == null && x.To == root.Id);
        Assert.Null((await fixture.LoadGroupAsync(landing.Id)).MultilanguagePageId);
    }

    [Fact]
    public async Task LinkAsync_PublishedPage_AffectsPublishedOnTheDryRunAndTheWrite()
    {
        await using var fixture = await Fixture.CreateAsync();
        var root = await fixture.CreateRootAsync();
        var landing = await fixture.CreateLanguageAsync(null, "nl-NL", permalink: "/over-ons", draftContent: Content);
        await fixture.PublishNewDraftAsync(landing.Id, content: null);

        var request = new MultilanguagePageLinkOperationRequest { MultilanguagePageId = root.Id, GroupId = landing.Id, DryRun = true };
        var dryRun = await Operations(fixture).LinkAsync(request, _user, Ct);
        request.DryRun = false;
        request.ReportImpact = true;
        var linked = await Operations(fixture).LinkAsync(request, _user, Ct);

        Assert.True(dryRun.AffectsPublished);
        Assert.Equal((true, true), (linked.Succeeded, linked.AffectsPublished));
        Assert.Equal(root.Id, (await fixture.LoadGroupAsync(landing.Id)).MultilanguagePageId);
    }

    [Fact]
    public async Task LinkAsync_PageInAnotherLanguageOfTheStore_IsInvalidOnTheDryRunAsOnTheWrite()
    {
        await using var fixture = await Fixture.CreateAsync();
        var root = await fixture.CreateRootAsync();
        var landing = await fixture.CreateLanguageAsync(null, "fr-FR", permalink: "/a-propos");

        var request = new MultilanguagePageLinkOperationRequest { MultilanguagePageId = root.Id, GroupId = landing.Id, DryRun = true };
        var dryRun = await Operations(fixture).LinkAsync(request, _user, Ct);
        request.DryRun = false;
        var linked = await Operations(fixture).LinkAsync(request, _user, Ct);

        Assert.Equal(SiteBuilderOperationStatus.Invalid, dryRun.Status);
        Assert.Equal((dryRun.Status, dryRun.Error), (linked.Status, linked.Error));
    }

    [Fact]
    public async Task ConvertAsync_PublishedPage_AffectsPublishedAndTheDryRunCreatesNoRoot()
    {
        await using var fixture = await Fixture.CreateAsync();
        var landing = await fixture.CreateLanguageAsync(null, "nl-NL", permalink: "/over-ons", draftContent: Content);
        await fixture.PublishNewDraftAsync(landing.Id, content: null);

        var result = await Operations(fixture).ConvertAsync(new MultilanguagePageVersionOperationRequest { GroupId = landing.Id, DryRun = true }, _user, Ct);

        Assert.True(result.AffectsPublished);
        Assert.Equal([ModuleConstants.ChangePreview.MultilanguagePage, ModuleConstants.ChangePreview.Page], result.Preview.Objects.Select(x => x.ObjectType));
        Assert.Empty((await fixture.RootSearch.SearchAsync(new MultilanguagePageSearchCriteria { StoreId = StoreId })).Results);
        Assert.Null((await fixture.LoadGroupAsync(landing.Id)).MultilanguagePageId);
    }

    [Fact]
    public async Task ConvertAsync_DraftOnlyPage_DoesNotAffectPublished()
    {
        await using var fixture = await Fixture.CreateAsync();
        var landing = await fixture.CreateLanguageAsync(null, "nl-NL", permalink: "/over-ons", draftContent: Content);

        var result = await Operations(fixture).ConvertAsync(new MultilanguagePageVersionOperationRequest { GroupId = landing.Id }, _user, Ct);

        Assert.Equal((true, false), (result.Succeeded, result.AffectsPublished));
        Assert.Equal(result.Value.Id, (await fixture.LoadGroupAsync(landing.Id)).MultilanguagePageId);
    }

    [Fact]
    public async Task UpdateAsync_PublishedVersionInheritsTheChange_AffectsPublishedAndTheDryRunChangesNothing()
    {
        await using var fixture = await Fixture.CreateAsync();
        var root = await fixture.CreateRootAsync();
        var version = await fixture.CreateLanguageAsync(root, "en-US", draftContent: Content);
        await fixture.PublishNewDraftAsync(version.Id, content: null);

        var model = root.CloneTyped();
        model.Permalink = "/about";
        var result = await Operations(fixture).UpdateAsync(new MultilanguagePageSaveOperationRequest { Page = model, DryRun = true }, _user, Ct);

        Assert.True(result.AffectsPublished);
        var versionChange = Assert.Single(result.Preview.Objects, x => x.ObjectType == ModuleConstants.ChangePreview.Page);
        Assert.Equal(version.Id, versionChange.ObjectId);
        Assert.Contains(versionChange.Fields, x => x.Name == ModuleConstants.ChangePreview.Permalink && x.From == "/about-us" && x.To == "/about");
        Assert.Equal("/about-us", (await fixture.Roots.GetByIdAsync(root.Id)).Permalink);
        Assert.Equal("/about-us", (await fixture.LoadGroupAsync(version.Id)).Permalink);
    }

    // a published version takes the root's permalink and audience at once, as publishing it would.
    [Fact]
    public async Task UpdateAsync_PublishedVersionMovedOntoAPublishedPagesPermalink_IsAPermalinkConflictAndChangesNothing()
    {
        await using var fixture = await Fixture.CreateAsync();
        var landing = await PublishedLandingAsync(fixture, "/about");
        var root = await fixture.CreateRootAsync();
        var version = await fixture.CreateLanguageAsync(root, "en-US", draftContent: Content);
        await fixture.PublishNewDraftAsync(version.Id, content: null);

        var model = root.CloneTyped();
        model.Permalink = "/about";
        var result = await Operations(fixture).UpdateAsync(new MultilanguagePageSaveOperationRequest { Page = model }, _user, Ct);

        Assert.Equal(SiteBuilderOperationStatus.PermalinkConflict, result.Status);
        Assert.Contains("'Landing'", result.Error);
        Assert.Equal("/about-us", (await fixture.Roots.GetByIdAsync(root.Id)).Permalink);
        Assert.Equal("/about-us", (await fixture.LoadGroupAsync(version.Id)).Permalink);
        Assert.Equal(ModuleConstants.PageStatuses.Published, (await fixture.Groups.GetByIdAsync(landing.Id)).Status);
    }

    [Fact]
    public async Task UpdateAsync_VersionPublishedWhileTheMoveWaits_IsAPermalinkConflictAndChangesNothing()
    {
        await using var fixture = await Fixture.CreateAsync();
        await PublishedLandingAsync(fixture, "/about");
        var root = await fixture.CreateRootAsync();
        var version = await fixture.CreateLanguageAsync(root, "en-US", draftContent: Content);

        // the version's publication holds where it is
        var publication = await fixture.PublishLock.AcquireAsync($"sitebuilder:publish:{StoreId.ToLowerInvariant()}:/about-us", cancellationToken: Ct);
        var model = root.CloneTyped();
        model.Permalink = "/about";
        var saving = Operations(fixture).UpdateAsync(new MultilanguagePageSaveOperationRequest { Page = model }, _user, Ct);
        await Task.WhenAny(fixture.PublishLock.Blocked.Task, saving);
        await fixture.PublishNewDraftAsync(version.Id, content: null);
        publication.Dispose();

        Assert.Equal(SiteBuilderOperationStatus.PermalinkConflict, (await saving).Status);
        Assert.Equal("/about-us", (await fixture.LoadGroupAsync(version.Id)).Permalink);
    }

    [Fact]
    public async Task UpdateAsync_PageOfTheNewPermalinkPublishedWhileTheMoveWaits_IsAPermalinkConflictAndChangesNothing()
    {
        await using var fixture = await Fixture.CreateAsync();
        var landing = await fixture.CreateLanguageAsync(null, "en-US", permalink: "/about", name: "Landing", draftContent: Content);
        landing = await fixture.Groups.GetByIdAsync(landing.Id);
        landing.Visibility = true;
        await fixture.Groups.SaveChangesAsync([landing]);
        var root = await fixture.CreateRootAsync();
        var version = await fixture.CreateLanguageAsync(root, "en-US", draftContent: Content);
        await fixture.PublishNewDraftAsync(version.Id, content: null);

        // the landing's publication holds where the version goes
        var publication = await fixture.PublishLock.AcquireAsync($"sitebuilder:publish:{StoreId.ToLowerInvariant()}:/about", cancellationToken: Ct);
        var model = root.CloneTyped();
        model.Permalink = "/about";
        var saving = Operations(fixture).UpdateAsync(new MultilanguagePageSaveOperationRequest { Page = model }, _user, Ct);
        await Task.WhenAny(fixture.PublishLock.Blocked.Task, saving);
        await fixture.PublishNewDraftAsync(landing.Id, content: null);
        publication.Dispose();

        Assert.Equal(SiteBuilderOperationStatus.PermalinkConflict, (await saving).Status);
        Assert.Equal("/about-us", (await fixture.LoadGroupAsync(version.Id)).Permalink);
    }

    [Fact]
    public async Task UpdateAsync_VersionMovedWhileTheMoveWaits_IsAConflictAndChangesNothing()
    {
        await using var fixture = await Fixture.CreateAsync();
        var root = await fixture.CreateRootAsync();
        var version = await fixture.CreateLanguageAsync(root, "en-US", draftContent: Content);

        // the version's publication holds where it was, and another save of the root moves it meanwhile
        var publication = await fixture.PublishLock.AcquireAsync($"sitebuilder:publish:{StoreId.ToLowerInvariant()}:/about-us", cancellationToken: Ct);
        var model = root.CloneTyped();
        model.Permalink = "/about";
        var saving = Operations(fixture).UpdateAsync(new MultilanguagePageSaveOperationRequest { Page = model }, _user, Ct);
        await Task.WhenAny(fixture.PublishLock.Blocked.Task, saving);
        var moved = await fixture.Roots.GetByIdAsync(root.Id);
        moved.Permalink = "/faq";
        await fixture.Roots.SaveChangesAsync([moved]);
        publication.Dispose();

        Assert.Equal(SiteBuilderOperationStatus.Conflict, (await saving).Status);
        Assert.Equal("/faq", (await fixture.LoadGroupAsync(version.Id)).Permalink);
        Assert.Equal("/faq", (await fixture.Roots.GetByIdAsync(root.Id)).Permalink);
    }

    [Fact]
    public async Task UpdateAsync_PublishedVersionWidenedOntoAPublishedPage_IsAPermalinkConflict()
    {
        await using var fixture = await Fixture.CreateAsync();
        var root = await fixture.CreateRootAsync();
        root.Visibility = false;
        await fixture.Roots.SaveChangesAsync([root]);
        await PublishedLandingAsync(fixture, "/about-us");
        var version = await fixture.CreateLanguageAsync(root, "en-US", draftContent: Content);
        await fixture.PublishNewDraftAsync(version.Id, content: null);

        // registered users only, beside a public page: both are shown, so no conflict until the version goes public too
        var model = (await fixture.Roots.GetByIdAsync(root.Id)).CloneTyped();
        model.Visibility = true;
        var result = await Operations(fixture).UpdateAsync(new MultilanguagePageSaveOperationRequest { Page = model }, _user, Ct);

        Assert.Equal(SiteBuilderOperationStatus.PermalinkConflict, result.Status);
        Assert.False((await fixture.LoadGroupAsync(version.Id)).Visibility);
    }

    [Fact]
    public async Task UpdateAsync_PublishedVersionThatKeepsItsOwnPermalink_IsSavedBesideTheOtherPage()
    {
        await using var fixture = await Fixture.CreateAsync();
        await PublishedLandingAsync(fixture, "/about");
        var root = await fixture.CreateRootAsync();
        var version = await fixture.CreateLanguageAsync(root, "en-US", permalink: "/about-en", overriddenFields: "Permalink", draftContent: Content);
        await fixture.PublishNewDraftAsync(version.Id, content: null);

        var model = root.CloneTyped();
        model.Permalink = "/about";
        var result = await Operations(fixture).UpdateAsync(new MultilanguagePageSaveOperationRequest { Page = model }, _user, Ct);

        Assert.True(result.Succeeded, result.Error);
        Assert.Equal("/about", (await fixture.Roots.GetByIdAsync(root.Id)).Permalink);
        Assert.Equal("/about-en", (await fixture.LoadGroupAsync(version.Id)).Permalink);
    }

    [Fact]
    public async Task UpdateAsync_DryRunMovingAPublishedVersionOntoAPublishedPage_IsRefusedAsTheSaveIs()
    {
        await using var fixture = await Fixture.CreateAsync();
        await PublishedLandingAsync(fixture, "/about");
        var root = await fixture.CreateRootAsync();
        var version = await fixture.CreateLanguageAsync(root, "en-US", draftContent: Content);
        await fixture.PublishNewDraftAsync(version.Id, content: null);

        var model = root.CloneTyped();
        model.Permalink = "/about";
        var result = await Operations(fixture).UpdateAsync(new MultilanguagePageSaveOperationRequest { Page = model, DryRun = true }, _user, Ct);

        Assert.Equal(SiteBuilderOperationStatus.PermalinkConflict, result.Status);
        Assert.Contains("'Landing'", result.Error);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ResetOverridesAsync_PublishedVersionResetOntoAPublishedPagesPermalink_IsAPermalinkConflictAndChangesNothing(bool dryRun)
    {
        await using var fixture = await Fixture.CreateAsync();
        var landing = await PublishedLandingAsync(fixture, "/about-us");
        var root = await fixture.CreateRootAsync();
        var version = await fixture.CreateLanguageAsync(root, "en-US", permalink: "/about-en", overriddenFields: "Permalink", draftContent: Content);
        await fixture.PublishNewDraftAsync(version.Id, content: null);

        var result = await Operations(fixture).ResetOverridesAsync(new MultilanguagePageResetOverridesOperationRequest
        {
            MultilanguagePageId = root.Id,
            Fields = ["permalink"],
            DryRun = dryRun,
        }, _user, Ct);

        Assert.Equal(SiteBuilderOperationStatus.PermalinkConflict, result.Status);
        Assert.Contains("'Landing'", result.Error);
        Assert.Equal("/about-en", (await fixture.LoadGroupAsync(version.Id)).Permalink);
        Assert.Equal(ModuleConstants.PageStatuses.Published, (await fixture.Groups.GetByIdAsync(landing.Id)).Status);
    }

    [Fact]
    public async Task UpdateAsync_DraftOnlyVersions_DoNotAffectPublished()
    {
        await using var fixture = await Fixture.CreateAsync();
        var root = await fixture.CreateRootAsync();
        await fixture.CreateLanguageAsync(root, "en-US", draftContent: Content);

        var model = root.CloneTyped();
        model.Permalink = "/about";
        var result = await Operations(fixture).UpdateAsync(new MultilanguagePageSaveOperationRequest { Page = model }, _user, Ct);

        Assert.Equal((true, false), (result.Succeeded, result.AffectsPublished));
        Assert.Equal("/about", (await fixture.Roots.GetByIdAsync(root.Id)).Permalink);
    }

    [Fact]
    public async Task PublishAllAsync_DryRun_ListsTheDraftsAndPublishesNothing()
    {
        await using var fixture = await Fixture.CreateAsync();
        var root = await fixture.CreateRootAsync();
        var english = await fixture.CreateLanguageAsync(root, "en-US", draftContent: Content);
        await fixture.CreateLanguageAsync(root, "nl-NL", permalink: "/over-ons");

        var request = new MultilanguagePagePublishAllOperationRequest { MultilanguagePageId = root.Id, DryRun = true };
        var result = await Operations(fixture).PublishAllAsync(request, _user, Ct);

        Assert.True(result.AffectsPublished);
        var change = Assert.Single(result.Preview.Objects);
        Assert.Equal(english.Id, change.ObjectId);
        Assert.Equal(ModuleConstants.PageStatuses.Draft, (await fixture.Groups.GetByIdAsync(english.Id)).Status);
    }

    [Fact]
    public async Task PublishAllAsync_DryRun_TellsTheVersionOfEachDraft()
    {
        await using var fixture = await Fixture.CreateAsync();
        var root = await fixture.CreateRootAsync();
        var english = await fixture.CreateLanguageAsync(root, "en-US", draftContent: Content);

        var result = await Operations(fixture).PublishAllAsync(new MultilanguagePagePublishAllOperationRequest { MultilanguagePageId = root.Id, DryRun = true }, _user, Ct);

        var current = await fixture.Groups.LoadGroupContentAsync(await fixture.Groups.GetByIdAsync(english.Id), draft: true, Ct);
        Assert.Equal(current.ETag, Assert.Single(result.Preview.Objects).ETag);
    }

    [Fact]
    public async Task PublishAllAsync_TheReviewedDrafts_ArePublished()
    {
        await using var fixture = await Fixture.CreateAsync();
        var root = await fixture.CreateRootAsync();
        var english = await fixture.CreateLanguageAsync(root, "en-US", draftContent: Content);
        var dutch = await fixture.CreateLanguageAsync(root, "nl-NL", permalink: "/over-ons", draftContent: Content);

        var result = await Operations(fixture).PublishAllAsync(await ReviewedAsync(fixture, root), _user, Ct);

        Assert.Equal(["en-US", "nl-NL"], result.Value.ProcessedCultureNames.Order());
        Assert.Equal(ModuleConstants.PageStatuses.Published, (await fixture.Groups.GetByIdAsync(english.Id)).Status);
        Assert.Equal(ModuleConstants.PageStatuses.Published, (await fixture.Groups.GetByIdAsync(dutch.Id)).Status);
    }

    [Fact]
    public async Task PublishAllAsync_DraftChangedSinceTheDryRun_IsAConflictAndPublishesNothing()
    {
        await using var fixture = await Fixture.CreateAsync();
        var root = await fixture.CreateRootAsync();
        var english = await fixture.CreateLanguageAsync(root, "en-US", draftContent: Content);
        var dutch = await fixture.CreateLanguageAsync(root, "nl-NL", permalink: "/over-ons", draftContent: Content);
        var request = await ReviewedAsync(fixture, root);
        var group = await fixture.Groups.GetByIdAsync(dutch.Id);
        var current = await fixture.Groups.LoadGroupContentAsync(group, draft: true, Ct);
        await fixture.Groups.SaveGroupContentAsync(group, MultilanguagePageServiceTests.Content("changed"), current.ETag, Ct);

        var result = await Operations(fixture).PublishAllAsync(request, _user, Ct);

        Assert.Equal((SiteBuilderOperationStatus.Conflict, SiteBuilderContentConflictException.PageChangedMessage), (result.Status, result.Error));
        Assert.Equal(ModuleConstants.PageStatuses.Draft, (await fixture.Groups.GetByIdAsync(english.Id)).Status);
        Assert.Equal(ModuleConstants.PageStatuses.Draft, (await fixture.Groups.GetByIdAsync(dutch.Id)).Status);
    }

    [Fact]
    public async Task PublishAllAsync_DraftAddedSinceTheDryRun_IsAConflictAndPublishesNothing()
    {
        await using var fixture = await Fixture.CreateAsync();
        var root = await fixture.CreateRootAsync();
        var english = await fixture.CreateLanguageAsync(root, "en-US", draftContent: Content);
        var request = await ReviewedAsync(fixture, root);
        await fixture.CreateLanguageAsync(root, "nl-NL", permalink: "/over-ons", draftContent: Content);

        var result = await Operations(fixture).PublishAllAsync(request, _user, Ct);

        Assert.Equal(SiteBuilderOperationStatus.Conflict, result.Status);
        Assert.Equal(ModuleConstants.PageStatuses.Draft, (await fixture.Groups.GetByIdAsync(english.Id)).Status);
    }

    [Fact]
    public async Task PublishAllAsync_SettingsChangedSinceTheDryRun_IsAConflictAndPublishesNothing()
    {
        await using var fixture = await Fixture.CreateAsync();
        var root = await fixture.CreateRootAsync();
        var english = await fixture.CreateLanguageAsync(root, "en-US", draftContent: Content);
        var dutch = await fixture.CreateLanguageAsync(root, "nl-NL", permalink: "/over-ons", draftContent: Content);
        var reviewed = await ReviewedAsync(fixture, root);
        var group = await fixture.Groups.GetByIdAsync(dutch.Id);
        group.UserGroups = "vip";
        await fixture.Groups.SaveChangesAsync([group]);
        // the drafts as they are now, the settings as they were reviewed
        var request = await ReviewedAsync(fixture, root);
        request.ExpectedSettingsVersions = reviewed.ExpectedSettingsVersions;

        var result = await Operations(fixture).PublishAllAsync(request, _user, Ct);

        Assert.Equal((SiteBuilderOperationStatus.Conflict, SiteBuilderContentConflictException.PageChangedMessage), (result.Status, result.Error));
        Assert.Equal(ModuleConstants.PageStatuses.Draft, (await fixture.Groups.GetByIdAsync(english.Id)).Status);
        Assert.Equal(ModuleConstants.PageStatuses.Draft, (await fixture.Groups.GetByIdAsync(dutch.Id)).Status);
    }

    private async Task<MultilanguagePagePublishAllOperationRequest> ReviewedAsync(Fixture fixture, MultilanguagePage root)
    {
        var dryRun = await Operations(fixture).PublishAllAsync(new MultilanguagePagePublishAllOperationRequest { MultilanguagePageId = root.Id, DryRun = true }, _user, Ct);
        var settings = new Dictionary<string, string>();
        foreach (var change in dryRun.Preview.Objects)
        {
            settings[change.ObjectId] = SiteBuilderContentVersion.CreateForGroupSettings(await fixture.Groups.GetByIdAsync(change.ObjectId));
        }

        return new MultilanguagePagePublishAllOperationRequest
        {
            MultilanguagePageId = root.Id,
            ExpectedDraftVersions = dryRun.Preview.Objects.ToDictionary(x => x.ObjectId, x => x.ETag),
            ExpectedSettingsVersions = settings,
        };
    }

    [Fact]
    public async Task PublishAllAsync_NoDrafts_DoesNotAffectPublished()
    {
        await using var fixture = await Fixture.CreateAsync();
        var root = await fixture.CreateRootAsync();
        await fixture.CreateLanguageAsync(root, "nl-NL", permalink: "/over-ons");

        var result = await Operations(fixture).PublishAllAsync(new MultilanguagePagePublishAllOperationRequest { MultilanguagePageId = root.Id }, _user, Ct);

        Assert.Equal((true, false), (result.Succeeded, result.AffectsPublished));
        Assert.Empty(result.Value.ProcessedCultureNames);
    }

    [Fact]
    public async Task UnlinkAsync_DryRunOfAPublishedVersion_AffectsPublishedAndKeepsTheLink()
    {
        await using var fixture = await Fixture.CreateAsync();
        var root = await fixture.CreateRootAsync();
        var version = await fixture.CreateLanguageAsync(root, "en-US", draftContent: Content);
        await fixture.PublishNewDraftAsync(version.Id, content: null);

        var result = await Operations(fixture).UnlinkAsync(new MultilanguagePageVersionOperationRequest { GroupId = version.Id, DryRun = true }, _user, Ct);

        Assert.True(result.AffectsPublished);
        Assert.Equal(root.Id, (await fixture.LoadGroupAsync(version.Id)).MultilanguagePageId);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UnlinkAsync_PublishedVersion_RunsThePreviewOnlyWhenAskedForTheImpact(bool reportImpact)
    {
        await using var fixture = await Fixture.CreateAsync();
        var root = await fixture.CreateRootAsync();
        var version = await fixture.CreateLanguageAsync(root, "en-US", draftContent: Content);
        await fixture.PublishNewDraftAsync(version.Id, content: null);
        var roots = new Mock<IMultilanguagePageService>();
        roots.Setup(x => x.PreviewUnlinkAsync(version.Id, It.IsAny<CancellationToken>()))
            .Returns((string groupId, CancellationToken cancellationToken) => fixture.Roots.PreviewUnlinkAsync(groupId, cancellationToken));
        roots.Setup(x => x.UnlinkAsync(version.Id, It.IsAny<CancellationToken>()))
            .Returns((string groupId, CancellationToken cancellationToken) => fixture.Roots.UnlinkAsync(groupId, cancellationToken));
        var operations = new MultilanguagePageOperationService(new FakeAuthorizationService(StoreId), roots.Object, fixture.Groups, fixture.StoreService);

        var result = await operations.UnlinkAsync(new MultilanguagePageVersionOperationRequest { GroupId = version.Id, ReportImpact = reportImpact }, _user, Ct);

        Assert.Equal((true, reportImpact), (result.Succeeded, result.AffectsPublished));
        roots.Verify(x => x.PreviewUnlinkAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), reportImpact ? Times.Once() : Times.Never());
        Assert.Null((await fixture.LoadGroupAsync(version.Id)).MultilanguagePageId);
    }

    [Fact]
    public async Task MarkUpToDateAsync_TranslationGoneDuringTheWrite_IsNotFound()
    {
        await using var fixture = await Fixture.CreateAsync();
        var root = await fixture.CreateRootAsync();
        var nl = await fixture.CreateLanguageAsync(root, "nl-NL", permalink: "/over-ons");
        var roots = new Mock<IMultilanguagePageService>();
        roots.Setup(x => x.MarkUpToDateAsync(nl.Id, It.IsAny<CancellationToken>())).ThrowsAsync(new KeyNotFoundException($"Page '{nl.Id}' not found."));
        var operations = new MultilanguagePageOperationService(new FakeAuthorizationService(StoreId), roots.Object, fixture.Groups, fixture.StoreService);

        var result = await operations.MarkUpToDateAsync(new MultilanguagePageMarkUpToDateOperationRequest { GroupId = nl.Id }, _user, Ct);

        Assert.Equal(SiteBuilderOperationStatus.NotFound, result.Status);
    }

    [Fact]
    public async Task CloneAsync_DryRun_CopiesNothing()
    {
        await using var fixture = await Fixture.CreateAsync();
        var root = await fixture.CreateRootAsync();
        await fixture.CreateLanguageAsync(root, "en-US", draftContent: Content);

        var result = await Operations(fixture).CloneAsync(new MultilanguagePageOperationRequest { MultilanguagePageId = root.Id, DryRun = true }, _user, Ct);

        Assert.Equal((true, false), (result.Succeeded, result.AffectsPublished));
        Assert.Equal([ModuleConstants.ChangePreview.MultilanguagePage, ModuleConstants.ChangePreview.Page], result.Preview.Objects.Select(x => x.ObjectType));
        Assert.Single((await fixture.RootSearch.SearchAsync(new MultilanguagePageSearchCriteria { StoreId = StoreId })).Results);
    }

    /// <summary>A public page for every visitor in en-US, as a language version of <see cref="Fixture.CreateRootAsync"/> is.</summary>
    private static async Task<GroupedSiteBuilderPage> PublishedLandingAsync(Fixture fixture, string permalink)
    {
        var landing = await fixture.CreateLanguageAsync(null, "en-US", permalink: permalink, name: "Landing", draftContent: Content);
        landing = await fixture.Groups.GetByIdAsync(landing.Id);
        landing.Visibility = true;
        await fixture.Groups.SaveChangesAsync([landing]);
        await fixture.PublishNewDraftAsync(landing.Id, content: null);

        return landing;
    }

    private static MultilanguagePageOperationService Operations(Fixture fixture, IAuthorizationService authorization = null) =>
        new(authorization ?? new FakeAuthorizationService(StoreId), fixture.Roots, fixture.Groups, fixture.StoreService);
}
