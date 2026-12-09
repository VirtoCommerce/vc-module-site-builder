using System.ComponentModel;
using System.Text.Json.Serialization;

namespace VirtoCommerce.SiteBuilder.MCP.Services;

public sealed class ThemeFontInput
{
    [JsonPropertyName("source")]
    [Description("google: a Google Fonts family, which the visitor's browser loads from Google. file: font files of the asset library.")]
    public string Source { get; set; }

    [JsonPropertyName("family")]
    [Description("The family's name as Google Fonts writes it, or the name to give the files' font. Letters, digits and spaces.")]
    public string Family { get; set; }

    [JsonPropertyName("weights")]
    [Description("google: the weights to load, 100 to 900 by 100, each once; the family must have them all, or none loads. 400 when left out.")]
    public int[] Weights { get; set; }

    [JsonPropertyName("italic")]
    [Description("google: true to load the italic too.")]
    public bool? Italic { get; set; }

    [JsonPropertyName("files")]
    [Description("file: 1 to 8 font files.")]
    public ThemeFontFileInput[] Files { get; set; }
}

public sealed class ThemeFontFileInput
{
    [JsonPropertyName("url")]
    [Description("Address of a .woff2, .woff, .ttf or .otf file of the asset library, as search_assets returns it.")]
    public string Url { get; set; }

    [JsonPropertyName("weight")]
    [Description("The file's weight, 100 to 900; 400 when left out.")]
    public int? Weight { get; set; }

    [JsonPropertyName("style")]
    [Description("normal or italic; normal when left out.")]
    public string Style { get; set; }
}
