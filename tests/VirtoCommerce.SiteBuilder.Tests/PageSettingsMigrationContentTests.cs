using System.Collections.Generic;
using VirtoCommerce.SiteBuilder.Core.Models;
using VirtoCommerce.SiteBuilder.Data.Services;
using Xunit;

namespace VirtoCommerce.SiteBuilder.Tests;

public class PageSettingsMigrationContentTests
{
    private const string First = """{"v":1}""";
    private const string Second = """{"v":2}""";
    private const string Third = """{"v":3}""";

    // a run whose page is what an older run wrote: the rollback goes back past both
    [Fact]
    public void FindOriginal_BackupOfWhatAnOlderRunWrote_GoesBackToTheOlderOriginal()
    {
        var outcome = PageSettingsMigrationContent.FindOriginal(Third, [Backup("newer", Third), Backup("older", Second)],
            new Dictionary<string, string> { ["newer"] = Second, ["older"] = First }, out var original);

        Assert.Equal((PageSettingsMigrationOutcome.Changed, First), (outcome, original));
    }

    // only the caller knows whether storage emptied it
    [Fact]
    public void FindOriginal_EmptyDocument_StaysAsItIs()
    {
        var outcome = PageSettingsMigrationContent.FindOriginal(string.Empty, [Backup("newer", Third)],
            new Dictionary<string, string> { ["newer"] = Second }, out var original);

        Assert.Equal((PageSettingsMigrationOutcome.Skipped, null), (outcome, original));
    }

    [Fact]
    public void FindEmptiedOriginal_TakesTheNewestBackup()
    {
        var original = PageSettingsMigrationContent.FindEmptiedOriginal([Backup("newer", Third), Backup("older", Third)],
            new Dictionary<string, string> { ["newer"] = Second, ["older"] = First });

        Assert.Equal(Second, original);
    }

    private static PageSettingsMigrationBackup Backup(string id, string written) =>
        new(id, PageSettingsMigrationKind.FilePage, "pages/about.page", PageSettingsMigrationVersion.Published, PageSettingsMigrationContent.GetContentVersion(written));
}
