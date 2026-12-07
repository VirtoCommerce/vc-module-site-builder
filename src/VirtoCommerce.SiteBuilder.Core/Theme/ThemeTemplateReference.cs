namespace VirtoCommerce.SiteBuilder.Core.Theme;

/// <summary>A template rule or a page that names a template: while one does, the template cannot be deleted.</summary>
public class ThemeTemplateReference
{
    public const string RuleKind = "rule";
    public const string PageKind = "page";

    /// <summary><see cref="RuleKind"/> or <see cref="PageKind"/>.</summary>
    public string Kind { get; set; }

    /// <summary>The rule's id, or the page's (its page group's) id.</summary>
    public string Id { get; set; }

    /// <summary>For a rule, the page type of its list: product, category or page.</summary>
    public string PageType { get; set; }

    /// <summary>For a page, its name.</summary>
    public string Name { get; set; }

    /// <summary>For a rule, its position in the list of its page type, counted from 1.</summary>
    public int? Position { get; set; }

    /// <summary>For a page, its permalink.</summary>
    public string Permalink { get; set; }

    /// <summary>For a page, its language.</summary>
    public string CultureName { get; set; }

    /// <summary>For a page, whether its published version names the template, or only its draft.</summary>
    public bool Published { get; set; }
}
