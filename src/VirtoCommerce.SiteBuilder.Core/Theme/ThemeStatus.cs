namespace VirtoCommerce.SiteBuilder.Core.Theme;

public class ThemeStatus
{
    public int? Publication { get; set; }

    /// <summary>By their path in the theme, e.g. "templates/product.json".</summary>
    public IList<string> Drafts { get; set; } = [];

    /// <summary>Those of <see cref="Drafts"/> with no live file: the draft is the file's only copy, so a Discard deletes the file.</summary>
    public IList<string> NewDrafts { get; set; } = [];

    /// <summary>
    /// Those of <see cref="Drafts"/> that delete a template: the theme's next publication removes the template, and a Discard of the draft brings
    /// it back.
    /// </summary>
    public IList<string> DeletedDrafts { get; set; } = [];

    /// <summary>
    /// The version of every draft a publication would put live, by its path with the theme folder: a publication sent them is refused once the
    /// drafts are not these any more.
    /// </summary>
    public IDictionary<string, string> DraftVersions { get; set; } = new Dictionary<string, string>(StringComparer.Ordinal);
}
