namespace VirtoCommerce.SiteBuilder.Core.Models;

public enum PageSettingsMigrationState
{
    Queued,
    Running,
    Completed,
    Failed,

    /// <summary>Silent for too long, never picked up by a worker, or stopped with the platform.</summary>
    Interrupted,
}
