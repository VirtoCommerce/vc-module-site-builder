namespace VirtoCommerce.SiteBuilder.Core.Models;

/// <summary>
/// The answer to a save refused because something it writes was saved by someone else since it was read: each such object with its current
/// version and content, and, when the save sent the version it started from, what each side changed.
/// </summary>
public class DesignerSaveConflict
{
    public string Error { get; set; }

    /// <summary>The page, when it is one that changed; <c>null</c> otherwise.</summary>
    public DesignerSaveConflictObject Page { get; set; }

    /// <summary>The theme files that changed.</summary>
    public IList<DesignerSaveConflictObject> ThemeFiles { get; set; } = [];
}

public class DesignerSaveConflictObject
{
    /// <summary>The group id of a database page, or the path of a theme file.</summary>
    public string Id { get; set; }

    /// <summary>The current version: a save sending it writes over the other version.</summary>
    public string ETag { get; set; }

    /// <summary>The current content.</summary>
    public string Content { get; set; }

    /// <summary>
    /// What each side changed since the version the save started from; <c>null</c> when the save did not send that version
    /// (<see cref="DesignerSavePage.BaseContent"/>, <see cref="DesignerSaveFile.BaseContent"/>).
    /// </summary>
    public IList<ContentMergeChange> Changes { get; set; }
}
