using VirtoCommerce.Platform.Core.Common;

namespace VirtoCommerce.SiteBuilder.Core.Models;

public class DesignerSaveRequest : ICloneable
{
    public DesignerSavePage Page { get; set; }

    public IList<DesignerSaveFile> ThemeFiles { get; set; } = [];

    /// <summary>
    /// Merges each object that sends its base content with the version at its eTag, the one a refused save answered; a part both sides changed needs a
    /// resolution.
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
