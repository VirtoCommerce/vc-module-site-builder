namespace VirtoCommerce.SiteBuilder.Core.Theme;

public class ThemeTemplateDeleteResult
{
    public string Key { get; set; }

    /// <summary>The template's file, with the theme folder, e.g. "default/templates/product.with-video.json".</summary>
    public string Path { get; set; }

    /// <summary>
    /// The template was published: its draft now deletes it, the theme's next publication removes it, and a Discard of the draft brings it back.
    /// <c>false</c> for a template that was never published, whose draft, its only copy, is removed at once.
    /// </summary>
    public bool Published { get; set; }

    /// <summary>The rules and pages that name the template; with any, nothing is deleted.</summary>
    public IList<ThemeTemplateReference> References { get; set; } = [];
}
