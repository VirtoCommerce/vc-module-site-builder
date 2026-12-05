namespace VirtoCommerce.SiteBuilder.Core.Models;

/// <summary>The documents of a run by outcome.</summary>
public class PageSettingsMigrationTotals
{
    public int Changed { get; set; }

    public int ChangedPublished { get; set; }

    public int Unchanged { get; set; }

    public int Skipped { get; set; }

    public int Failed { get; set; }

    public virtual void Add(PageSettingsMigrationDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);

        switch (document.Outcome)
        {
            case PageSettingsMigrationOutcome.Changed:
                Changed++;
                ChangedPublished += document.Version == PageSettingsMigrationVersion.Published ? 1 : 0;
                break;
            case PageSettingsMigrationOutcome.Unchanged:
                Unchanged++;
                break;
            case PageSettingsMigrationOutcome.Skipped:
                Skipped++;
                break;
            case PageSettingsMigrationOutcome.Failed:
                Failed++;
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(document), document.Outcome, null);
        }
    }
}
