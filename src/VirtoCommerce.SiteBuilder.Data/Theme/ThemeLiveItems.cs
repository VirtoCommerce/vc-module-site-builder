using Newtonsoft.Json.Linq;

namespace VirtoCommerce.SiteBuilder.Data.Theme;

/// <summary>
/// The sections and blocks of a file as it is live, by kind and id. An item kept as it is live takes its live item, so that a live item keeps one
/// placement.
/// </summary>
public class ThemeLiveItems(IEnumerable<(string Kind, string Id, JObject Item)> items)
{
    private readonly Dictionary<(string Kind, string Id), List<JObject>> _items = items
        .GroupBy(x => (x.Kind, x.Id))
        .ToDictionary(x => x.Key, x => x.Select(item => item.Item).ToList());

    public virtual bool TryTake(string kind, string id, Func<JObject, bool> isLive) =>
        _items.TryGetValue((kind, id), out var live) && live.Find(x => isLive(x)) is { } match && live.Remove(match);
}
