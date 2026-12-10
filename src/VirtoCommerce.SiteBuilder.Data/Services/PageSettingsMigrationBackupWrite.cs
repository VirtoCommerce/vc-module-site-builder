using VirtoCommerce.SiteBuilder.Core.Models;

namespace VirtoCommerce.SiteBuilder.Data.Services;

public sealed record PageSettingsMigrationBackupWrite(PageSettingsMigrationKind Kind, string DocumentId, PageSettingsMigrationVersion Version,
    string OriginalContent, string WrittenContent);
