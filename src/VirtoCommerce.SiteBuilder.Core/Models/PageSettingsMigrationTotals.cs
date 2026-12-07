namespace VirtoCommerce.SiteBuilder.Core.Models;

public class PageSettingsMigrationTotals
{
    public int Changed { get; set; }

    public int ChangedPublished { get; set; }

    public int Unchanged { get; set; }

    public int Skipped { get; set; }

    /// <summary>Skipped until an editor's work is published, after which they still have settings to move.</summary>
    public int Deferred { get; set; }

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
                Deferred += document.Reason is PageSettingsMigrationReasons.LiveBehind or PageSettingsMigrationReasons.UnpublishedDraft ? 1 : 0;
                break;
            case PageSettingsMigrationOutcome.Failed:
                Failed++;
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(document), document.Outcome, null);
        }
    }
}
