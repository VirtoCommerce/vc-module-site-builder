namespace VirtoCommerce.SiteBuilder.Core.Theme;

public sealed record ThemeSnapshot(string StoreId, string CultureName, int Publication, string Content, IReadOnlyList<string> Menus)
{
    /// <summary>The publication of the snapshot of a theme no one has published yet, built from its live files; publications start at 1.</summary>
    public const int UnpublishedPublication = 0;
}
