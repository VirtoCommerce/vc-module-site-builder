using VirtoCommerce.SiteBuilder.Core.Models;

namespace VirtoCommerce.SiteBuilder.Data.Services;

public interface IGroupedPageContentReplacementService
{
    /// <summary>
    /// Writes the contents as given, the published one included, in one transaction under the group's lock, without publishing or normalizing the group:
    /// its settings, statuses and source revision stay. Not sanitized: the sanitizer would rewrite stored HTML. Raises the grouped-save events, so the search index follows.
    /// </summary>
    /// <exception cref="SiteBuilderContentConflictException">A page is gone, in another store, or at another status or content: nothing is written.</exception>
    Task ReplaceContentAsync(string storeId, string groupId, IList<GroupedPageContentReplacement> replacements, CancellationToken cancellationToken = default);
}
