namespace VirtoCommerce.SiteBuilder.Core.Models;

/// <summary>What the user can do with the page settings of a store, and the store's latest run.</summary>
public class PageSettingsMigrationStatus
{
    public bool CanRun { get; set; }

    public IList<string> MissingPermissions { get; set; } = [];

    /// <summary>The store's current schema catalog has the section types the settings move to.</summary>
    public bool StorefrontReady { get; set; }

    public IList<string> MissingSections { get; set; } = [];

    public bool CanRollback { get; set; }

    /// <summary><c>null</c> for a store that had none.</summary>
    public PageSettingsMigrationRun Run { get; set; }
}
