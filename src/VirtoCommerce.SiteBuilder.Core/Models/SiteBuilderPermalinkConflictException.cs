namespace VirtoCommerce.SiteBuilder.Core.Models;

/// <summary>
/// A change of settings that a published page passes on would make it replace other published pages with its permalink for the same visitors
/// (Certain conflicts): nothing was changed.
/// </summary>
public sealed class SiteBuilderPermalinkConflictException(IList<SiteBuilderPermalinkUsage> conflicts)
    : Exception(GetMessage(conflicts))
{
    public IList<SiteBuilderPermalinkUsage> Conflicts { get; } = conflicts ?? [];

    /// <summary>The message of a change of the settings of a published page, which, unlike publishing it, cannot unpublish the other pages.</summary>
    public static string GetMessage(IEnumerable<SiteBuilderPermalinkUsage> conflicts)
    {
        var names = string.Join(", ", (conflicts ?? []).Select(x => $"'{x.Name}'"));
        return $"Pages {names} are published with the same permalink for the same visitors, which this published page would then replace. " +
               "Unpublish them, or change the permalink or the audience, first.";
    }
}
