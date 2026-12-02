namespace VirtoCommerce.SiteBuilder.Core.Models;

public enum PageSettingsMigrationKind
{
    DatabasePage,
    FilePage,
}

public enum PageSettingsMigrationVersion
{
    Draft,
    Published,
}

public enum PageSettingsMigrationOutcome
{
    Changed,
    Unchanged,
    Skipped,
    Failed,
}

/// <summary>What a run did, or a check would do, with the draft or the published version of one page.</summary>
public class PageSettingsMigrationDocument
{
    public PageSettingsMigrationKind Kind { get; set; }

    /// <summary>The group id of a database page; the content type and the path of a file page.</summary>
    public string Id { get; set; }

    public string Name { get; set; }

    /// <summary>The permalink of a database page; the path of a file page in its content type.</summary>
    public string Path { get; set; }

    public string Language { get; set; }

    public PageSettingsMigrationVersion Version { get; set; }

    public PageSettingsMigrationOutcome Outcome { get; set; }

    /// <summary>Why it was skipped or failed: one of <see cref="PageSettingsMigrationReasons"/>.</summary>
    public string Reason { get; set; }

    public bool AddedBreadcrumbs { get; set; }

    public bool AddedHeading { get; set; }
}
