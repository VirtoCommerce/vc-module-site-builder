namespace VirtoCommerce.SiteBuilder.Core.Models;

public enum DraftDiscardStatus
{
    Discarded,
    NoDraft,

    /// <summary>Nothing of the page or blog article is published: its draft is the only copy and stays.</summary>
    OnlyCopy,
}
