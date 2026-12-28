namespace VirtoCommerce.SiteBuilder.Core.Models;

public class SiteBuilderFilePagePreviewRequest : SiteBuilderFilePageQueryRequest
{
    /// <summary>The version of the page in git, by its commit; <c>null</c> for the user's draft, else what is published.</summary>
    public string Ref { get; set; }

    /// <summary>The <see cref="PreviewThemeLink.Link"/> the storefront is to show the page with; <c>null</c> for the published look.</summary>
    public string ThemePreview { get; set; }

    /// <summary>light or dark, for <see cref="ThemePreview"/>; <c>null</c> to leave it to the storefront.</summary>
    public string ColorScheme { get; set; }
}
