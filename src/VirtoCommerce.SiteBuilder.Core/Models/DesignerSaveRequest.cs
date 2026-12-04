using VirtoCommerce.Platform.Core.Common;

namespace VirtoCommerce.SiteBuilder.Core.Models;

public class DesignerSaveRequest : ICloneable
{
    public DesignerSavePage Page { get; set; }

    public IList<DesignerSaveFile> ThemeFiles { get; set; } = [];

    /// <summary>
    /// Merges what was saved by someone else since the page or a theme file was read, by the base content each sends: the parts only one side
    /// changed are kept from that side, and the parts both changed take the side their resolutions pick. A part both changed without a resolution
    /// refuses the save, as a stale version does, with what each side changed.
    /// </summary>
    public bool Merge { get; set; }

    public virtual object Clone()
    {
        var result = (DesignerSaveRequest)MemberwiseClone();
        result.Page = Page?.CloneTyped();
        result.ThemeFiles = ThemeFiles?.Select(x => x?.CloneTyped()).ToList();

        return result;
    }
}
