using VirtoCommerce.SiteBuilder.Data.Models;
using VirtoCommerce.Platform.Core.Common;

namespace VirtoCommerce.SiteBuilder.Data.Repositories;

/// <summary>The runs of the page settings move, and the originals a rollback restores.</summary>
public interface IPageSettingsMigrationRepository : IRepository
{
    IQueryable<PageSettingsMigrationRunEntity> PageSettingsMigrationRuns { get; }

    IQueryable<PageSettingsMigrationBackupEntity> PageSettingsMigrationBackups { get; }
}
