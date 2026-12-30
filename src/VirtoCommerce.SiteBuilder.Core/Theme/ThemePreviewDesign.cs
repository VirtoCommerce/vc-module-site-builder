using Newtonsoft.Json;

namespace VirtoCommerce.SiteBuilder.Core.Theme;

/// <summary>A design by its drafts: an own one has its CSS inline, as no published file holds it.</summary>
public class ThemePreviewDesign : ThemeSnapshotDesign
{
    [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
    public string Css { get; set; }
}
