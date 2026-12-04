namespace VirtoCommerce.SiteBuilder.Core.Models;

public enum DraftDiscardStatus
{
    Discarded,
    NoDraft,

    /// <summary>Nothing of the page is published: its draft is the only copy and stays.</summary>
    OnlyCopy,
}
