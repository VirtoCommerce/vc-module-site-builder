using VirtoCommerce.SiteBuilder.Core.Models;

namespace VirtoCommerce.SiteBuilder.Data.Services;

/// <summary>A backup without the content it keeps.</summary>
public sealed record PageSettingsMigrationBackup(string Id, PageSettingsMigrationKind Kind, string DocumentId, PageSettingsMigrationVersion Version,
    string WrittenContentVersion);
