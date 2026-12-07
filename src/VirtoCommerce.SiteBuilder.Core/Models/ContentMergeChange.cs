namespace VirtoCommerce.SiteBuilder.Core.Models;

/// <summary>
/// One part of a document changed since the version both sides started from: a section, a page setting, the order of the sections,
/// or a property of a document that holds no sections. <see cref="Mine"/> and <see cref="Theirs"/> tell what each side did to it.
/// </summary>
public class ContentMergeChange
{
    /// <summary>Names the part in <see cref="DesignerSaveFile.Resolutions"/>: "section:hero1", "setting:seoInfo", "property:light", "order" or "document".</summary>
    public string Key { get; set; }

    /// <summary>One of <see cref="ContentMergeKinds"/>.</summary>
    public string Kind { get; set; }

    /// <summary>The id of the section, the setting or the property; <c>null</c> for the order and the whole document.</summary>
    public string Id { get; set; }

    /// <summary>The type of the section, as either side has it.</summary>
    public string Type { get; set; }

    /// <summary>What the save did to it, one of <see cref="ContentMergeActions"/>; <c>null</c> when it left it alone.</summary>
    public string Mine { get; set; }

    /// <summary>What the version saved meanwhile did to it, one of <see cref="ContentMergeActions"/>; <c>null</c> when it left it alone.</summary>
    public string Theirs { get; set; }

    /// <summary>Both sides changed it, differently: one of them has to be picked.</summary>
    public bool Conflict { get; set; }

    /// <summary>The side a conflict takes, "mine" or "theirs", as the save picked it; <c>null</c> while it is not picked.</summary>
    public string Resolution { get; set; }
}

public static class ContentMergeKinds
{
    public const string Section = "section";
    public const string Setting = "setting";
    public const string Order = "order";
    public const string Property = "property";
    public const string Document = "document";
}

public static class ContentMergeActions
{
    public const string Added = "added";
    public const string Changed = "changed";
    public const string Removed = "removed";
    public const string Moved = "moved";
}

public static class ContentMergeSides
{
    public const string Mine = "mine";
    public const string Theirs = "theirs";
}
