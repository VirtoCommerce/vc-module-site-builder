namespace VirtoCommerce.SiteBuilder.Core.Models;

public enum PageSettingsMigrationAction
{
    Check,
    Move,
    Rollback,
}

public enum PageSettingsMigrationState
{
    Queued,
    Running,
    Completed,
    Failed,

    /// <summary>It told nothing for too long: the process that ran it is gone.</summary>
    Interrupted,
}

/// <summary>A check, a move or a rollback of a store's page settings.</summary>
public class PageSettingsMigrationRun
{
    public string Id { get; set; }

    public PageSettingsMigrationAction Action { get; set; }

    public PageSettingsMigrationState State { get; set; }

    public string CreatedBy { get; set; }

    public DateTime CreatedDate { get; set; }

    public DateTime? FinishedDate { get; set; }

    /// <summary>Of pages: one page can be several documents of the report.</summary>
    public int ProcessedCount { get; set; }

    public int TotalCount { get; set; }

    /// <summary>Why the run failed, or what a completed one could not reach.</summary>
    public string Error { get; set; }

    /// <summary>The theme holds a product template, which the storefront does not read and a run never changes.</summary>
    public bool HasProductTemplate { get; set; }

    public PageSettingsMigrationTotals Totals { get; set; } = new();
}
