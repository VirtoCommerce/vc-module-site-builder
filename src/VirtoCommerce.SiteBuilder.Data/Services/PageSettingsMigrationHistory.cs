using System.Security.Claims;
using VirtoCommerce.SiteBuilder.Core.History;

namespace VirtoCommerce.SiteBuilder.Data.Services;

/// <summary>
/// Records the changed database pages in the content history, several pages in one commit: a commit takes several GitHub calls, and a store can have
/// thousands of pages.
/// </summary>
public class PageSettingsMigrationHistory(IContentHistory contentHistory, string storeId, string description, ClaimsPrincipal user)
{
    internal const int BatchSize = 20;

    private readonly List<(string GroupId, string Published, string Draft)> _pages = [];

    /// <param name="published">What the page has published now; <c>null</c> when the run did not change it.</param>
    /// <param name="draft">The draft the page has now, changed or not; <c>null</c> for none.</param>
    public async Task AddAsync(string groupId, string published, string draft, CancellationToken cancellationToken)
    {
        _pages.Add((groupId, published, draft));
        if (_pages.Count >= BatchSize)
        {
            await FlushAsync(cancellationToken);
        }
    }

    /// <summary>The drafts after the published contents: the newest version of a page is what is edited, the published one is found by its bytes.</summary>
    public async Task FlushAsync(CancellationToken cancellationToken)
    {
        var pages = _pages.ToList();

        await RecordAsync(pages.Select(x => (x.GroupId, x.Published)), cancellationToken);
        await RecordAsync(pages.Select(x => (x.GroupId, x.Draft)), cancellationToken);
        // kept until recorded, for the flush after a shutdown
        _pages.RemoveRange(0, pages.Count);
    }

    private async Task RecordAsync(IEnumerable<(string GroupId, string Content)> pages, CancellationToken cancellationToken)
    {
        var record = ContentHistoryRecord.Create(description, saveId: null, user);
        foreach (var (groupId, content) in pages.Where(x => x.Content != null))
        {
            record.AddEntry(new HistoryItem(HistoryItemType.Page, groupId), content);
        }

        if (record.Entries.Count > 0)
        {
            await contentHistory.RecordAsync(storeId, record, cancellationToken);
        }
    }
}
