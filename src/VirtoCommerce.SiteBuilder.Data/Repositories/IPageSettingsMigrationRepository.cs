using VirtoCommerce.SiteBuilder.Data.Models;
using VirtoCommerce.Platform.Core.Common;

namespace VirtoCommerce.SiteBuilder.Data.Repositories;

public interface IPageSettingsMigrationRepository : IRepository
{
    IQueryable<PageSettingsMigrationRunEntity> PageSettingsMigrationRuns { get; }

    IQueryable<PageSettingsMigrationBackupEntity> PageSettingsMigrationBackups { get; }
}
