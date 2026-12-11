using System.ComponentModel;
using System.Text.Json.Serialization;

namespace VirtoCommerce.SiteBuilder.MCP.Services;

public sealed class LinkListInput
{
    [JsonPropertyName("name")]
    [Description("Name of the list, the one a 'menu' setting holds. The same name in another language is the same menu in that language.")]
    public string Name { get; set; }

    [JsonPropertyName("language")]
    [Description("Language of the list, for example 'en-US'. Omit it for the store's default language.")]
    public string Language { get; set; }

    [JsonPropertyName("links")]
    [Description("All links of the list, in order.")]
    public LinkInput[] Links { get; set; }
}

public sealed class LinkInput
{
    [JsonPropertyName("title")]
    [Description("Text of the link.")]
    public string Title { get; set; }

    [JsonPropertyName("url")]
    [Description("Address: a path of the store such as '/catalog', an http or https address, or a mailto: or tel: link.")]
    public string Url { get; set; }

    [JsonPropertyName("links")]
    [Description("Sub-links, one level; they are saved as the list named as this link's title. Omit it to leave that list as it is, pass an empty list to show none.")]
    public LinkInput[] Links { get; set; }
}
