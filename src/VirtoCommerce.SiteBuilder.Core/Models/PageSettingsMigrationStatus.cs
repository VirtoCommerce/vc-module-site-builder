namespace VirtoCommerce.SiteBuilder.Core.Models;

public class PageSettingsMigrationStatus
{
    public bool CanRun { get; set; }

    public IList<string> MissingPermissions { get; set; } = [];

    /// <summary>The store's current schema catalog has the section types the settings move to.</summary>
    public bool StorefrontReady { get; set; }

    public IList<string> MissingSections { get; set; } = [];

    public bool CanRollback { get; set; }

    public PageSettingsMigrationRun Run { get; set; }
}
