using System.Security.Claims;

namespace VirtoCommerce.SiteBuilder.Data.Services;

/// <param name="RunId"><c>null</c> for a dry run that is not stored.</param>
/// <param name="History">Where the changed database pages are recorded; unused on a dry run.</param>
public sealed record PageSettingsMigrationContext(string StoreId, string RunId, bool DryRun, ClaimsPrincipal User, PageSettingsMigrationHistory History);
