using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Moq;
using VirtoCommerce.Platform.Core.Common;
using VirtoCommerce.SiteBuilder.Core.Events;
using VirtoCommerce.SiteBuilder.Core.History;
using VirtoCommerce.SiteBuilder.Core.Models;
using VirtoCommerce.SiteBuilder.Data.Models;
using VirtoCommerce.SiteBuilder.Data.Services;
using VirtoCommerce.StoreModule.Core.Model;
using VirtoCommerce.StoreModule.Core.Services;
using Xunit;
using static VirtoCommerce.SiteBuilder.Core.ModuleConstants.PageStatuses;

namespace VirtoCommerce.SiteBuilder.Tests;

public class PageSettingsMigrationDatabaseTests
{
    private const string PublishedContent = """{"settings":{"name":"About","header":"Über uns <b>&amp;</b>"},"content":[{"id":"t1","type":"text","html":"<p style=\"color: #F00\">Čeština 😀</p>"}]}""";
    private const string PublishedConverted = """{"settings":{"name":"About","hideBreadcrumbs":true},"content":[{"id":"breadcrumbs1","type":"breadcrumbs"},{"id":"pageheading1","type":"page-heading","text":"Über uns <b>&amp;</b>"},{"id":"t1","type":"text","html":"<p style=\"color: #F00\">Čeština 😀</p>"}]}""";
    private const string DraftContent = """{"settings":{"name":"About","header":"New title","hideBreadcrumbs":true},"content":[]}""";
    private const string DraftConverted = """{"settings":{"name":"About","hideBreadcrumbs":true},"content":[{"id":"pageheading1","type":"page-heading","text":"New title"}]}""";
    private const string MovedContent = """{"settings":{"name":"About","hideBreadcrumbs":true},"content":[]}""";

    [Fact]
    public async Task Move_PublishedPageWithADraft_ConvertsEachFromItsOwnContent_AndReportsBoth()
    {
        await using var store = await PageSettingsMigrationFixture.CreateAsync();
        await store.AddGroupAsync("g1", (Published, PublishedContent), (Draft, DraftContent));

        var (run, documents) = await store.MoveAsync();

        Assert.Equal(PublishedConverted, await store.ReadPageAsync("g1-Published"));
        Assert.Equal(DraftConverted, await store.ReadPageAsync("g1-Draft"));
        Assert.Equal((PageSettingsMigrationState.Completed, 1, 1), (run.State, run.ProcessedCount, run.TotalCount));
        Assert.Equal((2, 1, 0, 0, 0), (run.Totals.Changed, run.Totals.ChangedPublished, run.Totals.Unchanged, run.Totals.Skipped, run.Totals.Failed));
        Assert.Equal("anna", run.CreatedBy);
        Assert.NotNull(run.FinishedDate);
        var published = documents.Single(x => x.Version == PageSettingsMigrationVersion.Published);
        Assert.Equal((PageSettingsMigrationKind.DatabasePage, "g1", "Page g1", "/g1", "en-US"),
            (published.Kind, published.Id, published.Name, published.Path, published.Language));
        Assert.True(published.AddedBreadcrumbs && published.AddedHeading);
        Assert.False(documents.Single(x => x.Version == PageSettingsMigrationVersion.Draft).AddedBreadcrumbs);
    }

    [Fact]
    public async Task Check_WritesNothing_AndTellsWhatAMoveWouldChange()
    {
        await using var store = await PageSettingsMigrationFixture.CreateAsync();
        await store.AddGroupAsync("g1", (Published, PublishedContent));
        await store.AddGroupAsync("g2", (Published, MovedContent));

        var (run, documents) = await store.CheckAsync();

        Assert.Equal(PageSettingsMigrationAction.Check, run.Action);
        Assert.Equal((1, 1), (run.Totals.Changed, run.Totals.Unchanged));
        Assert.Equal(2, documents.Count);
        Assert.Equal(PublishedContent, await store.ReadPageAsync("g1-Published"));
        Assert.Empty(store.PageEvents.Events);
        Assert.Empty(store.History.Records);
        Assert.False((await store.GetStatusAsync()).CanRollback);
    }

    [Fact]
    public async Task Move_OfAMovedStore_ChangesNothing()
    {
        await using var store = await PageSettingsMigrationFixture.CreateAsync();
        await store.AddGroupAsync("g1", (Published, PublishedContent), (Draft, DraftContent));
        await store.MoveAsync();
        store.PageEvents.Events.Clear();

        var (run, _) = await store.MoveAsync();

        Assert.Equal((0, 2), (run.Totals.Changed, run.Totals.Unchanged));
        Assert.Empty(store.PageEvents.Events);
    }

    [Fact]
    public async Task Move_ArchivedPages_AreNeitherWrittenNorReported()
    {
        await using var store = await PageSettingsMigrationFixture.CreateAsync();
        await store.AddGroupAsync("g1", (Archived, PublishedContent));
        await store.AddGroupAsync("g2", (Published, PublishedContent), (Archived, DraftContent));

        var (run, documents) = await store.MoveAsync();

        Assert.Equal(1, run.Totals.Changed);
        Assert.Equal("g2", Assert.Single(documents).Id);
        Assert.Equal(PublishedContent, await store.ReadPageAsync("g1-Archived"));
        Assert.Equal(DraftContent, await store.ReadPageAsync("g2-Archived"));
    }

    [Fact]
    public async Task Move_ChangesNothingElseOfTheGroup_AndRaisesTheGroupedEvents()
    {
        await using var store = await PageSettingsMigrationFixture.CreateAsync();
        await store.AddGroupAsync("g1", (Published, PublishedContent), (Draft, DraftContent));
        var revision = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        await using (var context = store.CreateContext())
        {
            context.Add(new MultilanguagePageEntity { Id = "root", StoreId = PageSettingsMigrationFixture.StoreId, Name = "Root", DefaultCultureName = "en-US" });
            var group = await context.Set<GroupedSiteBuilderPageEntity>().SingleAsync(TestContext.Current.CancellationToken);
            (group.MultilanguagePageId, group.SourceRevisionDate, group.OverriddenFields, group.UserGroups, group.Visibility) = ("root", revision, "Permalink", "staff", true);
            await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        var (groupBefore, pagesBefore) = await ReadGroupAsync(store);
        await store.MoveAsync();
        var (groupAfter, pagesAfter) = await ReadGroupAsync(store);

        Assert.Equal(SiteBuilderContentVersion.CreateForGroupSettings(groupBefore), SiteBuilderContentVersion.CreateForGroupSettings(groupAfter));
        Assert.Equal(revision, groupAfter.SourceRevisionDate);
        Assert.Equal(pagesBefore, pagesAfter);
        Assert.Single(store.PageEvents.Events.OfType<GroupedSiteBuilderPageChangingEvent>());
        var changed = Assert.Single(store.PageEvents.Events.OfType<GroupedSiteBuilderPageChangedEvent>());
        Assert.Equal((EntryState.Modified, "g1"), (changed.ChangedEntries.Single().EntryState, changed.ChangedEntries.Single().NewEntry.Id));
    }

    // a save of such a group archives one of its published pages
    [Fact]
    public async Task Move_GroupWithTwoPublishedPages_ConvertsBothAndArchivesNone()
    {
        await using var store = await PageSettingsMigrationFixture.CreateAsync();
        await store.AddGroupAsync("g1", (Published, PublishedContent));
        await using (var context = store.CreateContext())
        {
            context.Add(new SiteBuilderPageEntity
            {
                Id = "second",
                GroupId = "g1",
                StoreId = PageSettingsMigrationFixture.StoreId,
                Status = Published,
                CreatedDate = DateTime.UtcNow,
                Content = new SiteBuilderContentEntity { Id = "second", PageContent = PublishedContent },
            });
            await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await store.MoveAsync();

        Assert.Equal(PublishedConverted, await store.ReadPageAsync("g1-Published"));
        Assert.Equal(PublishedConverted, await store.ReadPageAsync("second"));
        Assert.All((await ReadGroupAsync(store)).Pages, x => Assert.Equal(Published, x.Status));
    }

    [Fact]
    public async Task Move_PageThatCannotBeConverted_IsSkippedWithItsReason_AndTheOthersAreMoved()
    {
        await using var store = await PageSettingsMigrationFixture.CreateAsync();
        await store.AddGroupAsync("g1", (Published, "{ broken"));
        await store.AddGroupAsync("g2", (Published, PublishedContent));

        var (run, documents) = await store.MoveAsync();

        Assert.Equal((1, 1), (run.Totals.Changed, run.Totals.Skipped));
        Assert.Equal((PageSettingsMigrationOutcome.Skipped, PageSettingsMigrationReasons.InvalidJson),
            (documents.Single(x => x.Id == "g1").Outcome, documents.Single(x => x.Id == "g1").Reason));
        Assert.Equal("{ broken", await store.ReadPageAsync("g1-Published"));
    }

    [Fact]
    public async Task Move_TensOfFailingPages_NeverStopTheRun()
    {
        await using var store = await PageSettingsMigrationFixture.CreateAsync();
        for (var i = 0; i < 40; i++)
        {
            await store.AddGroupAsync($"bad{i}", (Published, PublishedContent));
        }
        await store.AddGroupAsync("zgood", (Published, PublishedContent));
        store.PageEvents.OnPublish = x =>
        {
            if (x is GroupedSiteBuilderPageChangingEvent changing && changing.ChangedEntries.Single().NewEntry.Id != "zgood")
            {
                throw new InvalidOperationException("A handler refuses the page.");
            }
        };

        var (run, documents) = await store.MoveAsync();

        Assert.Equal((PageSettingsMigrationState.Completed, 1, 40), (run.State, run.Totals.Changed, run.Totals.Failed));
        Assert.All(documents.Where(x => x.Id != "zgood"), x => Assert.Equal(PageSettingsMigrationReasons.WriteFailed, x.Reason));
        Assert.Equal(PublishedConverted, await store.ReadPageAsync("zgood-Published"));
        Assert.Equal(PublishedContent, await store.ReadPageAsync("bad0-Published"));

        store.PageEvents.OnPublish = null;
        var (rollback, _) = await store.RollbackAsync();

        Assert.Equal((1, 40), (rollback.Totals.Changed, rollback.Totals.Unchanged));
    }

    [Fact]
    public async Task Move_PageSavedBetweenTheReadAndTheWrite_IsSkipped_AndASecondMovePicksItUp()
    {
        await using var store = await PageSettingsMigrationFixture.CreateAsync();
        await store.AddGroupAsync("g1", (Published, PublishedContent), (Draft, DraftContent));
        const string saved = """{"settings":{"name":"About","header":"Saved meanwhile"},"content":[]}""";
        store.BeforeReplace = _ => store.WritePageAsync("g1-Draft", saved);

        var (run, documents) = await store.MoveAsync();

        Assert.Equal((0, 2), (run.Totals.Changed, run.Totals.Skipped));
        Assert.All(documents, x => Assert.Equal((PageSettingsMigrationReasons.ChangedMeanwhile, false), (x.Reason, x.AddedHeading)));
        Assert.Equal((PublishedContent, saved), (await store.ReadPageAsync("g1-Published"), await store.ReadPageAsync("g1-Draft")));
        Assert.False((await store.GetStatusAsync()).CanRollback);

        store.BeforeReplace = null;
        Assert.Equal(2, (await store.MoveAsync()).Run.Totals.Changed);
    }

    [Fact]
    public async Task ReplaceContent_PageInAnotherStoreOrAtAnotherContentOrStatus_IsAConflictAndWritesNothing()
    {
        await using var store = await PageSettingsMigrationFixture.CreateAsync();
        await store.AddGroupAsync("g1", (Published, PublishedContent), (Draft, DraftContent));
        var published = new GroupedPageContentReplacement("g1-Published", Published, PublishedContent, "{}");

        foreach (var stale in new[]
        {
            new GroupedPageContentReplacement("g1-Draft", Draft, MovedContent, "{}"),
            new GroupedPageContentReplacement("g1-Draft", Published, DraftContent, "{}"),
            new GroupedPageContentReplacement("gone", Draft, DraftContent, "{}"),
        })
        {
            await Assert.ThrowsAsync<SiteBuilderContentConflictException>(() =>
                store.CreatePages().ReplaceContentAsync(PageSettingsMigrationFixture.StoreId, "g1", [published, stale], TestContext.Current.CancellationToken));
        }

        await Assert.ThrowsAsync<SiteBuilderContentConflictException>(() =>
            store.CreatePages().ReplaceContentAsync(PageSettingsMigrationFixture.StoreId, "gone", [published], TestContext.Current.CancellationToken));
        await Assert.ThrowsAsync<SiteBuilderContentConflictException>(() =>
            store.CreatePages().ReplaceContentAsync("s2", "g1", [published], TestContext.Current.CancellationToken));
        Assert.Equal((PublishedContent, DraftContent), (await store.ReadPageAsync("g1-Published"), await store.ReadPageAsync("g1-Draft")));
        Assert.Empty(store.PageEvents.Events);
    }

    [Fact]
    public async Task Move_RecordsThePublishedContentBeforeTheDraft()
    {
        await using var store = await PageSettingsMigrationFixture.CreateAsync();
        await store.AddGroupAsync("both", (Published, PublishedContent), (Draft, DraftContent));
        await store.AddGroupAsync("published", (Published, PublishedContent), (Draft, MovedContent));
        await store.AddGroupAsync("draft", (Published, MovedContent), (Draft, DraftContent));

        await store.MoveAsync();

        Assert.Equal(2, store.History.Records.Count);
        Assert.All(store.History.Records, x => Assert.Equal(("anna", "anna@example.com"), (x.Record.UserName, x.Record.UserEmail)));
        Assert.Equal([("both", PublishedConverted), ("published", PublishedConverted)], Entries(store.History.Records[0].Record));
        // an unchanged draft is recorded again: it is newer than the published version
        Assert.Equal([("both", DraftConverted), ("draft", DraftConverted), ("published", MovedContent)], Entries(store.History.Records[1].Record));
    }

    [Fact]
    public async Task Rollback_RestoresTheOriginals_ButAPageEditedSinceStaysAndIsReported()
    {
        await using var store = await PageSettingsMigrationFixture.CreateAsync();
        await store.AddGroupAsync("g1", (Published, PublishedContent), (Draft, DraftContent));
        await store.AddGroupAsync("g2", (Published, PublishedContent));
        await store.MoveAsync();
        const string edited = """{"settings":{"name":"About"},"content":[]}""";
        await store.WritePageAsync("g1-Draft", edited);
        Assert.True((await store.GetStatusAsync()).CanRollback);

        var preview = await store.CreateOperations().PreviewRollbackAsync(new SiteBuilderOperationRequest { StoreId = PageSettingsMigrationFixture.StoreId },
            store.User, TestContext.Current.CancellationToken);
        Assert.Equal((2, 2, 1), (preview.Value.Totals.Changed, preview.Value.Totals.ChangedPublished, preview.Value.Totals.Skipped));
        Assert.Equal(PublishedConverted, await store.ReadPageAsync("g1-Published"));

        var (run, documents) = await store.RollbackAsync();

        Assert.Equal((PageSettingsMigrationState.Completed, 2, 1), (run.State, run.Totals.Changed, run.Totals.Skipped));
        Assert.Equal(PublishedContent, await store.ReadPageAsync("g1-Published"));
        Assert.Equal(PublishedContent, await store.ReadPageAsync("g2-Published"));
        Assert.Equal(edited, await store.ReadPageAsync("g1-Draft"));
        var left = documents.Single(x => x.Outcome == PageSettingsMigrationOutcome.Skipped);
        Assert.Equal((PageSettingsMigrationVersion.Draft, PageSettingsMigrationReasons.EditedSince), (left.Version, left.Reason));
        Assert.False((await store.GetStatusAsync()).CanRollback);
    }

    [Fact]
    public async Task Rollback_DraftPublishedSinceUnchanged_IsRestored_AndTheReplacedPageIsReportedEdited()
    {
        await using var store = await PageSettingsMigrationFixture.CreateAsync();
        await store.AddGroupAsync("g1", (Published, PublishedContent), (Draft, DraftContent));
        await store.MoveAsync();
        await using (var context = store.CreateContext())
        {
            context.Remove(await context.Set<SiteBuilderPageEntity>().Include(x => x.Content).SingleAsync(x => x.Id == "g1-Published", TestContext.Current.CancellationToken));
            await context.SaveChangesAsync(TestContext.Current.CancellationToken);
            await context.Set<SiteBuilderPageEntity>().Where(x => x.Id == "g1-Draft")
                .ExecuteUpdateAsync(x => x.SetProperty(page => page.Status, Published), TestContext.Current.CancellationToken);
        }

        var (run, documents) = await store.RollbackAsync();

        Assert.Equal(DraftContent, await store.ReadPageAsync("g1-Draft"));
        Assert.Equal((1, 1, 1), (run.Totals.Changed, run.Totals.ChangedPublished, run.Totals.Skipped));
        var replaced = documents.Single(x => x.Outcome == PageSettingsMigrationOutcome.Skipped);
        Assert.Equal((PageSettingsMigrationReasons.EditedSince, "Page g1"), (replaced.Reason, replaced.Name));
    }

    [Fact]
    public async Task Rollback_GroupMovedToAnotherStoreSince_IsLeftAlone()
    {
        await using var store = await PageSettingsMigrationFixture.CreateAsync();
        await store.AddGroupAsync("g1", (Published, PublishedContent));
        await store.MoveAsync();
        await using (var context = store.CreateContext())
        {
            await context.Set<GroupedSiteBuilderPageEntity>().Where(x => x.Id == "g1")
                .ExecuteUpdateAsync(x => x.SetProperty(group => group.StoreId, "s2"), TestContext.Current.CancellationToken);
            await context.Set<SiteBuilderPageEntity>().Where(x => x.GroupId == "g1")
                .ExecuteUpdateAsync(x => x.SetProperty(page => page.StoreId, "s2"), TestContext.Current.CancellationToken);
        }

        var preview = await store.CreateOperations().PreviewRollbackAsync(new SiteBuilderOperationRequest { StoreId = PageSettingsMigrationFixture.StoreId },
            store.User, TestContext.Current.CancellationToken);
        var (run, documents) = await store.RollbackAsync();

        Assert.Equal((0, 1), (preview.Value.Totals.Changed, preview.Value.Totals.Skipped));
        Assert.Equal((PageSettingsMigrationState.Completed, 0, 1), (run.State, run.Totals.Changed, run.Totals.Skipped));
        Assert.Equal(PageSettingsMigrationReasons.DocumentGone, Assert.Single(documents).Reason);
        Assert.Equal(PublishedConverted, await store.ReadPageAsync("g1-Published"));
    }

    [Fact]
    public async Task Rollback_StoreNamedInAnotherCase_RunsOnTheStoreAsItIsNamed()
    {
        await using var store = await PageSettingsMigrationFixture.CreateAsync();
        var stores = new Mock<IStoreService>();
        stores.Setup(x => x.GetAsync(It.IsAny<IList<string>>(), It.IsAny<string>(), It.IsAny<bool>()))
            .ReturnsAsync((IList<string> ids, string _, bool _) =>
                ids.Contains(PageSettingsMigrationFixture.StoreId, StringComparer.OrdinalIgnoreCase) ? [new Store { Id = PageSettingsMigrationFixture.StoreId }] : []);
        store.Stores = stores.Object;
        await store.AddGroupAsync("g1", (Published, PublishedContent));
        await store.MoveAsync();

        var started = await store.CreateOperations().RollbackAsync(new SiteBuilderOperationRequest { StoreId = "S1" }, store.User,
            TestContext.Current.CancellationToken);
        await store.ExecuteJobAsync(TestContext.Current.CancellationToken);

        Assert.True(started.Succeeded, started.Error);
        Assert.Equal(PageSettingsMigrationFixture.StoreId, store.Payloads[^1].StoreId);
        Assert.Equal(PublishedContent, await store.ReadPageAsync("g1-Published"));
    }

    [Fact]
    public async Task Rollback_ArchivedSince_IsNotWritten()
    {
        await using var store = await PageSettingsMigrationFixture.CreateAsync();
        await store.AddGroupAsync("g1", (Published, PublishedContent));
        await store.MoveAsync();
        await using (var context = store.CreateContext())
        {
            await context.Set<SiteBuilderPageEntity>().ExecuteUpdateAsync(x => x.SetProperty(page => page.Status, Archived), TestContext.Current.CancellationToken);
        }

        var (_, documents) = await store.RollbackAsync();

        Assert.Equal(PageSettingsMigrationReasons.DocumentGone, Assert.Single(documents).Reason);
        Assert.Equal(PublishedConverted, await store.ReadPageAsync("g1-Published"));
    }

    [Fact]
    public async Task Rollback_CoversEveryMoveSinceTheLastOne()
    {
        await using var store = await PageSettingsMigrationFixture.CreateAsync();
        await store.AddGroupAsync("g1", (Published, PublishedContent));
        await store.MoveAsync();
        await store.AddGroupAsync("g2", (Published, PublishedContent));
        await store.MoveAsync();
        await store.MoveAsync();

        var (run, _) = await store.RollbackAsync();

        Assert.Equal(2, run.Totals.Changed);
        Assert.Equal((PublishedContent, PublishedContent), (await store.ReadPageAsync("g1-Published"), await store.ReadPageAsync("g2-Published")));
    }

    private static (string Key, string Content)[] Entries(ContentHistoryRecord record) =>
        record.Entries.Select(x => (x.Item.Key, x.Content)).OrderBy(x => x.Key, StringComparer.Ordinal).ToArray();

    private static async Task<(GroupedSiteBuilderPage Group, (string Id, string Status, DateTime? ModifiedDate)[] Pages)> ReadGroupAsync(PageSettingsMigrationFixture store)
    {
        await using var context = store.CreateContext();
        var group = await context.Set<GroupedSiteBuilderPageEntity>().AsNoTracking().SingleAsync(TestContext.Current.CancellationToken);
        var pages = await context.Set<SiteBuilderPageEntity>().AsNoTracking().OrderBy(x => x.Id).ToListAsync(TestContext.Current.CancellationToken);

        return (group.ToModel(new GroupedSiteBuilderPage()), pages.Select(x => (x.Id, x.Status, x.ModifiedDate)).ToArray());
    }
}
