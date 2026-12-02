using VirtoCommerce.SiteBuilder.Core.Models;

namespace VirtoCommerce.SiteBuilder.Core.Services;

/// <summary>Replaces stored contents of a page group in place, the published one included, without publishing anything.</summary>
public interface IGroupedPageContentReplacementService
{
    /// <summary>
    /// Writes every content in one transaction under the lock of the group, as it is given: it is not sanitized, and the settings, the statuses and
    /// the source revision of the group stay. The events of a grouped save are raised, so the search index follows.
    /// </summary>
    /// <exception cref="SiteBuilderContentConflictException">A page is gone, or at another status or content: nothing is written.</exception>
    Task ReplaceContentAsync(string groupId, IList<GroupedPageContentReplacement> replacements, CancellationToken cancellationToken = default);
}
