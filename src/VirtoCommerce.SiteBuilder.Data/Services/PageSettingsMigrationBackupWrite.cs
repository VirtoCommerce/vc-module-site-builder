using VirtoCommerce.SiteBuilder.Core.Models;

namespace VirtoCommerce.SiteBuilder.Data.Services;

/// <summary>A document as it is before a run writes it, and what the run writes.</summary>
public sealed record PageSettingsMigrationBackupWrite(PageSettingsMigrationKind Kind, string DocumentId, PageSettingsMigrationVersion Version,
    string OriginalContent, string WrittenContent);
