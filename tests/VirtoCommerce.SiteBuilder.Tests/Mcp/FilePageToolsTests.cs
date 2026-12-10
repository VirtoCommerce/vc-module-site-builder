using System;
using System.Collections.Generic;
using System.Security.Claims;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Moq;
using VirtoCommerce.MCP.Testing;
using VirtoCommerce.SiteBuilder.Core.GitContent;
using VirtoCommerce.SiteBuilder.Core.Models;
using VirtoCommerce.SiteBuilder.Data.Extensions;
using VirtoCommerce.SiteBuilder.MCP.Services;
using VirtoCommerce.SiteBuilder.MCP.Tools;
using Xunit;
using static VirtoCommerce.SiteBuilder.Tests.Mcp.McpTestContext;
using Permissions = VirtoCommerce.SiteBuilder.Core.ModuleConstants.Security.Permissions;

namespace VirtoCommerce.SiteBuilder.Tests.Mcp;

public sealed class FilePageToolsTests : IAsyncDisposable
{
    private const string Path = "landing/spring.page";
    private const string PageId = "pages/landing/spring.page";
    private const string Published = """{ "settings": { "type": "settings", "name": "Spring" }, "content": [ { "id": "hero", "type": "hero-banner", "title": "Spring" } ] }""";

    private readonly McpTestContext _context = new();

    public FilePageToolsTests()
    {
        _context.SeedFilePage(StoreA, Path, Published);
        _context.SeedFilePage(StoreB, Path, Published);
        _context.PublishStatuses
            .Setup(x => x.GetFilePageStatusAsync(It.IsAny<SiteBuilderFilePageQueryRequest>(), It.IsAny<ClaimsPrincipal>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(SiteBuilderOperationResult.Success(new PagePublishStatus { Published = true, Flow = "git" }));
    }

    public ValueTask DisposeAsync() => _context.DisposeAsync();

    private static McpTestUser StoreAEditor() =>
        McpTestUser.Create("store-a-editor").WithScopedPermission(Permissions.Read, StoreScope, StoreA).WithPermissions(Permissions.Update, Permissions.Publish);

    [Fact]
    public async Task TheReadTool_ReadsAFilePage_WithItsSectionsAndVersion()
    {
        var page = await ReadAsync(Editor(), StoreA);

        Assert.Equal(PageId, page.Id);
        Assert.Equal("draft", page.ContentVersion);
        Assert.Equal("git", page.Flow);
        Assert.Equal("hero", page.Sections[0]!["id"]!.ToString());
        Assert.Equal(FilePages.VersionOf(Published), page.VersionToken);
    }

    [Fact]
    public async Task AFilePage_NeedsItsStore()
    {
        var result = await _context.CallAsync(Editor(), "search_site_pages", new { page_id = PageId });

        Assert.Equal(McpToolCallOutcome.Failed, result.Outcome);
        Assert.Contains("store_id", result.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AFilePageOfAnotherStore_IsForbidden_ToReadAndToEdit()
    {
        var read = await _context.CallAsync(StoreAEditor(), "search_site_pages", new { page_id = PageId, store_id = StoreB });
        var edit = await _context.CallAsync(StoreAEditor(), "edit_page_draft",
            new { page_id = PageId, store_id = StoreB, version_token = FilePages.VersionOf(Published), operations = new[] { SetTitle("Summer") } });

        Assert.Equal(McpToolCallOutcome.Forbidden, read.Outcome);
        Assert.Equal(McpToolCallOutcome.Forbidden, edit.Outcome);
        Assert.Null(_context.ReadFilePage(StoreB, Path, draft: true));
    }

    [Fact]
    public async Task AnEdit_SavesTheDraft_LeavesThePublishedPage_AndAnswersTheNextVersion()
    {
        var edit = (await _context.CallAsync(Editor(), "edit_page_draft",
            new { page_id = PageId, store_id = StoreA, version_token = FilePages.VersionOf(Published), operations = new[] { SetTitle("Summer") } }))
            .EnsureSucceeded().Read<PageDraftEdit>();

        var draft = _context.ReadFilePage(StoreA, Path, draft: true);
        Assert.False(edit.DryRun);
        Assert.Contains("Summer", draft, StringComparison.Ordinal);
        Assert.Equal(Published, _context.ReadFilePage(StoreA, Path));
        Assert.Equal(FilePages.VersionOf(draft), edit.VersionToken);
        Assert.Contains(edit.Changes, x => x.Field == "section hero-banner 'hero': title" && x.To?.ToString() == "Summer");
        Assert.Equal(edit.VersionToken, (await ReadAsync(Editor(), StoreA)).VersionToken);
    }

    [Fact]
    public async Task AnEditThatAddsASectionOfACustomSectionTypeTheThemeLacks_WarnsThatThePageIsPublishedWithoutIt()
    {
        await _context.SeedThemeAsync(StoreA);

        var edit = (await _context.CallAsync(Editor(), "edit_page_draft",
            new { page_id = PageId, store_id = StoreA, version_token = FilePages.VersionOf(Published), operations = new[] { new { op = "add_section", type = "custom-stats" } } }))
            .EnsureSucceeded().Read<PageDraftEdit>();

        var warning = Assert.Single(edit.Warnings, x => x.Contains("(custom-stats)", StringComparison.Ordinal));
        Assert.Contains("it can still be published, but the storefront shows nothing in their place", warning, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnEditThatAddsASection_OnAStoreWhoseStorefrontSentNoSchemaCatalog_IsSaved_AndWarnsThatItStartsWithoutItsDefaults()
    {
        var edit = (await _context.CallAsync(Editor(), "edit_page_draft",
            new { page_id = PageId, store_id = StoreA, version_token = FilePages.VersionOf(Published), operations = new[] { new { op = "add_section", type = "faq" } } }))
            .EnsureSucceeded().Read<PageDraftEdit>();

        Assert.False(edit.DryRun);
        Assert.Contains("\"faq\"", _context.ReadFilePage(StoreA, Path, draft: true), StringComparison.Ordinal);
        Assert.Contains(edit.Warnings, x => x.StartsWith($"The storefront of store '{StoreA}' has not sent its schema catalog yet", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("landing/spring.page", "Hallo")]
    [InlineData("landing/spring.en-US.page", "Hello")]
    public async Task ASectionAdded_StartsWithTheTextOfThePagesLanguage_ElseOfTheStores_AsInTheDesigner(string path, string expected)
    {
        await _context.SeedGreetingAsync(StoreA, "de-DE");
        _context.SeedFilePage(StoreA, path, Published);

        (await _context.CallAsync(Editor(), "edit_page_draft",
            new { page_id = $"pages/{path}", store_id = StoreA, version_token = FilePages.VersionOf(Published), operations = new[] { new { op = "add_section", type = "greeting" } } }))
            .EnsureSucceeded();

        Assert.Equal(expected, JsonNode.Parse(_context.ReadFilePage(StoreA, path, draft: true))!["content"]![1]!["title"]!.GetValue<string>());
    }

    [Fact]
    public async Task ADryRunEdit_WritesNothing()
    {
        var edit = (await _context.CallAsync(Editor(), "edit_page_draft",
            new { page_id = PageId, store_id = StoreA, version_token = FilePages.VersionOf(Published), operations = new[] { SetTitle("Summer") }, dryRun = true }))
            .EnsureSucceeded().Read<PageDraftEdit>();

        Assert.True(edit.DryRun);
        Assert.NotEmpty(edit.Changes);
        Assert.Null(_context.ReadFilePage(StoreA, Path, draft: true));
    }

    [Fact]
    public async Task AnEditOfContentThatChanged_IsRefused()
    {
        _context.SeedFilePage(StoreA, Path, Published.Replace("Spring", "Winter", StringComparison.Ordinal), draft: true);

        var result = await _context.CallAsync(Editor(), "edit_page_draft",
            new { page_id = PageId, store_id = StoreA, version_token = FilePages.VersionOf(Published), operations = new[] { SetTitle("Summer") } });

        Assert.Equal(McpToolCallOutcome.Failed, result.Outcome);
        Assert.Contains("changed since you read it", result.Error, StringComparison.Ordinal);
        Assert.Contains("Winter", _context.ReadFilePage(StoreA, Path, draft: true), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ADraftSavedRightBeforeTheWrite_IsNotOverwritten()
    {
        const string colleague = "colleague's draft";
        _context.BeforeDesignerWrite = () => _context.SeedFilePage(StoreA, Path, Published.Replace("Spring", colleague, StringComparison.Ordinal), draft: true);

        var result = await _context.CallAsync(Editor(), "edit_page_draft",
            new { page_id = PageId, store_id = StoreA, version_token = FilePages.VersionOf(Published), operations = new[] { SetTitle("Summer") } });

        Assert.Equal(McpToolCallOutcome.Failed, result.Outcome);
        Assert.Contains("changed since you read it", result.Error, StringComparison.Ordinal);
        Assert.Contains(colleague, _context.ReadFilePage(StoreA, Path, draft: true), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AFilePage_HoldsNoSharedComponent()
    {
        var result = await _context.CallAsync(Editor(), "edit_page_draft", new
        {
            page_id = PageId,
            store_id = StoreA,
            version_token = FilePages.VersionOf(Published),
            operations = new[] { new { op = "place_shared_component", shared_component_id = "sc1" } },
        });

        Assert.Equal(McpToolCallOutcome.Failed, result.Outcome);
        Assert.Contains("database pages only", result.Error, StringComparison.Ordinal);
    }

    private static McpTestUser Approver() => McpTestUser.Create("approver").WithPermissions(Permissions.Read, Permissions.Publish);

    private static Dictionary<string, object> FilePage(string storeId = StoreA) => new() { ["page_id"] = PageId, ["store_id"] = storeId };

    [Fact]
    public async Task APublish_WaitsForApproval_AndPublishesNothing()
    {
        SetUpPublish(ConflictShipment());

        var call = await _context.ReviewAsync(Publisher(), "publish_page", FilePage());
        var result = await _context.CallAsync(Publisher(), "publish_page", call);

        Assert.Equal(McpToolCallOutcome.PendingApproval, result.Outcome);
        Assert.Contains(result.Read<SiteBuilderChange>().Changes, x => x.Field == "status" && x.To?.ToString() == "Published");
        Assert.Equal(FilePages.VersionOf(Published), ((IDictionary<string, string>)call["expected_versions"])[PageId]);
        VerifyPublished(Times.Never());
    }

    [Fact]
    public async Task APublishDryRun_WarnsOfACustomSectionTypeTheThemeHoldsOnlyAsADraft()
    {
        await _context.SeedThemeAsync(StoreA);
        _context.SeedThemeFile(StoreA, "custom-sections/custom-stats.json", StatsSectionType, draft: true);
        _context.SeedFilePage(StoreA, Path, """{ "settings": { "name": "Spring" }, "content": [ { "id": "s1", "type": "custom-stats" } ] }""", draft: true);
        SetUpPublish(new FilePageShipment { State = GitPublishState.Merged });

        var review = (await _context.CallAsync(Publisher(), "publish_page", new Dictionary<string, object>(FilePage()) { ["dryRun"] = true }))
            .EnsureSucceeded().Read<SiteBuilderChange>();

        var warning = Assert.Single(review.Warnings, x => x.Contains("(custom-stats)", StringComparison.Ordinal));
        Assert.Contains("only as a draft", warning, StringComparison.Ordinal);
        Assert.Contains("publish_theme", warning, StringComparison.Ordinal);
    }

    [Fact]
    public async Task APublishWithoutTheReviewedVersion_IsRefused()
    {
        SetUpPublish(ConflictShipment());

        var result = await _context.CallAsync(Publisher(), "publish_page", FilePage());

        Assert.Equal(McpToolCallOutcome.Failed, result.Outcome);
        Assert.Contains("expected_versions", result.Error, StringComparison.Ordinal);
        VerifyPublished(Times.Never());
    }

    [Fact]
    public async Task ABlobDraftChangedSinceTheReview_IsNotPublished()
    {
        SetUpPublish(new FilePageShipment { State = GitPublishState.Merged });
        var call = await _context.ReviewAsync(Publisher(), "publish_page", FilePage());
        _context.SeedFilePage(StoreA, Path, Published.Replace("Spring", "Autumn", StringComparison.Ordinal), draft: true);

        var result = await _context.CallAsync(Approver(), "publish_page", call, Approved);

        Assert.Equal(McpToolCallOutcome.Failed, result.Outcome);
        Assert.Contains("changed since the dry run", result.Error, StringComparison.Ordinal);
        VerifyPublished(Times.Never());
    }

    [Fact]
    public async Task ABlobPublish_SendsTheReviewedVersion_AndReportsTheOperationsConflict()
    {
        var draft = Published.Replace("Spring", "Summer", StringComparison.Ordinal);
        _context.SeedFilePage(StoreA, Path, draft, draft: true);
        _context.FilePageOperations
            .Setup(x => x.PublishAsync(It.IsAny<FilePagePublishOperationRequest>(), It.IsAny<ClaimsPrincipal>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((FilePagePublishOperationRequest request, ClaimsPrincipal _, CancellationToken _) =>
            {
                if (request.DryRun)
                {
                    return SiteBuilderOperationResult.DryRun<FilePageShipment>(Preview("status", "Draft", "Published"));
                }

                // a colleague's save lands after the tool read the draft, before the operation reads it again
                _context.SeedFilePage(StoreA, Path, draft.Replace("Summer", "Autumn", StringComparison.Ordinal), draft: true);
                return request.ExpectedContentVersion == FilePages.VersionOf(_context.ReadFilePage(StoreA, Path, draft: true))
                    ? SiteBuilderOperationResult.Success(new FilePageShipment { State = GitPublishState.Merged }, affectsPublished: true)
                    : SiteBuilderOperationResult.Conflict(SiteBuilderContentConflictException.PageChangedMessage).As<FilePageShipment>();
            });

        var result = await _context.CallAsync(Approver(), "publish_page", await _context.ReviewAsync(Publisher(), "publish_page", FilePage()), Approved);

        Assert.Equal(McpToolCallOutcome.Failed, result.Outcome);
        Assert.Contains("changed since it was reviewed", result.Error, StringComparison.Ordinal);
        _context.FilePageOperations.Verify(x => x.PublishAsync(It.Is<FilePagePublishOperationRequest>(r => !r.DryRun && r.ExpectedContentVersion == FilePages.VersionOf(draft) &&
            r.ExpectedDraftHead == null), It.IsAny<ClaimsPrincipal>(), It.IsAny<CancellationToken>()), Times.Once());
    }

    [Fact]
    public async Task AConflictingPublish_IsReportedWithTheWaysOut_AndNotRetried()
    {
        SetUpPublish(ConflictShipment());

        var change = (await _context.CallAsync(Approver(), "publish_page", await _context.ReviewAsync(Publisher(), "publish_page", FilePage()), Approved))
            .EnsureSucceeded().Read<SiteBuilderChange>();

        Assert.False(change.DryRun);
        Assert.Equal("conflict", change.Shipment.State);
        Assert.True(change.Shipment.CanRebase);
        Assert.Equal(7, change.Shipment.PullRequest);
        Assert.Contains(change.Warnings, x => x.Contains("rebase: true", StringComparison.Ordinal) && x.Contains("new approval", StringComparison.Ordinal));
        VerifyPublished(Times.Once());
        _context.FilePageOperations.Verify(x => x.PublishAsync(It.Is<FilePagePublishOperationRequest>(r => r.Rebase), It.IsAny<ClaimsPrincipal>(),
            It.IsAny<CancellationToken>()), Times.Never());
    }

    [Fact]
    public async Task ARebase_IsACallOfItsOwn_ThatWaitsForApproval()
    {
        SetUpPublish(new FilePageShipment { GitFlow = true, State = GitPublishState.Merged, Merge = new GitPublishResult { State = GitPublishState.Merged } });
        var call = await _context.ReviewAsync(Publisher(), "publish_page", new Dictionary<string, object>(FilePage()) { ["rebase"] = true });

        var held = await _context.CallAsync(Publisher(), "publish_page", call);
        VerifyPublished(Times.Never());

        var approved = (await _context.CallAsync(Approver(), "publish_page", call, Approved)).EnsureSucceeded().Read<SiteBuilderChange>();

        Assert.Equal(McpToolCallOutcome.PendingApproval, held.Outcome);
        Assert.Equal("merged", approved.Shipment.State);
        _context.FilePageOperations.Verify(x => x.PublishAsync(It.Is<FilePagePublishOperationRequest>(r => r.Rebase && !r.DryRun && r.Path == Path),
            It.IsAny<ClaimsPrincipal>(), It.IsAny<CancellationToken>()), Times.Once());
    }

    [Fact]
    public async Task RebaseOfADatabasePage_IsRefused()
    {
        var result = await _context.CallAsync(Publisher(), "publish_page", new { page_id = "a1", rebase = true }, Approved);

        Assert.Equal(McpToolCallOutcome.Failed, result.Outcome);
        Assert.Contains("rebase goes with a page stored as a file", result.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AFilePageOfAnotherStore_IsNotPublished()
    {
        SetUpPublish(ConflictShipment());

        var result = await _context.CallAsync(StoreAEditor(), "publish_page",
            new { page_id = PageId, store_id = StoreB, expected_versions = new Dictionary<string, string> { [PageId] = "any" } }, Approved);

        Assert.Equal(McpToolCallOutcome.Forbidden, result.Outcome);
        VerifyPublished(Times.Never());
    }

    [Fact]
    public async Task AnApprovedUnpublish_RunsTheOperation()
    {
        _context.FilePageOperations
            .Setup(x => x.UnpublishAsync(It.IsAny<FilePageShipOperationRequest>(), It.IsAny<ClaimsPrincipal>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((FilePageShipOperationRequest request, ClaimsPrincipal _, CancellationToken _) => request.DryRun
                ? SiteBuilderOperationResult.DryRun<FilePageShipment>(Preview("status", "Published", "Draft"))
                : SiteBuilderOperationResult.Success(new FilePageShipment { State = GitPublishState.Merged }, affectsPublished: true));

        var call = await _context.ReviewAsync(Publisher(), "unpublish_page", FilePage());
        var held = await _context.CallAsync(Publisher(), "unpublish_page", call);
        var change = (await _context.CallAsync(Approver(), "unpublish_page", call, Approved)).EnsureSucceeded().Read<SiteBuilderChange>();

        Assert.Equal(McpToolCallOutcome.PendingApproval, held.Outcome);
        Assert.Equal("blob", change.Shipment.Flow);
        _context.FilePageOperations.Verify(x => x.UnpublishAsync(It.Is<FilePageShipOperationRequest>(r => !r.DryRun && r.DraftOwner == null &&
            r.ExpectedContentVersion == FilePages.VersionOf(Published)), It.IsAny<ClaimsPrincipal>(), It.IsAny<CancellationToken>()), Times.Once());
    }

    [Fact]
    public async Task InGit_TheDryRunAnswersWhoseDraftBranchIsShipped_AndItsHead()
    {
        SetUpGit();
        _heads["publisher"] = "head-1";

        var review = (await _context.CallAsync(Publisher(), "publish_page", new Dictionary<string, object>(FilePage()) { ["dryRun"] = true }))
            .EnsureSucceeded().Read<SiteBuilderChange>();

        Assert.Equal("publisher", review.DraftOwner);
        Assert.Equal("head-1", review.ExpectedVersions[PageId]);
    }

    [Fact]
    public async Task InGit_AnApprovedPublish_ShipsTheRequestersBranch_NotTheApproversOwnDraft()
    {
        SetUpGit();
        _heads["publisher"] = "head-1";
        _heads["approver"] = "approvers-head";

        var call = await _context.ReviewAsync(Publisher(), "publish_page", FilePage());
        var result = await _context.CallAsync(Approver(), "publish_page", call, Approved);

        Assert.Equal("merged", result.EnsureSucceeded().Read<SiteBuilderChange>().Shipment.State);
        Assert.Equal(["designer/publisher/spring"], _shipped);
        _context.FilePageOperations.Verify(x => x.PublishAsync(It.Is<FilePagePublishOperationRequest>(r => !r.DryRun && r.DraftOwner == "publisher" &&
            r.ExpectedDraftHead == "head-1" && r.ExpectedContentVersion == null), It.IsAny<ClaimsPrincipal>(), It.IsAny<CancellationToken>()), Times.Once());
    }

    [Fact]
    public async Task InGit_AnApproverWithoutADraft_StillShipsTheRequestersDraft()
    {
        SetUpGit();
        _heads["publisher"] = "head-1";

        var call = await _context.ReviewAsync(Publisher(), "publish_page", FilePage());
        var result = await _context.CallAsync(Approver(), "publish_page", call, Approved);

        Assert.False(result.EnsureSucceeded().Read<SiteBuilderChange>().DryRun);
        Assert.Equal(["designer/publisher/spring"], _shipped);
    }

    [Fact]
    public async Task InGit_AnApprovedUnpublish_CommitsOnTheRequestersBranch()
    {
        SetUpGit();
        _heads["publisher"] = "head-1";
        _heads["approver"] = "approvers-head";

        var call = await _context.ReviewAsync(Publisher(), "unpublish_page", FilePage());
        (await _context.CallAsync(Approver(), "unpublish_page", call, Approved)).EnsureSucceeded();

        Assert.Equal(["designer/publisher/spring"], _shipped);
    }

    [Fact]
    public async Task InGit_ADraftBranchThatMovedSinceTheReview_IsNotShipped()
    {
        SetUpGit();
        _heads["publisher"] = "head-1";
        var call = await _context.ReviewAsync(Publisher(), "publish_page", FilePage());
        _heads["publisher"] = "head-2";

        var result = await _context.CallAsync(Approver(), "publish_page", call, Approved);

        Assert.Equal(McpToolCallOutcome.Failed, result.Outcome);
        Assert.Contains("changed since the dry run", result.Error, StringComparison.Ordinal);
        Assert.Empty(_shipped);
    }

    [Fact]
    public async Task InGit_ABranchTheOperationFindsMoved_IsNotShipped()
    {
        SetUpGit(moveBeforeTheWrite: true);
        _heads["publisher"] = "head-1";
        var call = await _context.ReviewAsync(Publisher(), "publish_page", FilePage());

        var result = await _context.CallAsync(Approver(), "publish_page", call, Approved);

        Assert.Equal(McpToolCallOutcome.Failed, result.Outcome);
        Assert.Contains("changed since it was reviewed", result.Error, StringComparison.Ordinal);
        Assert.Empty(_shipped);
    }

    [Fact]
    public async Task InGit_ACallWithoutTheDraftOwner_IsRefused()
    {
        SetUpGit();
        _heads["publisher"] = "head-1";
        _heads["approver"] = "head-1";

        var result = await _context.CallAsync(Approver(), "publish_page",
            new { page_id = PageId, store_id = StoreA, expected_versions = new Dictionary<string, string> { [PageId] = "head-1" } }, Approved);

        Assert.Equal(McpToolCallOutcome.Failed, result.Outcome);
        Assert.Contains("draft_owner", result.Error, StringComparison.Ordinal);
        Assert.Empty(_shipped);
    }

    [Fact]
    public async Task InGit_ADryRunOfAnotherUsersDraft_IsRefused_AndReadsNothing()
    {
        SetUpGit();
        _heads["colleague"] = "colleagues-head";

        var result = await _context.CallAsync(Publisher(), "publish_page",
            new Dictionary<string, object>(FilePage()) { ["draft_owner"] = "colleague", ["dryRun"] = true });

        Assert.Equal(McpToolCallOutcome.Failed, result.Outcome);
        Assert.Contains("another user", result.Error, StringComparison.Ordinal);
        _context.FilePageOperations.Verify(x => x.PublishAsync(It.IsAny<FilePagePublishOperationRequest>(), It.IsAny<ClaimsPrincipal>(),
            It.IsAny<CancellationToken>()), Times.Never());
    }

    [Fact]
    public async Task InGit_AnotherUsersDraft_IsNotSubmittedForApproval()
    {
        SetUpGit();
        _heads["colleague"] = "colleagues-head";

        var result = await _context.CallAsync(Publisher(), "unpublish_page", new Dictionary<string, object>(FilePage())
        {
            ["draft_owner"] = "colleague",
            ["expected_versions"] = new Dictionary<string, string> { [PageId] = "colleagues-head" },
        });

        Assert.Equal(McpToolCallOutcome.Failed, result.Outcome);
        Assert.Contains("another user", result.Error, StringComparison.Ordinal);
        Assert.Empty(_shipped);
    }

    [Fact]
    public async Task InGit_AnUnpublishReviewedWithNoDraftBranch_ShipsTheRequestersDeletionOfThePublishedPageReviewed()
    {
        SetUpGit();
        _heads["approver"] = "approvers-head";

        var call = await _context.ReviewAsync(Publisher(), "unpublish_page", FilePage());
        (await _context.CallAsync(Approver(), "unpublish_page", call, Approved)).EnsureSucceeded();

        var reviewed = (IDictionary<string, string>)call["expected_versions"];
        Assert.Null(reviewed[PageId]);
        Assert.Equal(FilePages.VersionOf(Published), reviewed[$"published:{PageId}"]);
        Assert.Equal(["designer/publisher/spring"], _shipped);
        _context.FilePageOperations.Verify(x => x.UnpublishAsync(It.Is<FilePageShipOperationRequest>(r => !r.DryRun && r.DraftOwner == "publisher" &&
            r.ExpectedDraftHead == null && r.ExpectNoDraftBranch && r.ExpectedContentVersion == FilePages.VersionOf(Published)), It.IsAny<ClaimsPrincipal>(),
            It.IsAny<CancellationToken>()), Times.Once());
    }

    [Fact]
    public async Task InGit_ADraftBranchMadeAfterAnUnpublishWasReviewed_IsNotShipped()
    {
        SetUpGit();
        var call = await _context.ReviewAsync(Publisher(), "unpublish_page", FilePage());
        _heads["publisher"] = "saved-in-the-designer";

        var result = await _context.CallAsync(Approver(), "unpublish_page", call, Approved);

        Assert.Equal(McpToolCallOutcome.Failed, result.Outcome);
        Assert.Contains("changed since the dry run", result.Error, StringComparison.Ordinal);
        Assert.Empty(_shipped);
    }

    [Fact]
    public async Task InGit_ADraftBranchTheOperationFindsMade_IsNotUnpublished()
    {
        SetUpGit(moveBeforeTheWrite: true);
        var call = await _context.ReviewAsync(Publisher(), "unpublish_page", FilePage());

        var result = await _context.CallAsync(Approver(), "unpublish_page", call, Approved);

        Assert.Equal(McpToolCallOutcome.Failed, result.Outcome);
        Assert.Contains("changed since it was reviewed", result.Error, StringComparison.Ordinal);
        Assert.Empty(_shipped);
    }

    [Fact]
    public async Task InGit_APublishedPageChangedSinceTheUnpublishWasReviewed_IsNotUnpublished()
    {
        SetUpGit();
        _heads["publisher"] = "head-1";
        var call = await _context.ReviewAsync(Publisher(), "unpublish_page", FilePage());
        _publishedInGit = Published.Replace("Spring", "Autumn", StringComparison.Ordinal);

        var result = await _context.CallAsync(Approver(), "unpublish_page", call, Approved);

        Assert.Equal(McpToolCallOutcome.Failed, result.Outcome);
        Assert.Contains("changed since the dry run", result.Error, StringComparison.Ordinal);
        Assert.Empty(_shipped);
    }

    [Fact]
    public async Task ADiscard_IsConfirmed_AndADeclinedOneDiscardsNothing()
    {
        SetUpBlobDiscard(DraftDiscardStatus.Discarded);
        var call = await _context.ReviewAsync(Editor(), "discard_draft", Discard());

        var declined = await _context.CallAsync(Editor(), "discard_draft", call, new McpToolCallOptions { DeclineConfirmation = true });
        VerifyDiscarded(Times.Never());

        var result = await _context.CallAsync(Editor(), "discard_draft", call);

        Assert.Equal(McpToolCallOutcome.Declined, declined.Outcome);
        Assert.True(result.AskedForConfirmation);
        Assert.Contains(result.EnsureSucceeded().Read<SiteBuilderChange>().Changes, x => x.To?.ToString() == "Spring");
        _context.FilePageOperations.Verify(x => x.DiscardDraftAsync(It.Is<FileDraftDiscardOperationRequest>(r => !r.DryRun && r.ExpectedDraftVersion == "draft-v1"),
            It.IsAny<ClaimsPrincipal>(), It.IsAny<CancellationToken>()), Times.Once());
    }

    [Fact]
    public async Task ADiscardWithoutTheReviewedVersion_OrAfterTheDraftChanged_IsRefused()
    {
        SetUpBlobDiscard(DraftDiscardStatus.Discarded);
        var call = await _context.ReviewAsync(Editor(), "discard_draft", Discard());
        _blobDraftVersion = "draft-v2";

        var unpinned = await _context.CallAsync(Editor(), "discard_draft", Discard());
        var changed = await _context.CallAsync(Editor(), "discard_draft", call);

        Assert.Equal(McpToolCallOutcome.Failed, unpinned.Outcome);
        Assert.Contains("expected_versions", unpinned.Error, StringComparison.Ordinal);
        Assert.Equal(McpToolCallOutcome.Failed, changed.Outcome);
        Assert.Contains("changed since the dry run", changed.Error, StringComparison.Ordinal);
        VerifyDiscarded(Times.Never());
    }

    [Fact]
    public async Task ADraftThatIsTheOnlyCopy_IsNotDiscarded()
    {
        SetUpBlobDiscard(DraftDiscardStatus.OnlyCopy);

        var result = await _context.CallAsync(Editor(), "discard_draft",
            new { kind = "page", page_id = PageId, store_id = StoreA, expected_versions = new Dictionary<string, string>() });

        Assert.Equal(McpToolCallOutcome.Failed, result.Outcome);
        Assert.Contains("never published", result.Error, StringComparison.Ordinal);
        VerifyDiscarded(Times.Never());
    }

    [Fact]
    public async Task InGit_TheDraftBranchIsDiscardedAtTheReviewedHead_ButNotAPageNeverPublished()
    {
        _context.FilePageOperations
            .Setup(x => x.DiscardDraftAsync(It.IsAny<FileDraftDiscardOperationRequest>(), It.IsAny<ClaimsPrincipal>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(SiteBuilderOperationResult.Invalid(new FileDraftDiscard { KeptInGit = true }, "in git"));
        var published = Published;
        var head = "head-1";
        _context.FilePageOperations
            .Setup(x => x.DiscardGitDraftAsync(It.IsAny<FilePageDraftOperationRequest>(), It.IsAny<ClaimsPrincipal>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((FilePageDraftOperationRequest request, ClaimsPrincipal _, CancellationToken _) => request.DryRun
                ? SiteBuilderOperationResult.DryRun(GitPreview(Published.Replace("Spring", "Summer", StringComparison.Ordinal), published, head))
                : SiteBuilderOperationResult.Success());

        var call = await _context.ReviewAsync(Editor(), "discard_draft", Discard());
        var discarded = await _context.CallAsync(Editor(), "discard_draft", call);
        head = "head-2";
        var moved = await _context.CallAsync(Editor(), "discard_draft", call);
        published = null;
        var onlyCopy = await _context.CallAsync(Editor(), "discard_draft", Discard());

        Assert.False(discarded.EnsureSucceeded().Read<SiteBuilderChange>().DryRun);
        Assert.Equal(McpToolCallOutcome.Failed, moved.Outcome);
        Assert.Contains("changed since the dry run", moved.Error, StringComparison.Ordinal);
        Assert.Equal(McpToolCallOutcome.Failed, onlyCopy.Outcome);
        Assert.Contains("never published", onlyCopy.Error, StringComparison.Ordinal);
        _context.FilePageOperations.Verify(x => x.DiscardGitDraftAsync(It.Is<FilePageDraftOperationRequest>(r => !r.DryRun), It.IsAny<ClaimsPrincipal>(),
            It.IsAny<CancellationToken>()), Times.Once());
        _context.FilePageOperations.Verify(x => x.DiscardGitDraftAsync(It.Is<FilePageDraftOperationRequest>(r => !r.DryRun && r.ExpectedDraftHead == "head-1"),
            It.IsAny<ClaimsPrincipal>(), It.IsAny<CancellationToken>()), Times.Once());
    }

    private static Dictionary<string, object> Discard() => new() { ["kind"] = "page", ["page_id"] = PageId, ["store_id"] = StoreA };

    private readonly Dictionary<string, string> _heads = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> _shipped = [];
    private string _publishedInGit = Published;

    private void SetUpGit(bool moveBeforeTheWrite = false)
    {
        SiteBuilderOperationResult<FilePageShipment> Ship(FilePageShipOperationRequest request, ClaimsPrincipal user, bool publish)
        {
            var owner = string.IsNullOrWhiteSpace(request.DraftOwner) ? user.Identity?.Name : request.DraftOwner;
            var branch = $"designer/{owner}/spring";
            if (request.DryRun)
            {
                var preview = new SiteBuilderChangePreview { AffectsPublished = true };
                // a publish has nothing to ship without a draft branch; an unpublish cuts one for its deletion
                if (_heads.TryGetValue(owner!, out var dryRunHead) || !publish)
                {
                    var change = preview.AddObject("file-page", Path, publish ? null : FilePages.VersionOf(_publishedInGit))
                        .AddField("status", publish ? "Draft" : "Published", publish ? "Published" : "Draft");
                    (change.DraftBranch, change.DraftHead) = (branch, dryRunHead);
                }

                return SiteBuilderOperationResult.DryRun<FilePageShipment>(preview);
            }

            if (moveBeforeTheWrite)
            {
                _heads[owner!] = "moved";
            }

            if ((request.ExpectedDraftHead != null || request.ExpectNoDraftBranch) && _heads.GetValueOrDefault(owner!) != request.ExpectedDraftHead)
            {
                return SiteBuilderOperationResult.Conflict(SiteBuilderContentConflictException.DraftBranchMovedMessage).As<FilePageShipment>();
            }

            if (!publish && request.ExpectedContentVersion != null && request.ExpectedContentVersion != FilePages.VersionOf(_publishedInGit))
            {
                return SiteBuilderOperationResult.Conflict(SiteBuilderContentConflictException.PageChangedMessage).As<FilePageShipment>();
            }

            _shipped.Add(branch);
            return SiteBuilderOperationResult.Success(new FilePageShipment
            {
                GitFlow = true,
                State = GitPublishState.Merged,
                Merge = new GitPublishResult { State = GitPublishState.Merged },
            }, affectsPublished: true);
        }

        _context.FilePageOperations
            .Setup(x => x.PublishAsync(It.IsAny<FilePagePublishOperationRequest>(), It.IsAny<ClaimsPrincipal>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((FilePagePublishOperationRequest request, ClaimsPrincipal user, CancellationToken _) => Ship(request, user, publish: true));
        _context.FilePageOperations
            .Setup(x => x.UnpublishAsync(It.IsAny<FilePageShipOperationRequest>(), It.IsAny<ClaimsPrincipal>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((FilePageShipOperationRequest request, ClaimsPrincipal user, CancellationToken _) => Ship(request, user, publish: false));
    }

    private static SiteBuilderChangePreview GitPreview(string draft, string published, string head)
    {
        var preview = new SiteBuilderChangePreview { AffectsPublished = false };
        var change = preview.AddObject("file-page", Path).AddField("content", draft, published);
        (change.DraftBranch, change.DraftHead) = ("designer/editor/spring", head);
        return preview;
    }

    private async Task<FilePageDetails> ReadAsync(McpTestUser user, string storeId) =>
        (await _context.CallAsync(user, "search_site_pages", new { page_id = PageId, store_id = storeId })).EnsureSucceeded().Read<FilePageDetails>();

    private static object SetTitle(string title) => new { op = "set_section_settings", section_id = "hero", settings = new { title } };

    private static SiteBuilderChangePreview Preview(string field, string from, string to, string eTag = null)
    {
        var preview = new SiteBuilderChangePreview { AffectsPublished = true };
        preview.AddObject("file-page", Path, eTag).AddField(field, from, to);
        return preview;
    }

    private static FilePageShipment ConflictShipment() => new()
    {
        GitFlow = true,
        State = GitPublishState.Conflict,
        CanRebase = true,
        ConflictError = "The page changed in main while this draft was being written.",
        Merge = new GitPublishResult { State = GitPublishState.Conflict, PullRequestNumber = 7, Url = "https://github.com/o/r/pull/7" },
    };

    private void SetUpPublish(FilePageShipment shipment)
    {
        _context.FilePageOperations
            .Setup(x => x.PublishAsync(It.IsAny<FilePagePublishOperationRequest>(), It.IsAny<ClaimsPrincipal>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((FilePagePublishOperationRequest request, ClaimsPrincipal _, CancellationToken _) => request.DryRun
                ? SiteBuilderOperationResult.DryRun<FilePageShipment>(Preview("status", "Draft", "Published"))
                : SiteBuilderOperationResult.Success(shipment, affectsPublished: true));
    }

    private void VerifyPublished(Times times) =>
        _context.FilePageOperations.Verify(x => x.PublishAsync(It.Is<FilePagePublishOperationRequest>(r => !r.DryRun), It.IsAny<ClaimsPrincipal>(),
            It.IsAny<CancellationToken>()), times);

    private string _blobDraftVersion = "draft-v1";

    private void SetUpBlobDiscard(DraftDiscardStatus status)
    {
        _context.FilePageOperations
            .Setup(x => x.DiscardDraftAsync(It.IsAny<FileDraftDiscardOperationRequest>(), It.IsAny<ClaimsPrincipal>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((FileDraftDiscardOperationRequest request, ClaimsPrincipal _, CancellationToken _) => status == DraftDiscardStatus.OnlyCopy
                ? SiteBuilderOperationResult.Invalid(new FileDraftDiscard { Status = status }, "Nothing is published: the draft is the only copy.")
                : request.DryRun
                    ? SiteBuilderOperationResult.DryRun<FileDraftDiscard>(Preview("content", Published.Replace("Spring", "Summer", StringComparison.Ordinal), Published,
                        _blobDraftVersion))
                    : SiteBuilderOperationResult.Success(new FileDraftDiscard { Status = status }));
    }

    private void VerifyDiscarded(Times times) =>
        _context.FilePageOperations.Verify(x => x.DiscardDraftAsync(It.Is<FileDraftDiscardOperationRequest>(r => !r.DryRun), It.IsAny<ClaimsPrincipal>(),
            It.IsAny<CancellationToken>()), times);
}
