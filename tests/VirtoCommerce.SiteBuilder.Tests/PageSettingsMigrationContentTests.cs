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

    [Fact]
    public void FindOriginal_EmptiedByAWrite_TakesTheNewestBackup()
    {
        var outcome = PageSettingsMigrationContent.FindOriginal(string.Empty, [Backup("newer", Third), Backup("older", Third)],
            new Dictionary<string, string> { ["newer"] = Second, ["older"] = First }, out var original);

        Assert.Equal((PageSettingsMigrationOutcome.Changed, Second), (outcome, original));
    }

    private static PageSettingsMigrationBackup Backup(string id, string written) =>
        new(id, PageSettingsMigrationKind.FilePage, "pages/about.page", PageSettingsMigrationVersion.Published, PageSettingsMigrationContent.GetContentVersion(written));
}
