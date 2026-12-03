namespace VirtoCommerce.SiteBuilder.Core.Models;

/// <summary>A three-way merge of a document: the version both sides started from, the one being saved, and the one saved meanwhile.</summary>
public class ContentMergeResult
{
    /// <summary>The merged document, with every conflict taking its picked side; <c>null</c> while a conflict is not picked.</summary>
    public string Content { get; set; }

    /// <summary>The parts either side changed, conflicts included.</summary>
    public IList<ContentMergeChange> Changes { get; set; } = [];

    public bool HasConflicts => Changes.Any(x => x.Conflict);

    public bool IsResolved => Changes.All(x => !x.Conflict || x.Resolution != null);
}
