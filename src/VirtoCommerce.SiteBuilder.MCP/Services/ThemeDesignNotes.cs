namespace VirtoCommerce.SiteBuilder.MCP.Services;

/// <summary>
/// What an agent is told about the design a store shows, in the same words from every tool.
/// </summary>
public static class ThemeDesignNotes
{
    public static string OwnDesignReplacesLook(string design) =>
        $"The store is to show its own design {design}, whose colors and styles replace the theme's palette and styles: " +
        "read them with get_theme_design and change them with edit_theme_design, not edit_theme_draft.";
}
