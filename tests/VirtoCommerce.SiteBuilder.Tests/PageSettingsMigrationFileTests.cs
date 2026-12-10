using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using Moq;
using VirtoCommerce.ContentModule.Core.Events;
using VirtoCommerce.ContentModule.Core.Services;
using VirtoCommerce.SiteBuilder.Core.Events;
using VirtoCommerce.SiteBuilder.Core.GitContent;
using VirtoCommerce.SiteBuilder.Core.Models;
using Xunit;
using static VirtoCommerce.SiteBuilder.Core.ModuleConstants.PageStatuses;

namespace VirtoCommerce.SiteBuilder.Tests;

public class PageSettingsMigrationFileTests
{
    private const string Original = "{\n  \"settings\": {\n    \"name\": \"Über\",\n    \"header\": \"Überschrift\"\n  },\n  \"content\": []\n}";
    private const string Converted = "{\n  \"settings\": {\n    \"name\": \"Über\",\n    \"hideBreadcrumbs\": true\n  },\n  \"content\": [\n    {\n      \"id\": \"breadcrumbs1\",\n" +
        "      \"type\": \"breadcrumbs\"\n    },\n    {\n      \"id\": \"pageheading1\",\n      \"type\": \"page-heading\",\n      \"text\": \"Überschrift\"\n    }\n  ]\n}";
    private const string Branch = "designer/boris/about-1234567";
    private const string RepoPath = "pages/about.page";
    private const string Live = "pages/s1/about.page";
    private const string BlobDraft = "pages/s1/about.page-draft";
    private const string Bom = "﻿";

    [Fact]
    public async Task Move_NoGit_ConvertsTheDraftAndTheLiveFile_InEveryFolderOfPagesAndBlogs()
    {
        await using var store = await PageSettingsMigrationFixture.CreateAsync();
        store.Blobs.Files[Live] = Original;
        store.Blobs.Files[BlobDraft] = Original;
        store.Blobs.Files["pages/s1/docs/deep/guide.de-DE.page"] = Original;
        store.Blobs.Files["pages/s1/docs/new.page-draft"] = Original;
        store.Blobs.Files["pages/s1/docs/readme.md"] = Original;
        store.Blobs.Files["blogs/s1/news/post.page"] = Original;

        var (run, documents) = await store.MoveAsync();

        Assert.Equal((5, 3), (run.Totals.Changed, run.Totals.ChangedPublished));
        Assert.Equal((4, 4), (run.ProcessedCount, run.TotalCount));
        Assert.All(store.Blobs.Files, x => Assert.Equal(x.Key.EndsWith(".md", StringComparison.Ordinal) ? Original : Converted, x.Value));
        var guide = documents.Single(x => x.Path == "docs/deep/guide.de-DE.page");
        Assert.Equal((PageSettingsMigrationKind.FilePage, "pages/docs/deep/guide.de-DE.page", "guide", "de-DE"), (guide.Kind, guide.Id, guide.Name, guide.Language));
        Assert.Equal("blogs/news/post.page", documents.Single(x => x.Path == "news/post.page").Id);
        Assert.Equal(5, store.Blobs.Events.OfType<SiteBuilderContentChangedEvent>().Count());
        Assert.Equal(["about.page", "docs/deep/guide.de-DE.page", "news/post.page"],
            store.Blobs.Events.OfType<ContentFileChangedEvent>().Select(x => x.ChangedEntries.Single().NewEntry.RelativeUrl).Order(StringComparer.Ordinal));

        Assert.Equal((0, 5), ((await store.MoveAsync()).Run.Totals.Changed, (await store.GetStatusAsync()).Run.Totals.Unchanged));
    }

    // the default path mapping keeps the blogs inside the pages
    [Fact]
    public async Task Move_BlogsFolderInsideThePages_IsListedOnceAsBlogs()
    {
        await using var store = await PageSettingsMigrationFixture.CreateAsync();
        var paths = new Mock<IContentPathResolver>();
        paths.Setup(x => x.GetContentBasePath(It.IsAny<string>(), "s1", It.IsAny<string>())).Returns((string type, string _, string _) => type == "blogs" ? "Pages/s1/blogs" : "Pages/s1");
        store.PathResolver = paths.Object;
        store.Blobs.Files["Pages/s1/about.page"] = Original;
        store.Blobs.Files["Pages/s1/blogs/post.page"] = Original;

        var (_, documents) = await store.MoveAsync();

        Assert.Equal(["blogs/post.page", "pages/about.page"], documents.Select(x => x.Id).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task MoveAndRollback_FileWithAByteOrderMark_KeepsIt()
    {
        await using var store = await PageSettingsMigrationFixture.CreateAsync();
        store.Blobs.Files[Live] = Bom + Original;

        await store.MoveAsync();
        Assert.Equal(Bom + Converted, store.Blobs.Files[Live]);

        await store.RollbackAsync();
        Assert.Equal(Bom + Original, store.Blobs.Files[Live]);
    }

    [Fact]
    public async Task Check_WritesNothing()
    {
        await using var store = await PageSettingsMigrationFixture.CreateAsync();
        store.Policy = new FakeGitContentPolicy();
        store.Blobs.Files[Live] = Original;
        store.Blobs.Files["pages/s1/blob.page"] = Original;
        store.Git.Files[(RepoPath, "dev")] = Original;

        var (run, _) = await store.CheckAsync();

        Assert.Equal(2, run.Totals.Changed);
        Assert.Empty(store.Blobs.Written);
        Assert.Empty(store.Blobs.Events);
        Assert.Empty(store.Git.Commits);
    }

    [Fact]
    public async Task Move_FileSavedBetweenTheReadAndTheWrite_IsSkipped()
    {
        await using var store = await PageSettingsMigrationFixture.CreateAsync();
        store.Blobs.Files[Live] = Original;
        store.AfterBackup = () => store.Blobs.Files[Live] = "{}";

        var (_, documents) = await store.MoveAsync();

        Assert.Equal((PageSettingsMigrationOutcome.Skipped, PageSettingsMigrationReasons.ChangedMeanwhile), (documents.Single().Outcome, documents.Single().Reason));
        Assert.Equal("{}", store.Blobs.Files[Live]);
        Assert.False((await store.GetStatusAsync()).CanRollback);
    }

    [Fact]
    public async Task Move_PlatformRepository_PageNotInGitYet_ChangesTheBlobCopies()
    {
        await using var store = await PageSettingsMigrationFixture.CreateAsync();
        store.Policy = new FakeGitContentPolicy();
        store.Blobs.Files[Live] = Original;
        store.Blobs.Files[BlobDraft] = Original;

        var (run, _) = await store.MoveAsync();

        Assert.Equal(2, run.Totals.Changed);
        Assert.Equal((Converted, Converted), (store.Blobs.Files[Live], store.Blobs.Files[BlobDraft]));
        Assert.Empty(store.Git.Commits);
    }

    [Fact]
    public async Task MoveAndRollback_PlatformRepository_PageInGit_CommitsOnTheBaseBranch_AndWritesTheLiveCopy()
    {
        await using var store = await PageSettingsMigrationFixture.CreateAsync();
        store.Policy = new FakeGitContentPolicy();
        store.Git.Files[(RepoPath, "dev")] = Original + "\n";
        store.Blobs.Files[Live] = Original;

        var (run, documents) = await store.MoveAsync();

        Assert.Equal((1, 1), (run.Totals.Changed, run.Totals.ChangedPublished));
        Assert.True(Assert.Single(documents).AddedHeading);
        var commit = Assert.Single(store.Git.Commits);
        Assert.Equal((RepoPath, "dev", Converted + "\n", "anna", "anna@example.com"),
            (commit.Path, commit.Branch, commit.Content, commit.Author.Name, commit.Author.Email));
        Assert.Contains("VC-User: anna", commit.Message, StringComparison.Ordinal);
        Assert.Equal(Converted, store.Blobs.Files[Live]);
        Assert.Single(store.Blobs.Events.OfType<ContentFileChangedEvent>());

        var (rollback, _) = await store.RollbackAsync();

        Assert.Equal(1, rollback.Totals.Changed);
        Assert.Equal(Original + "\n", store.Git.Files[(RepoPath, "dev")]);
        Assert.Equal(Original, store.Blobs.Files[Live]);
    }

    [Fact]
    public async Task Move_PageInGit_CommittedMeanwhile_IsSkippedAndTheLiveCopyStays()
    {
        await using var store = await PageSettingsMigrationFixture.CreateAsync();
        store.Policy = new FakeGitContentPolicy();
        store.Git.Files[(RepoPath, "dev")] = Original;
        store.Blobs.Files[Live] = Original;
        store.Git.BeforeCommit = () => store.Git.Files[(RepoPath, "dev")] = "{}";

        var (_, documents) = await store.MoveAsync();

        Assert.Equal(PageSettingsMigrationReasons.ChangedMeanwhile, Assert.Single(documents).Reason);
        Assert.Equal(Original, store.Blobs.Files[Live]);
        Assert.False((await store.GetStatusAsync()).CanRollback);
    }

    [Fact]
    public async Task MoveAndRollback_LiveCopyFails_IsAFailure_AndTheNextRunFinishesIt()
    {
        await using var store = await PageSettingsMigrationFixture.CreateAsync();
        store.Policy = new FakeGitContentPolicy();
        store.Git.Files[(RepoPath, "dev")] = Original;
        store.Blobs.Files[Live] = Original;
        Action<string> fail = _ => throw new HttpRequestException("The storage does not answer.");
        store.Blobs.BeforeWrite = fail;

        var (failed, _) = await store.MoveAsync();
        Assert.Equal((PageSettingsMigrationState.Completed, 1), (failed.State, failed.Totals.Failed));
        Assert.Equal(Original, store.Blobs.Files[Live]);

        store.Blobs.BeforeWrite = null;
        var (finished, _) = await store.MoveAsync();
        Assert.Equal((1, 0), (finished.Totals.Changed, finished.Totals.Failed));
        Assert.Equal(Converted, store.Blobs.Files[Live]);
        Assert.Single(store.Git.Commits);

        store.Blobs.BeforeWrite = fail;
        var (unfinished, _) = await store.RollbackAsync();
        Assert.Equal((PageSettingsMigrationState.Failed, 1), (unfinished.State, unfinished.Totals.Failed));
        Assert.NotNull(unfinished.Error);
        Assert.True((await store.GetStatusAsync()).CanRollback);

        store.Blobs.BeforeWrite = null;
        var (rolledBack, _) = await store.RollbackAsync();
        Assert.Equal((PageSettingsMigrationState.Completed, 1), (rolledBack.State, rolledBack.Totals.Changed));
        Assert.Equal((Original, Original), (store.Git.Files[(RepoPath, "dev")], store.Blobs.Files[Live]));
        Assert.Equal(2, store.Git.Commits.Count);
    }

    // both providers empty a file when they open it for a write
    [Fact]
    public async Task MoveAndRollback_PageInGit_LiveCopyEmptiedByAFailedWrite_IsFinishedByTheNextRun()
    {
        await using var store = await PageSettingsMigrationFixture.CreateAsync();
        store.Policy = new FakeGitContentPolicy();
        store.Git.Files[(RepoPath, "dev")] = Original;
        store.Blobs.Files[Live] = Original;
        store.Blobs.BeforeWrite = EmptyAndFail(store);

        await store.MoveAsync();
        Assert.Equal(string.Empty, store.Blobs.Files[Live]);

        store.Blobs.BeforeWrite = null;
        var (finished, _) = await store.MoveAsync();
        Assert.Equal((1, 0), (finished.Totals.Changed, finished.Totals.Failed));
        Assert.Equal(Converted, store.Blobs.Files[Live]);

        store.Blobs.BeforeWrite = EmptyAndFail(store);
        await store.RollbackAsync();
        Assert.Equal(string.Empty, store.Blobs.Files[Live]);

        store.Blobs.BeforeWrite = null;
        var (rolledBack, _) = await store.RollbackAsync();
        Assert.Equal((PageSettingsMigrationState.Completed, 1), (rolledBack.State, rolledBack.Totals.Changed));
        Assert.Equal((Original, Original), (store.Git.Files[(RepoPath, "dev")], store.Blobs.Files[Live]));
    }

    // a date written outside the platform, which the live copy holds as Newtonsoft writes it
    [Fact]
    public async Task Move_PageInGit_LiveCopyFailed_LiveCopyNotByteForByteTheRepository_IsFinishedByTheNextMove()
    {
        const string dated = "{\n  \"settings\": {\n    \"header\": \"Sale\",\n    \"startDate\": \"2026-01-01T00:00:00.000Z\"\n  },\n  \"content\": []\n}";
        await using var store = await PageSettingsMigrationFixture.CreateAsync();
        store.Policy = new FakeGitContentPolicy();
        store.Git.Files[(RepoPath, "dev")] = dated;
        store.Blobs.Files[Live] = dated.Replace(".000Z", "Z", StringComparison.Ordinal);
        store.Blobs.BeforeWrite = _ => throw new HttpRequestException("The storage does not answer.");
        await store.MoveAsync();

        store.Blobs.BeforeWrite = null;
        var (finished, _) = await store.MoveAsync();

        Assert.Equal(1, finished.Totals.Changed);
        Assert.True(PageJson.AreSameDocuments(store.Git.Files[(RepoPath, "dev")].Replace(".000Z", "Z", StringComparison.Ordinal), store.Blobs.Files[Live]));
    }

    // Newtonsoft escapes a line separator in the live copy, while the converter writes it as it is
    [Fact]
    public async Task Rollback_PageInGit_LiveCopyFailed_LiveCopyNotByteForByteTheRepository_IsFinishedByTheNextRollback()
    {
        const string original = "{\n  \"settings\": {\n    \"header\": \"Line\\u2028break\"\n  },\n  \"content\": []\n}";
        await using var store = await PageSettingsMigrationFixture.CreateAsync();
        store.Policy = new FakeGitContentPolicy();
        store.Git.Files[(RepoPath, "dev")] = original;
        store.Blobs.Files[Live] = original;
        await store.MoveAsync();
        Assert.NotEqual(store.Git.Files[(RepoPath, "dev")].TrimEnd('\n'), store.Blobs.Files[Live]);
        store.Blobs.BeforeWrite = _ => throw new HttpRequestException("The storage does not answer.");
        await store.RollbackAsync();

        store.Blobs.BeforeWrite = null;
        var (rolledBack, _) = await store.RollbackAsync();

        Assert.Equal((PageSettingsMigrationState.Completed, 1), (rolledBack.State, rolledBack.Totals.Changed));
        Assert.True(PageJson.AreSameDocuments(original, store.Blobs.Files[Live]));
        Assert.False((await store.GetStatusAsync()).CanRollback);
    }

    [Fact]
    public async Task MoveAndRollback_NoGit_FileEmptiedByAFailedWrite_IsFinishedByTheNextRun_FromTheBackup()
    {
        await using var store = await PageSettingsMigrationFixture.CreateAsync();
        store.Blobs.Files[Live] = Original;
        store.Blobs.BeforeWrite = EmptyAndFail(store);

        await store.MoveAsync();
        Assert.Equal(string.Empty, store.Blobs.Files[Live]);

        store.Blobs.BeforeWrite = null;
        var (finished, _) = await store.MoveAsync();
        Assert.Equal((1, 0), (finished.Totals.Changed, finished.Totals.Skipped));
        Assert.Equal(Converted, store.Blobs.Files[Live]);

        store.Blobs.BeforeWrite = EmptyAndFail(store);
        await store.RollbackAsync();
        Assert.Equal(string.Empty, store.Blobs.Files[Live]);

        store.Blobs.BeforeWrite = null;
        var (rolledBack, _) = await store.RollbackAsync();
        Assert.Equal((PageSettingsMigrationState.Completed, 1), (rolledBack.State, rolledBack.Totals.Changed));
        Assert.Equal(Original, store.Blobs.Files[Live]);
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(-2, false)]
    public async Task Move_NoGit_FileEmptiedInTheFirstSecondOfARun_StorageReportingWholeSeconds(int seconds, bool finished)
    {
        await using var store = await PageSettingsMigrationFixture.CreateAsync();
        store.Blobs.Files[Live] = Original;
        store.Blobs.BeforeWrite = EmptyAndFail(store);
        var (failed, _) = await store.MoveAsync();
        var startSecond = new DateTime(failed.CreatedDate.Ticks - failed.CreatedDate.Ticks % TimeSpan.TicksPerSecond, DateTimeKind.Utc);
        store.Blobs.Modified[Live] = startSecond.AddSeconds(seconds);

        store.Blobs.BeforeWrite = null;
        await store.MoveAsync();

        Assert.Equal(finished ? Converted : string.Empty, store.Blobs.Files[Live]);
    }

    [Fact]
    public async Task Rollback_TwoMovesWithAnEditBetween_RestoresTheEdit()
    {
        const string edited = "{\n  \"settings\": {\n    \"name\": \"Über\",\n    \"hideBreadcrumbs\": true,\n    \"header\": \"Neu\"\n  },\n  \"content\": []\n}";
        await using var store = await PageSettingsMigrationFixture.CreateAsync();
        store.Blobs.Files[Live] = Original;
        await store.MoveAsync();
        store.Blobs.Files[Live] = edited;
        await store.MoveAsync();
        Assert.NotEqual(edited, store.Blobs.Files[Live]);

        var (rolledBack, _) = await store.RollbackAsync();

        Assert.Equal(1, rolledBack.Totals.Changed);
        Assert.Equal(edited, store.Blobs.Files[Live]);
    }

    // a merge on the base branch waits for its publication, which is not the move's to do
    [Fact]
    public async Task Move_PageInGit_ChangedOnTheBaseBranchByAnother_LeavesTheLiveCopy()
    {
        await using var store = await PageSettingsMigrationFixture.CreateAsync();
        store.Policy = new FakeGitContentPolicy();
        store.Git.Files[(RepoPath, "dev")] = Converted.Replace("Überschrift", "Merged", StringComparison.Ordinal);
        store.Blobs.Files[Live] = Original;

        var (run, _) = await store.MoveAsync();

        Assert.Equal((0, 1), (run.Totals.Changed, run.Totals.Unchanged));
        Assert.Equal(Original, store.Blobs.Files[Live]);
        Assert.Empty(store.Blobs.Written);
    }

    [Fact]
    public async Task CheckAndMove_PageInGit_MergedButNotLiveYet_IsSkipped_AndNothingIsPublished()
    {
        await using var store = await PageSettingsMigrationFixture.CreateAsync();
        store.Policy = new FakeGitContentPolicy();
        var merged = Original.Replace("Überschrift", "Merged", StringComparison.Ordinal);
        store.Git.Files[(RepoPath, "dev")] = merged;
        store.Blobs.Files[Live] = Original;

        var (check, checkedDocuments) = await store.CheckAsync();
        var (move, movedDocuments) = await store.MoveAsync();

        Assert.Equal((0, 1, 1), (check.Totals.Changed, check.Totals.Skipped, check.Totals.Deferred));
        Assert.Equal((0, 1, 1), (move.Totals.Changed, move.Totals.Skipped, move.Totals.Deferred));
        Assert.All(checkedDocuments.Concat(movedDocuments), x => Assert.Equal(PageSettingsMigrationReasons.LiveBehind, x.Reason));
        Assert.Equal((merged, Original), (store.Git.Files[(RepoPath, "dev")], store.Blobs.Files[Live]));
        Assert.Empty(store.Git.Commits);
        Assert.Empty(store.Blobs.Written);
    }

    // the live copy writes a date otherwise than the repository, so it never reads as the same text
    [Fact]
    public async Task Move_PageInGit_WithADate_MovedTwice_IsUnchangedTheSecondTime()
    {
        const string dated = "{\n  \"settings\": {\n    \"header\": \"Sale\",\n    \"startDate\": \"2026-01-01T00:00:00.000Z\"\n  },\n  \"content\": []\n}";
        await using var store = await PageSettingsMigrationFixture.CreateAsync();
        store.Policy = new FakeGitContentPolicy();
        store.Git.Files[(RepoPath, "dev")] = dated;
        store.Blobs.Files[Live] = dated.Replace(".000Z", "Z", StringComparison.Ordinal);
        await store.MoveAsync();
        store.Blobs.Written.Clear();

        var (run, _) = await store.MoveAsync();

        Assert.Equal((0, 1), (run.Totals.Changed, run.Totals.Unchanged));
        Assert.Empty(store.Blobs.Written);
    }

    [Fact]
    public async Task Rollback_PageInGit_WithADate_RolledBackAgain_IsUnchanged()
    {
        const string dated = "{\n  \"settings\": {\n    \"header\": \"Sale\",\n    \"startDate\": \"2026-01-01T00:00:00.000Z\"\n  },\n  \"content\": []\n}";
        await using var store = await PageSettingsMigrationFixture.CreateAsync();
        store.Policy = new FakeGitContentPolicy();
        store.Git.Files[(RepoPath, "dev")] = dated;
        store.Blobs.Files[Live] = dated.Replace(".000Z", "Z", StringComparison.Ordinal);
        await store.AddGroupAsync("g1", (Published, Original));
        await store.MoveAsync();
        // a database page that fails keeps the rollback unfinished
        store.BeforeReplace = _ => throw new InvalidOperationException("The database does not answer.");
        Assert.Equal(PageSettingsMigrationState.Failed, (await store.RollbackAsync()).Run.State);
        store.BeforeReplace = null;
        store.Blobs.Written.Clear();

        var (_, documents) = await store.RollbackAsync();

        Assert.Equal(PageSettingsMigrationOutcome.Unchanged, documents.Single(x => x.Kind == PageSettingsMigrationKind.FilePage).Outcome);
        Assert.Empty(store.Blobs.Written);
    }

    [Fact]
    public async Task MoveAndRollback_NoGit_EmptyFileThatNoRunEmptied_StaysEmpty()
    {
        const string other = "pages/s1/other.page";
        await using var store = await PageSettingsMigrationFixture.CreateAsync();
        store.Blobs.Files[Live] = Original;
        store.Blobs.Files[other] = string.Empty;
        // emptied while a move ran, which never wrote it
        store.Blobs.BeforeWrite = _ => store.Blobs.Modified[other] = DateTime.UtcNow;
        var (moved, _) = await store.MoveAsync();
        store.Blobs.BeforeWrite = null;
        store.Blobs.Files[Live] = string.Empty;
        store.Blobs.Modified[Live] = moved.FinishedDate!.Value.AddTicks(1);

        var (run, documents) = await store.MoveAsync();

        Assert.Equal(2, run.Totals.Skipped);
        Assert.All(documents, x => Assert.Equal(PageSettingsMigrationReasons.Empty, x.Reason));
        Assert.Equal((string.Empty, string.Empty), (store.Blobs.Files[Live], store.Blobs.Files[other]));

        var (rollback, _) = await store.RollbackAsync();

        Assert.Equal((0, 1), (rollback.Totals.Changed, rollback.Totals.Skipped));
        Assert.Equal(string.Empty, store.Blobs.Files[Live]);
    }

    // neither a commit nor a database save leaves a page empty by failing
    [Fact]
    public async Task Rollback_PageEmptiedInGitOrInTheDatabase_StaysEmpty()
    {
        await using var store = await PageSettingsMigrationFixture.CreateAsync();
        store.Policy = new FakeGitContentPolicy();
        store.Git.Files[(RepoPath, "dev")] = Original;
        store.Blobs.Files[Live] = Original;
        await store.AddGroupAsync("g1", (Published, Original));
        await store.MoveAsync();
        store.Git.Files[(RepoPath, "dev")] = string.Empty;
        await store.WritePageAsync("g1-Published", string.Empty);

        var (run, _) = await store.RollbackAsync();

        Assert.Equal((0, 2), (run.Totals.Changed, run.Totals.Skipped));
        Assert.Equal((string.Empty, string.Empty), (store.Git.Files[(RepoPath, "dev")], await store.ReadPageAsync("g1-Published")));
    }

    [Fact]
    public async Task Move_PageWithADraftOnAnEditorsBranch_ConvertsThePublishedPage_AndListsTheDraft()
    {
        await using var store = await PageSettingsMigrationFixture.CreateAsync();
        store.Policy = new FakeGitContentPolicy();
        store.Git.Files[(RepoPath, "dev")] = Original;
        store.Git.Files[(RepoPath, Branch)] = Original;
        store.Blobs.Files[Live] = Original;
        store.GitHistory.Histories[RepoPath] = new GitPageHistory
        {
            Versions = [Version(Branch), Version("promote/about"), new GitPageVersion { Sha = "p", Published = true, Branches = ["dev", "designer/anna/other"] }],
        };

        var (run, documents) = await store.MoveAsync();

        Assert.Equal((1, 1, 1), (run.Totals.Changed, run.Totals.Skipped, run.Totals.Deferred));
        Assert.Equal((PageSettingsMigrationVersion.Draft, PageSettingsMigrationReasons.UnpublishedDraft),
            (documents.Single(x => x.Outcome == PageSettingsMigrationOutcome.Skipped).Version, documents.Single(x => x.Outcome == PageSettingsMigrationOutcome.Skipped).Reason));
        Assert.Equal(Original, store.Git.Files[(RepoPath, Branch)]);

        // once the editor's draft has the sections, there is nothing left to tell
        store.Git.Files[(RepoPath, Branch)] = Converted;
        Assert.Equal((1, 0), ((await store.CheckAsync()).Run.Totals.Unchanged, (await store.GetStatusAsync()).Run.Totals.Skipped));
    }

    [Fact]
    public async Task Move_DraftsCannotBeRead_KeepsTheResultOfThePublishedPage()
    {
        await using var store = await PageSettingsMigrationFixture.CreateAsync();
        store.Policy = new FakeGitContentPolicy();
        store.Git.Files[(RepoPath, "dev")] = Original;
        store.GitHistory.Failure = new TaskCanceledException("GitHub did not answer in time.");
        store.Blobs.Files[Live] = Original;

        var (run, _) = await store.MoveAsync();

        Assert.Equal((PageSettingsMigrationState.Completed, 1, 1), (run.State, run.Totals.Changed, run.Totals.Failed));
    }

    [Fact]
    public async Task Move_GitHubStopsAnswering_LeavesTheRestOfTheFilePages_WithoutCallingIt()
    {
        await using var store = await PageSettingsMigrationFixture.CreateAsync();
        store.Policy = new FakeGitContentPolicy();
        foreach (var name in new[] { "about", "contact" })
        {
            store.Git.Files[($"pages/{name}.page", "dev")] = Original;
            store.Blobs.Files[$"pages/s1/{name}.page"] = Original;
        }

        var commits = 0;
        store.Git.BeforeCommit = () =>
        {
            commits++;
            throw new GitContentException("GitHub's rate limit is exceeded.", GitContentFailureKind.Unreachable);
        };

        var (run, documents) = await store.MoveAsync();

        Assert.Equal(1, commits);
        Assert.Equal((1, 1), (run.Totals.Failed, run.Totals.Skipped));
        var left = documents.Single(x => x.Outcome == PageSettingsMigrationOutcome.Skipped);
        Assert.Equal(("contact.page", PageSettingsMigrationReasons.GitUnavailable), (left.Path, left.Reason));
        Assert.Equal(Original, store.Blobs.Files["pages/s1/contact.page"]);
    }

    [Fact]
    public async Task Rollback_RepositoryNotUsable_FailsAndKeepsTheBackups_SoThatALaterRollbackRestoresTheFilePages()
    {
        await using var store = await PageSettingsMigrationFixture.CreateAsync();
        store.Policy = new FakeGitContentPolicy();
        store.Git.Files[(RepoPath, "dev")] = Original;
        store.Blobs.Files[Live] = Original;
        await store.MoveAsync();
        store.Policy = Unusable();

        var (failed, _) = await store.RollbackAsync();

        Assert.Equal((PageSettingsMigrationState.Failed, 1), (failed.State, failed.Totals.Failed));
        Assert.True((await store.GetStatusAsync()).CanRollback);

        store.Policy = new FakeGitContentPolicy();
        var (completed, _) = await store.RollbackAsync();

        Assert.Equal(PageSettingsMigrationState.Completed, completed.State);
        Assert.Equal((Original, Original), (store.Git.Files[(RepoPath, "dev")], store.Blobs.Files[Live]));
    }

    [Theory]
    [InlineData(GitRepositorySource.StoreSetting)]
    [InlineData(GitRepositorySource.Shared)]
    public async Task Move_RepositoryAssignedByHand_WritesNoFile_ListsThePages_AndMovesTheDatabasePages(GitRepositorySource source)
    {
        await using var store = await PageSettingsMigrationFixture.CreateAsync();
        store.Policy = new FakeGitContentPolicy(source: source);
        store.Git.Files[(RepoPath, "dev")] = Original;
        store.Blobs.Files[Live] = Original;
        store.Blobs.Files["pages/s1/moved.page"] = Converted;
        await store.AddGroupAsync("g1", (Published, Original));

        var (run, documents) = await store.MoveAsync();

        Assert.Equal((1, 1, 1), (run.Totals.Changed, run.Totals.Skipped, run.Totals.Unchanged));
        Assert.Equal((PageSettingsMigrationReasons.CustomerRepository, "about.page"),
            (documents.Single(x => x.Outcome == PageSettingsMigrationOutcome.Skipped).Reason, documents.Single(x => x.Outcome == PageSettingsMigrationOutcome.Skipped).Path));
        Assert.Empty(store.Blobs.Written);
        Assert.Empty(store.Git.Commits);
        Assert.Equal(Converted, await store.ReadPageAsync("g1-Published"));
    }

    [Fact]
    public async Task MoveAndRollback_GitHubNotUsable_SkipsTheFilePagesWithTheReason_AndMovesTheDatabasePages()
    {
        await using var store = await PageSettingsMigrationFixture.CreateAsync();
        store.Policy = Unusable();
        store.Blobs.Files[Live] = Original;
        await store.AddGroupAsync("g1", (Published, Original));

        var (run, documents) = await store.MoveAsync();

        Assert.Equal((PageSettingsMigrationState.Completed, 1, 1), (run.State, run.Totals.Changed, run.Totals.Skipped));
        Assert.Contains("GitHub is not connected", run.Error, StringComparison.Ordinal);
        Assert.Equal(PageSettingsMigrationReasons.GitUnavailable, documents.Single(x => x.Kind == PageSettingsMigrationKind.FilePage).Reason);
        Assert.Equal(Original, store.Blobs.Files[Live]);
        Assert.Equal(Converted, await store.ReadPageAsync("g1-Published"));
    }

    // an unreadable repository answers like one without the page, so the blob copy would be taken for the page
    [Fact]
    public async Task Move_RepositoryThatCannotBeRead_LeavesTheFilePages()
    {
        await using var store = await PageSettingsMigrationFixture.CreateAsync();
        store.Policy = new FakeGitContentPolicy();
        store.Git.BaseHead = null;
        store.Blobs.Files[Live] = Original;

        var (run, documents) = await store.MoveAsync();

        Assert.Equal(PageSettingsMigrationReasons.GitUnavailable, Assert.Single(documents).Reason);
        Assert.NotNull(run.Error);
        Assert.Equal(Original, store.Blobs.Files[Live]);
    }

    [Fact]
    public async Task Move_RepositoryLookupFailsUnexpectedly_TellsNoTextOfTheFailure()
    {
        await using var store = await PageSettingsMigrationFixture.CreateAsync();
        store.Policy = Unusable(new InvalidOperationException("Server=db;Password=secret"));
        store.Blobs.Files[Live] = Original;

        var (run, documents) = await store.MoveAsync();

        Assert.Equal(PageSettingsMigrationReasons.GitUnavailable, Assert.Single(documents).Reason);
        Assert.DoesNotContain("secret", run.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Rollback_GitHubNotUsable_IsUnfinished_AndCanBeRunAgain()
    {
        await using var store = await PageSettingsMigrationFixture.CreateAsync();
        store.Policy = new FakeGitContentPolicy();
        store.Git.Files[(RepoPath, "dev")] = Original;
        store.Blobs.Files[Live] = Original;
        await store.AddGroupAsync("g1", (Published, Original));
        await store.MoveAsync();
        var policy = store.Policy;
        store.Policy = Unusable();

        var (unfinished, _) = await store.RollbackAsync();

        Assert.Equal((PageSettingsMigrationState.Failed, 1, 1), (unfinished.State, unfinished.Totals.Changed, unfinished.Totals.Failed));
        Assert.Contains("GitHub is not connected", unfinished.Error, StringComparison.Ordinal);

        store.Policy = policy;
        var (finished, _) = await store.RollbackAsync();

        Assert.Equal((PageSettingsMigrationState.Completed, 1, 1), (finished.State, finished.Totals.Changed, finished.Totals.Unchanged));
        Assert.Equal((Original, Original), (store.Git.Files[(RepoPath, "dev")], await store.ReadPageAsync("g1-Published")));
    }

    [Fact]
    public async Task Rollback_FilesEditedOrDeletedSince_AreLeftAlone()
    {
        await using var store = await PageSettingsMigrationFixture.CreateAsync();
        store.Blobs.Files[Live] = Original;
        store.Blobs.Files[BlobDraft] = Original;
        store.Blobs.Files["pages/s1/gone.page"] = Original;
        await store.MoveAsync();
        store.Blobs.Files[Live] = "{}";
        store.Blobs.Files.Remove("pages/s1/gone.page");

        var (_, documents) = await store.RollbackAsync();

        Assert.Equal(("{}", Original), (store.Blobs.Files[Live], store.Blobs.Files[BlobDraft]));
        Assert.Equal([PageSettingsMigrationReasons.DocumentGone, PageSettingsMigrationReasons.EditedSince],
            documents.Where(x => x.Outcome == PageSettingsMigrationOutcome.Skipped).Select(x => x.Reason).Order(StringComparer.Ordinal));
    }

    // the live copy of a page in git has no trailing line end, so its bytes are not the ones committed
    [Fact]
    public async Task Rollback_HistoryTurnedOffSince_RestoresTheLiveCopy()
    {
        await using var store = await PageSettingsMigrationFixture.CreateAsync();
        store.Policy = new FakeGitContentPolicy();
        store.Git.Files[(RepoPath, "dev")] = Original;
        store.Blobs.Files[Live] = Original;
        await store.MoveAsync();
        store.Policy = new FakeGitContentPolicy(enabled: false);

        await store.RollbackAsync();

        Assert.Equal(Original, store.Blobs.Files[Live]);
        Assert.Single(store.Git.Commits);
    }

    private static Action<string> EmptyAndFail(PageSettingsMigrationFixture store) => path =>
    {
        store.Blobs.Files[path] = string.Empty;
        throw new HttpRequestException("The storage does not answer.");
    };

    private static GitPageVersion Version(string branch) => new() { Sha = branch, Published = false, Branches = new List<string> { branch } };

    private static IGitContentPolicy Unusable(Exception failure = null)
    {
        var policy = new Mock<IGitContentPolicy>();
        policy.Setup(x => x.GetRepositoryInfoAsync(It.IsAny<string>(), It.IsAny<System.Threading.CancellationToken>()))
            .ThrowsAsync(failure ?? new GitContentException("GitHub is not connected.", GitContentFailureKind.NotConfigured));

        return policy.Object;
    }
}
