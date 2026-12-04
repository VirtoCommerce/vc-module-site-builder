namespace VirtoCommerce.SiteBuilder.Core.Models;

/// <summary>What <see cref="Services.IDesignerContentService.ReconcileAsync"/> found in a save against the versions stored now.</summary>
public class DesignerSaveMerge
{
    /// <summary>The page or a theme file was merged with the version saved meanwhile: the save writes the merge.</summary>
    public bool Merged { get; set; }

    /// <summary>The changes to save: a copy of the request's, each merged object at the version stored now with the merged content.</summary>
    public DesignerSaveRequest Changes { get; set; }

    /// <summary>What is still stale, or a conflict not picked; <c>null</c> when the save can go on.</summary>
    public DesignerSaveConflict Conflict { get; set; }
}
