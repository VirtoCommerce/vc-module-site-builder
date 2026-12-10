using VirtoCommerce.SiteBuilder.Core.Models;

namespace VirtoCommerce.SiteBuilder.Data.Services;

/// <summary>A page as it is named now, and the backups of its documents, newest first.</summary>
public sealed record PageSettingsMigrationBackedUpPage(PageSettingsMigrationDocument Page, IList<PageSettingsMigrationBackup> Backups);
