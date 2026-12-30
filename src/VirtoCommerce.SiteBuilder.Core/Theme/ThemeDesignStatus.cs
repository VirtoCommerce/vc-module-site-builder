namespace VirtoCommerce.SiteBuilder.Core.Theme;

/// <summary>Where an own design stands against the store's publication.</summary>
public static class ThemeDesignStatus
{
    /// <summary>Never published.</summary>
    public const string New = "new";

    /// <summary>Published, with changes since.</summary>
    public const string Changed = "changed";

    /// <summary>Published as it is.</summary>
    public const string Published = "published";

    /// <summary>Deleted since the last publication, which removes it.</summary>
    public const string Deleted = "deleted";

    /// <summary>Its sources are cut short: it can only be deleted, or its sources saved again.</summary>
    public const string Broken = "broken";
}
