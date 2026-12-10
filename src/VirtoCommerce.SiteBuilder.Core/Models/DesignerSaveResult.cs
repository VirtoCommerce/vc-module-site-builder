using VirtoCommerce.SiteBuilder.Core.Theme;

namespace VirtoCommerce.SiteBuilder.Core.Models;

public class DesignerSaveResult : ContentSaveResult
{
    public string ETag { get; set; }

    public IList<ThemeFileVersion> ThemeFiles { get; set; } = [];

    /// <summary>The save merged someone else's version: what it saved is not what was sent, so the caller reads it again.</summary>
    public bool Merged { get; set; }
}
