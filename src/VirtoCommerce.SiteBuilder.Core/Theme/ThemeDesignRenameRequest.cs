namespace VirtoCommerce.SiteBuilder.Core.Theme;

/// <summary>Another name the owner gives an own design: its title only, as the design's technical name never changes.</summary>
public class ThemeDesignRenameRequest
{
    /// <summary>The design, as "sb-acme"; null for the one the store shows, or the only one.</summary>
    public string Theme { get; set; }

    /// <summary>The new title, as "Acme spring".</summary>
    public string Title { get; set; }

    /// <summary>The design's sources hash the renaming was asked at; null renames it whatever its sources are.</summary>
    public string BaseHash { get; set; }

    /// <summary>True checks the renaming and answers the design it would leave, without saving it.</summary>
    public bool DryRun { get; set; }
}
