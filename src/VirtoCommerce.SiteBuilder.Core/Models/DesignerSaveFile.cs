namespace VirtoCommerce.SiteBuilder.Core.Models;

public class DesignerSaveFile : ICloneable
{
    /// <summary>The theme folder and the file path: "default/sections/header-group.json".</summary>
    public string Path { get; set; }

    public string Content { get; set; }

    public string ETag { get; set; }

    /// <summary>
    /// The content at <see cref="ETag"/>, which the save started from. With it, a save refused because the content was saved by someone else
    /// meanwhile tells what each side changed, and a save with <see cref="DesignerSaveRequest.Merge"/> merges the two.
    /// </summary>
    public string BaseContent { get; set; }

    /// <summary>
    /// For a save with <see cref="DesignerSaveRequest.Merge"/>: the side, "mine" or "theirs", each part both sides changed takes, by
    /// <see cref="ContentMergeChange.Key"/>.
    /// </summary>
    public IDictionary<string, string> Resolutions { get; set; }

    public virtual object Clone() => MemberwiseClone();
}
