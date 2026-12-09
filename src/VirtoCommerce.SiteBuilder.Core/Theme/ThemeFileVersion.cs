namespace VirtoCommerce.SiteBuilder.Core.Theme;

public class ThemeFileVersion
{
    /// <summary>Path in the store's theme storage, e.g. "default/templates/product.json".</summary>
    public string Path { get; set; }

    public string ETag { get; set; }

    /// <summary>The draft deletes a template: the publication removes the live file.</summary>
    public bool Deleted { get; set; }

    public IList<string> Warnings { get; set; } = [];
}
