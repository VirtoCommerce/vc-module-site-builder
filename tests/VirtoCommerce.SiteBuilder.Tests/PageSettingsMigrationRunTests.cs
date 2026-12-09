using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Moq;
using VirtoCommerce.Platform.Core.Jobs;
using VirtoCommerce.SiteBuilder.Core.Models;
using VirtoCommerce.SiteBuilder.Data.BackgroundJobs;
using VirtoCommerce.SiteBuilder.Data.Services;
using VirtoCommerce.SiteBuilder.Web.Controllers.Api;
using Xunit;
using static VirtoCommerce.SiteBuilder.Core.ModuleConstants.PageStatuses;
using Permissions = VirtoCommerce.SiteBuilder.Core.ModuleConstants.Security.Permissions;

namespace VirtoCommerce.SiteBuilder.Tests;

public class PageSettingsMigrationRunTests
{
    private const string StoreId = PageSettingsMigrationFixture.StoreId;
    private const string Original = """{"settings":{"name":"About","header":"About us"},"content":[]}""";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Start_TwoAtOnce_GiveOneRun_AndTheOtherIsRefused()
    {
        await using var store = await PageSettingsMigrationFixture.CreateAsync();

        var results = await Task.WhenAll(Enumerable.Range(0, 5).Select(i => Task.Run(() => store.StartAsync(dryRun: i % 2 == 0), Token)));

        var started = Assert.Single(results, x => x.Succeeded);
        Assert.Equal(PageSettingsMigrationState.Queued, started.Value.State);
        Assert.All(results.Where(x => !x.Succeeded), x => Assert.Equal(SiteBuilderOperationStatus.ConcurrentChange, x.Status));
        Assert.Equal(started.Value.Id, Assert.Single(store.Payloads).RunId);
    }

    [Fact]
    public async Task Api_RunInProgress_AnswersConflict409WithTheError_ForEveryStart()
    {
        await using var store = await PageSettingsMigrationFixture.CreateAsync();
        await store.AddGroupAsync("g1", (Published, Original));
        await store.MoveAsync();
        await store.StartAsync(dryRun: true);

        foreach (var answer in new[]
        {
            (await Controller(store).Start(StoreId, dryRun: true, Token)).Result,
            (await Controller(store).Start(StoreId, dryRun: false, Token)).Result,
            await Controller(store).Rollback(StoreId, dryRun: false, Token),
            await Controller(store).Rollback(StoreId, dryRun: true, Token),
        })
        {
            Assert.Equal(StatusCodes.Status409Conflict, Assert.IsType<ObjectResult>(answer, exactMatch: false).StatusCode);
            Assert.NotEmpty(PlatformJson.ParseBody(answer).Value<string>("error"));
        }
    }

    [Fact]
    public async Task Api_BodiesAreThoseOfTheContract()
    {
        await using var store = await PageSettingsMigrationFixture.CreateAsync();
        await store.AddGroupAsync("g1", (Published, Original));

        var started = PlatformJson.ParseBody(await Controller(store).Start(StoreId, dryRun: false, Token));
        Assert.Equal(("Move", "Queued"), (started.Value<string>("action"), started.Value<string>("state")));
        await store.ExecuteJobAsync(Token);

        var status = PlatformJson.ParseBody(await Controller(store).GetStatus(StoreId, Token));
        Assert.True(status.Value<bool>("canRun") && status.Value<bool>("storefrontReady") && status.Value<bool>("canRollback"));
        Assert.Equal(("Completed", 1, 1), (status["run"].Value<string>("state"), status["run"]["totals"].Value<int>("changed"), status["run"]["totals"].Value<int>("changedPublished")));

        var documents = PlatformJson.ParseBody(await Controller(store).SearchDocuments(StoreId, started.Value<string>("id"), cancellationToken: Token));
        Assert.Equal(1, documents.Value<int>("totalCount"));
        Assert.Equal(("DatabasePage", "Published", "Changed"),
            (documents["results"][0].Value<string>("kind"), documents["results"][0].Value<string>("version"), documents["results"][0].Value<string>("outcome")));

        var preview = PlatformJson.ParseBody(await Controller(store).Rollback(StoreId, dryRun: true, Token));
        Assert.Equal(["totals"], preview.Properties().Select(x => x.Name));
        Assert.Equal(1, preview["totals"].Value<int>("changed"));
    }

    [Theory]
    [InlineData(null, "breadcrumbs,page-heading")]
    [InlineData("""{ "sections": { "breadcrumbs": {} } }""", "page-heading")]
    [InlineData("""{ "sections": [] }""", "breadcrumbs,page-heading")]
    public async Task Start_StorefrontWithoutTheSections_IsRefused_ButARollbackIsNot(string catalog, string missing)
    {
        await using var store = await PageSettingsMigrationFixture.CreateAsync();
        await store.AddGroupAsync("g1", (Published, Original));
        await store.MoveAsync();
        store.Catalog = catalog;

        var status = await store.GetStatusAsync();
        Assert.False(status.StorefrontReady);
        Assert.Equal(missing, string.Join(",", status.MissingSections));

        foreach (var dryRun in new[] { true, false })
        {
            var refused = await store.StartAsync(dryRun);
            Assert.Equal(SiteBuilderOperationStatus.Invalid, refused.Status);
            Assert.Contains("open the designer once", refused.Error, StringComparison.Ordinal);
        }

        Assert.Equal(1, (await store.RollbackAsync()).Run.Totals.Changed);
    }

    [Fact]
    public async Task Rollback_NothingToRollBack_IsInvalid()
    {
        await using var store = await PageSettingsMigrationFixture.CreateAsync();
        var request = new SiteBuilderOperationRequest { StoreId = StoreId };

        Assert.Equal(SiteBuilderOperationStatus.Invalid, (await store.StartRollbackAsync()).Status);
        Assert.Equal(SiteBuilderOperationStatus.Invalid, (await store.CreateOperations().PreviewRollbackAsync(request, store.User, Token)).Status);
        Assert.Null((await store.GetStatusAsync()).Run);
    }

    [Fact]
    public async Task Requests_AreCheckedInTheStore()
    {
        await using var store = await PageSettingsMigrationFixture.CreateAsync();
        store.Authorization = new FakeAuthorizationService(StoreId, Permissions.Update);

        var status = await store.GetStatusAsync();
        Assert.False(status.CanRun);
        Assert.Equal([Permissions.Publish], status.MissingPermissions);
        Assert.Equal(SiteBuilderOperationStatus.Forbidden, (await store.StartAsync()).Status);
        Assert.Equal(SiteBuilderOperationStatus.Forbidden, (await store.StartRollbackAsync()).Status);

        store.Authorization = new FakeAuthorizationService("another", Permissions.Update, Permissions.Publish);
        var request = new SiteBuilderOperationRequest { StoreId = StoreId };
        Assert.Equal(SiteBuilderOperationStatus.Forbidden, (await store.CreateOperations().GetStatusAsync(request, store.User, Token)).Status);
        Assert.Equal(SiteBuilderOperationStatus.Forbidden, (await store.CreateOperations().SearchDocumentsAsync(
            new PageSettingsMigrationDocumentSearchOperationRequest { StoreId = StoreId, RunId = "x", Take = 10 }, store.User, Token)).Status);
        // refused before its page is checked
        Assert.Equal(SiteBuilderOperationStatus.Forbidden, (await store.CreateOperations().SearchDocumentsAsync(
            new PageSettingsMigrationDocumentSearchOperationRequest { StoreId = StoreId, RunId = "x", Take = 0 }, store.User, Token)).Status);
        Assert.Empty(store.Payloads);
    }

    // under login on behalf the platform names the operator, as in the saves of the job
    [Fact]
    public async Task Start_RunAndJob_NameTheUserThePlatformResolves()
    {
        await using var store = await PageSettingsMigrationFixture.CreateAsync();
        store.CurrentUserName = "operator";

        var started = await store.StartAsync();

        Assert.Equal(("operator", "operator"), (started.Value.CreatedBy, Assert.Single(store.Payloads).CurrentUserName));
    }

    [Fact]
    public async Task Start_JobCannotBeQueued_LeavesNoRunBehind()
    {
        await using var store = await PageSettingsMigrationFixture.CreateAsync();
        store.Jobs.Setup(x => x.Enqueue<PageSettingsMigrationJob>(It.IsAny<object>(), It.IsAny<EnqueueOptions>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("The job storage does not answer."));

        await Assert.ThrowsAsync<InvalidOperationException>(() => store.StartAsync());

        Assert.Null((await store.GetStatusAsync()).Run);
    }

    [Fact]
    public async Task ProcessThatDiedMidRun_ReadsAsInterrupted_ANewRunMayStart_AndTheRollbackCoversWhatWasWritten()
    {
        await using var store = await PageSettingsMigrationFixture.CreateAsync();
        await store.AddGroupAsync("g1", (Published, Original));
        await store.AddGroupAsync("g2", (Published, Original));
        using var shutdown = new CancellationTokenSource();
        store.BeforeReplace = async id =>
        {
            if (id == "g2")
            {
                await shutdown.CancelAsync();
                shutdown.Token.ThrowIfCancellationRequested();
            }
        };
        var started = await store.StartAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => store.ExecuteJobAsync(shutdown.Token));
        // a killed process tells nothing at its end
        await store.UpdateRunAsync(started.Value.Id, PageSettingsMigrationState.Running, DateTime.UtcNow.AddMinutes(-9));
        Assert.Equal(PageSettingsMigrationState.Running, (await store.GetStatusAsync()).Run.State);
        Assert.Equal(SiteBuilderOperationStatus.ConcurrentChange, (await store.StartAsync()).Status);

        await store.UpdateRunAsync(started.Value.Id, PageSettingsMigrationState.Running, DateTime.UtcNow.AddMinutes(-11));
        var status = await store.GetStatusAsync();
        Assert.Equal((PageSettingsMigrationState.Interrupted, true), (status.Run.State, status.CanRollback));

        store.BeforeReplace = null;
        var (rollback, _) = await store.RollbackAsync();

        Assert.Equal((PageSettingsMigrationState.Completed, 1, 1, 0), (rollback.State, rollback.Totals.Changed, rollback.Totals.Unchanged, rollback.Totals.Skipped));
        Assert.Equal((Original, Original), (await store.ReadPageAsync("g1-Published"), await store.ReadPageAsync("g2-Published")));
    }

    [Fact]
    public async Task Shutdown_RecordsTheHistoryOfThePagesWrittenBeforeIt()
    {
        await using var store = await PageSettingsMigrationFixture.CreateAsync();
        await store.AddGroupAsync("g1", (Published, Original));
        await store.AddGroupAsync("g2", (Published, Original));
        using var shutdown = new CancellationTokenSource();
        store.BeforeReplace = async id =>
        {
            if (id == "g2")
            {
                await shutdown.CancelAsync();
                shutdown.Token.ThrowIfCancellationRequested();
            }
        };
        await store.StartAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => store.ExecuteJobAsync(shutdown.Token));

        Assert.Equal("g1", Assert.Single(Assert.Single(store.History.Records).Record.Entries).Item.Key);
    }

    [Fact]
    public async Task Shutdown_WhileABatchIsRecorded_RecordsItAfterwards()
    {
        await using var store = await PageSettingsMigrationFixture.CreateAsync();
        for (var i = 0; i < PageSettingsMigrationHistory.BatchSize; i++)
        {
            await store.AddGroupAsync($"g{i}", (Published, Original));
        }

        using var shutdown = new CancellationTokenSource();
        store.History.BeforeRecord = async cancellationToken =>
        {
            if (cancellationToken.CanBeCanceled)
            {
                await shutdown.CancelAsync();
                cancellationToken.ThrowIfCancellationRequested();
            }
        };
        await store.StartAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => store.ExecuteJobAsync(shutdown.Token));

        Assert.Equal(PageSettingsMigrationHistory.BatchSize, Assert.Single(store.History.Records).Record.Entries.Count);
    }

    [Fact]
    public async Task Shutdown_MarksTheRunInterruptedAtOnce_AndTheJobRunAgainDoesNothing()
    {
        await using var store = await PageSettingsMigrationFixture.CreateAsync();
        await store.AddGroupAsync("g1", (Published, Original));
        using var shutdown = new CancellationTokenSource();
        store.BeforeReplace = _ => shutdown.CancelAsync();
        await store.StartAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => store.ExecuteJobAsync(shutdown.Token));
        store.BeforeReplace = null;
        await store.ExecuteJobAsync(Token);

        Assert.Equal(PageSettingsMigrationState.Interrupted, (await store.GetStatusAsync()).Run.State);
        Assert.Equal(Original, await store.ReadPageAsync("g1-Published"));
    }

    [Fact]
    public async Task Job_ThatWaitedTooLong_IsNotExecuted()
    {
        await using var store = await PageSettingsMigrationFixture.CreateAsync();
        await store.AddGroupAsync("g1", (Published, Original));
        var started = await store.StartAsync();
        await store.UpdateRunAsync(started.Value.Id, PageSettingsMigrationState.Queued, DateTime.UtcNow.AddMinutes(-11));

        await store.ExecuteJobAsync(Token);

        Assert.Equal(Original, await store.ReadPageAsync("g1-Published"));
        Assert.Equal(PageSettingsMigrationState.Interrupted, (await store.GetStatusAsync()).Run.State);
    }

    [Fact]
    public async Task SaveProgress_RunThatWasSilentTooLong_HasToStop()
    {
        await using var store = await PageSettingsMigrationFixture.CreateAsync();
        var run = (await store.StartAsync()).Value;
        var runService = store.CreateRunService();

        Assert.True(await runService.SaveProgressAsync(run, [], Token));
        await store.UpdateRunAsync(run.Id, PageSettingsMigrationState.Running, DateTime.UtcNow.AddMinutes(-11));
        Assert.False(await runService.SaveProgressAsync(run, [], Token));
    }

    [Theory]
    [InlineData(PageSettingsMigrationState.Failed)]
    [InlineData(PageSettingsMigrationState.Interrupted)]
    public async Task Rollback_FailedOrInterrupted_CanBeRetried_AndWhatItRestoredIsNotReportedAsEdited(PageSettingsMigrationState state)
    {
        await using var store = await PageSettingsMigrationFixture.CreateAsync();
        await store.AddGroupAsync("g1", (Published, Original));
        await store.AddGroupAsync("g2", (Published, Original));
        await store.MoveAsync();
        store.BeforeReplace = id => id == "g2" ? throw new InvalidOperationException("The database does not answer.") : Task.CompletedTask;
        var (unfinished, _) = await store.RollbackAsync();
        Assert.Equal((PageSettingsMigrationState.Failed, 1, 1), (unfinished.State, unfinished.Totals.Changed, unfinished.Totals.Failed));
        await store.UpdateRunAsync(unfinished.Id, state, DateTime.UtcNow);
        Assert.True((await store.GetStatusAsync()).CanRollback);

        store.BeforeReplace = null;
        var (retried, _) = await store.RollbackAsync();

        Assert.Equal((PageSettingsMigrationState.Completed, 1, 1, 0),
            (retried.State, retried.Totals.Changed, retried.Totals.Unchanged, retried.Totals.Skipped));
        Assert.Equal((Original, Original), (await store.ReadPageAsync("g1-Published"), await store.ReadPageAsync("g2-Published")));
        Assert.False((await store.GetStatusAsync()).CanRollback);
    }

    [Fact]
    public async Task CanRollback_IsKeptByDryRunsAndChecks_AndEndsWithACompletedRollback_EvenOneThatLeftAPageAlone()
    {
        await using var store = await PageSettingsMigrationFixture.CreateAsync();
        await store.AddGroupAsync("g1", (Published, Original));
        var request = new SiteBuilderOperationRequest { StoreId = StoreId };
        await store.MoveAsync();
        await store.MoveAsync();
        await store.CheckAsync();

        Assert.True((await store.CreateOperations().PreviewRollbackAsync(request, store.User, Token)).Succeeded);
        var status = await store.GetStatusAsync();
        Assert.Equal((true, PageSettingsMigrationAction.Check), (status.CanRollback, status.Run.Action));

        await store.WritePageAsync("g1-Published", "{}");
        Assert.Equal(1, (await store.RollbackAsync()).Run.Totals.Skipped);
        Assert.False((await store.GetStatusAsync()).CanRollback);

        await store.WritePageAsync("g1-Published", Original);
        await store.MoveAsync();
        Assert.True((await store.GetStatusAsync()).CanRollback);
    }

    [Fact]
    public async Task Run_ThatCannotListTheStore_FailsBeforeItWritesAnything()
    {
        await using var store = await PageSettingsMigrationFixture.CreateAsync();
        await store.AddGroupAsync("g1", (Published, Original));
        var paths = new Mock<VirtoCommerce.ContentModule.Core.Services.IContentPathResolver>();
        paths.Setup(x => x.GetContentBasePath(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>())).Throws(new InvalidOperationException("secret detail"));
        store.PathResolver = paths.Object;

        var (run, _) = await store.MoveAsync();

        Assert.Equal(PageSettingsMigrationState.Failed, run.State);
        Assert.DoesNotContain("secret", run.Error, StringComparison.Ordinal);
        Assert.Equal(Original, await store.ReadPageAsync("g1-Published"));
    }

    [Theory]
    [InlineData("themes/s1/default/content/templates/product.json", true)]
    [InlineData("themes/s1/default/templates/product.json", false)]
    public async Task Run_TellsOfAProductTemplate_AndLeavesIt(string file, bool expected)
    {
        await using var store = await PageSettingsMigrationFixture.CreateAsync();
        store.Blobs.Files[file] = Original;

        var (run, _) = await store.MoveAsync();

        Assert.Equal(expected, run.HasProductTemplate);
        Assert.Empty(store.Blobs.Written);
    }

    [Fact]
    public async Task SearchDocuments_ThousandsOfThem_ArePaged_TheSkippedAndFailedFirst()
    {
        await using var store = await PageSettingsMigrationFixture.CreateAsync();
        var run = (await store.StartAsync()).Value;
        var documents = Enumerable.Range(0, 5000).Select(i => new PageSettingsMigrationDocument
        {
            Id = $"g{i}",
            Outcome = (i % 1000) switch
            {
                1 => PageSettingsMigrationOutcome.Skipped,
                2 => PageSettingsMigrationOutcome.Failed,
                3 => PageSettingsMigrationOutcome.Unchanged,
                _ => PageSettingsMigrationOutcome.Changed,
            },
        }).ToList();
        await store.CreateRunService().FinishAsync(run, PageSettingsMigrationState.Completed, documents, Token);

        var all = await SearchAsync(store, run.Id, outcome: null, skip: 0, take: 20);
        Assert.Equal((4995, 20), (all.TotalCount, all.Results.Count));
        Assert.Equal(10, all.Results.TakeWhile(x => x.Outcome != PageSettingsMigrationOutcome.Changed).Count());
        Assert.Equal(5, (await SearchAsync(store, run.Id, PageSettingsMigrationOutcome.Unchanged, skip: 0, take: 20)).TotalCount);
        Assert.Equal(["g4998", "g4999"], (await SearchAsync(store, run.Id, outcome: null, skip: 4993, take: 20)).Results.Select(x => x.Id));

        var missing = new PageSettingsMigrationDocumentSearchOperationRequest { StoreId = StoreId, RunId = "unknown", Take = 20 };
        Assert.Equal(SiteBuilderOperationStatus.NotFound, (await store.CreateOperations().SearchDocumentsAsync(missing, store.User, Token)).Status);
    }

    [Theory]
    [InlineData(null, 0, 20)]
    [InlineData("run", -1, 20)]
    [InlineData("run", 0, 0)]
    [InlineData("run", 0, 1001)]
    public async Task SearchDocuments_WithoutARunOrWithAPageOutOfRange_IsInvalid(string runId, int skip, int take)
    {
        await using var store = await PageSettingsMigrationFixture.CreateAsync();
        var request = new PageSettingsMigrationDocumentSearchOperationRequest { StoreId = StoreId, RunId = runId, Skip = skip, Take = take };

        var result = await store.CreateOperations().SearchDocumentsAsync(request, store.User, Token);

        Assert.Equal(SiteBuilderOperationStatus.Invalid, result.Status);
        Assert.NotEmpty(result.Error);
    }

    private static async Task<PageSettingsMigrationDocumentSearchResult> SearchAsync(PageSettingsMigrationFixture store, string runId,
        PageSettingsMigrationOutcome? outcome, int skip, int take)
    {
        var request = new PageSettingsMigrationDocumentSearchOperationRequest { StoreId = StoreId, RunId = runId, Outcome = outcome, Skip = skip, Take = take };

        return (await store.CreateOperations().SearchDocumentsAsync(request, store.User, Token)).Value;
    }

    private static PageSettingsMigrationController Controller(PageSettingsMigrationFixture store) => new(store.CreateOperations())
    {
        ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = store.User } },
    };
}
