namespace VirtoCommerce.SiteBuilder.Core.Theme;

/// <summary>The whole folder of a theme's design: a file it leaves out is deleted, and no files delete the design.</summary>
public class ThemeDesignSourcesSaveRequest
{
    /// <summary>The design's name, as "sb-acme".</summary>
    public string Theme { get; set; }

    /// <summary>The sources by their path in the design's folder, as "designs/sb-acme/index.scss"; required, and empty to delete the design.</summary>
    public IDictionary<string, string> Files { get; set; }

    /// <summary>The sources hash the files were read at, required; empty when the theme had no design.</summary>
    public string BaseHash { get; set; }

    /// <summary>The name the owner gives the design, as "Acme spring": a new one is made with it, another one renamed; null keeps its title.</summary>
    public string Title { get; set; }

    /// <summary>True checks the save and answers the design it would leave, without saving it.</summary>
    public bool DryRun { get; set; }
}
