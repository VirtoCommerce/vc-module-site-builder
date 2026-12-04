namespace VirtoCommerce.SiteBuilder.Core.Models;

public enum PageSettingsMigrationState
{
    Queued,
    Running,
    Completed,
    Failed,

    /// <summary>It stopped before its end: it told nothing for too long, no worker took it in time, or the platform stopped its job.</summary>
    Interrupted,
}
