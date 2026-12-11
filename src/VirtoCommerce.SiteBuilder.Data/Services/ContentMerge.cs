using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using VirtoCommerce.SiteBuilder.Core.Models;
using VirtoCommerce.SiteBuilder.Data.Theme;
using static VirtoCommerce.SiteBuilder.Data.Services.SiteBuilderPageItems;

namespace VirtoCommerce.SiteBuilder.Data.Services;

/// <summary>
/// Three-way merge of a designer document: sections by id, settings and other properties by key, the styles' tokens by token, and the section order;
/// anything else whole.
/// </summary>
public static class ContentMerge
{
    private const string SettingsKey = "settings";
    private const string ContentKey = "content";

    private static readonly JsonSerializerOptions WriteOptions = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, WriteIndented = true };

    /// <param name="baseContent">The version both sides started from; <c>null</c> or empty for a document that did not exist.</param>
    /// <param name="mine">The version being saved.</param>
    /// <param name="theirs">The version saved meanwhile; <c>null</c> or empty for a document that does not exist.</param>
    /// <param name="resolutions">The side, "mine" or "theirs", a conflict takes, by <see cref="ContentMergeChange.Key"/>; <c>null</c> for none.</param>
    public static ContentMergeResult Merge(string baseContent, string mine, string theirs, IDictionary<string, string> resolutions = null)
    {
        var context = new MergeContext(resolutions);
        var parsed = (Base: Parse(baseContent), Mine: Parse(mine), Theirs: Parse(theirs));
        string merged;

        if (IsSectionsMerge(parsed))
        {
            merged = MergeSections(SectionDocument.Read(parsed.Base), SectionDocument.Read(parsed.Mine), SectionDocument.Read(parsed.Theirs), context);
        }
        else if (IsObjectMerge(parsed))
        {
            merged = Write(MergeProperties(parsed.Base.Node, parsed.Mine.Node, parsed.Theirs.Node, context));
        }
        else
        {
            merged = MergeWhole(baseContent, mine, theirs, parsed, context);
        }

        var result = new ContentMergeResult { Changes = context.Changes };
        result.Content = result.IsResolved ? merged : null;
        return result;
    }

    private static bool IsSectionsMerge((Parsed Base, Parsed Mine, Parsed Theirs) parsed) =>
        parsed.Mine.Kind == DocumentKind.Sections && IsSectionsOrMissing(parsed.Theirs) && IsSectionsOrMissing(parsed.Base) && !IsRemoved(parsed);

    private static bool IsSectionsOrMissing(Parsed parsed) => parsed.Kind is DocumentKind.Sections or DocumentKind.Missing;

    private static bool IsObjectMerge((Parsed Base, Parsed Mine, Parsed Theirs) parsed) =>
        parsed.Mine.Node is JsonObject && IsObjectOrMissing(parsed.Theirs) && IsObjectOrMissing(parsed.Base) && !IsRemoved(parsed);

    /// <summary>A document removed meanwhile is a whole-document change: merged part by part, it would keep only the parts the saved side touched.</summary>
    private static bool IsRemoved((Parsed Base, Parsed Mine, Parsed Theirs) parsed) =>
        parsed.Theirs.Kind == DocumentKind.Missing && parsed.Base.Kind != DocumentKind.Missing;

    private static bool IsObjectOrMissing(Parsed parsed) => parsed.Kind is DocumentKind.Object || IsSectionsOrMissing(parsed);

    private static string MergeWhole(string baseContent, string mine, string theirs, (Parsed Base, Parsed Mine, Parsed Theirs) parsed, MergeContext context)
    {
        var mineChanged = !SameDocument(parsed.Base, baseContent, parsed.Mine, mine);
        var theirsChanged = !SameDocument(parsed.Base, baseContent, parsed.Theirs, theirs);
        var theirsAction = parsed.Theirs.Kind == DocumentKind.Missing ? ContentMergeActions.Removed : ContentMergeActions.Changed;
        if (!mineChanged)
        {
            if (theirsChanged)
            {
                context.Changes.Add(new ContentMergeChange { Key = ContentMergeKinds.Document, Kind = ContentMergeKinds.Document, Theirs = theirsAction });
            }

            return theirs;
        }

        var change = new ContentMergeChange { Key = ContentMergeKinds.Document, Kind = ContentMergeKinds.Document, Mine = ContentMergeActions.Changed };
        context.Changes.Add(change);
        if (!theirsChanged || SameDocument(parsed.Mine, mine, parsed.Theirs, theirs))
        {
            change.Theirs = theirsChanged ? theirsAction : null;
            return mine;
        }

        change.Theirs = theirsAction;
        change.Conflict = true;
        change.Resolution = context.Resolve(change.Key);
        if (theirsAction == ContentMergeActions.Removed && change.Resolution == ContentMergeSides.Theirs)
        {
            // A save cannot remove the document: their removal is taken by loading their version.
            change.Resolution = null;
        }

        return change.Resolution == ContentMergeSides.Theirs ? theirs : mine;
    }

    private static string MergeSections(SectionDocument baseDocument, SectionDocument mine, SectionDocument theirs, MergeContext context)
    {
        var properties = MergeMap(ContentMergeKinds.Property, baseDocument.Properties, mine.Properties, theirs.Properties, context);
        var settings = MergeMap(ContentMergeKinds.Setting, baseDocument.Settings, mine.Settings, theirs.Settings, context);
        var sections = MergeMap(ContentMergeKinds.Section, baseDocument.Sections, mine.Sections, theirs.Sections, context);
        var order = MergeOrder(baseDocument.Order, mine.Order, theirs.Order, sections.Keys.ToHashSet(StringComparer.Ordinal), context);

        var settingsObject = ToObject(settings);
        if (mine.IsLegacyShape)
        {
            return Write(new JsonArray([settingsObject, .. order.Select(id => sections[id]?.DeepClone())]));
        }

        var content = new JsonArray([.. order.Select(id => sections[id]?.DeepClone())]);
        var root = ToObject(properties);
        if (mine.HasSettings || theirs.HasSettings || settingsObject.Count > 0)
        {
            root[SettingsKey] = settingsObject;
        }

        root[ContentKey] = content;
        return Write(root);
    }

    /// <summary>
    /// The styles' tokens, an object of plain values on every side that has it, are merged by their keys, so that two people who change
    /// different tokens both keep theirs; their changes are keyed as "property:tokens/vc_radius". Any other property is merged whole.
    /// </summary>
    private static JsonObject MergeProperties(JsonNode baseNode, JsonNode mine, JsonNode theirs, MergeContext context)
    {
        var baseProperties = PropertiesOf(baseNode);
        var mineProperties = PropertiesOf(mine);
        var theirProperties = PropertiesOf(theirs);
        var sides = new[] { baseProperties, mineProperties, theirProperties };
        var maps = sides.SelectMany(x => x.Keys)
            .Where(key => key == ThemeStyles.Tokens && sides.All(side => !side.TryGetValue(key, out var value) || IsPlainMap(value)))
            .ToHashSet(StringComparer.Ordinal);
        var owners = new Dictionary<string, (string Map, string Key)>(StringComparer.Ordinal);
        var flatBase = Flatten(baseProperties, maps, owners);
        var flatMine = Flatten(mineProperties, maps, owners);
        var flatTheirs = Flatten(theirProperties, maps, owners);

        var result = new JsonObject();
        foreach (var (key, value) in MergeMap(ContentMergeKinds.Property, flatBase, flatMine, flatTheirs, context))
        {
            if (owners.TryGetValue(key, out var owner))
            {
                if (result[owner.Map] is not JsonObject map)
                {
                    result[owner.Map] = map = new JsonObject();
                }

                map[owner.Key] = value?.DeepClone();
            }
            else
            {
                result[key] = value?.DeepClone();
            }
        }

        // emptied by the merge, a map both sides still have stays
        foreach (var map in maps.Where(x => !result.ContainsKey(x) && mineProperties.ContainsKey(x) && theirProperties.ContainsKey(x)))
        {
            result[map] = new JsonObject();
        }

        return result;
    }

    private static bool IsPlainMap(JsonNode node) => node is JsonObject map && map.All(x => x.Value is null or JsonValue);

    private static Dictionary<string, JsonNode> Flatten(Dictionary<string, JsonNode> properties, HashSet<string> maps, Dictionary<string, (string Map, string Key)> owners)
    {
        var result = new Dictionary<string, JsonNode>(StringComparer.Ordinal);
        foreach (var (key, value) in properties)
        {
            if (!maps.Contains(key))
            {
                result[key] = value;
                continue;
            }

            foreach (var (name, item) in value.AsObject())
            {
                var flatKey = $"{key}/{name}";
                owners[flatKey] = (key, name);
                result[flatKey] = item;
            }
        }

        return result;
    }

    /// <summary>Keys keep the order of the saved side, then the other, so that the editor's own order wins.</summary>
    private static Dictionary<string, JsonNode> MergeMap(string kind, IDictionary<string, JsonNode> baseParts, IDictionary<string, JsonNode> mine,
        IDictionary<string, JsonNode> theirs, MergeContext context)
    {
        var result = new Dictionary<string, JsonNode>(StringComparer.Ordinal);
        foreach (var key in mine.Keys.Concat(theirs.Keys).Concat(baseParts.Keys).Distinct(StringComparer.Ordinal))
        {
            var b = Part.Of(baseParts, key);
            var m = Part.Of(mine, key);
            var t = Part.Of(theirs, key);
            var picked = MergePart(kind, key, b, m, t, context);
            if (picked.Exists)
            {
                result[key] = picked.Node;
            }
        }

        return result;
    }

    private static Part MergePart(string kind, string id, Part b, Part m, Part t, MergeContext context)
    {
        var mineChanged = !b.Same(m);
        var theirsChanged = !b.Same(t);
        if (!mineChanged && !theirsChanged)
        {
            return b;
        }

        var change = new ContentMergeChange
        {
            Key = $"{kind}:{id}",
            Kind = kind,
            Id = id,
            Type = kind == ContentMergeKinds.Section ? SectionType(b, m, t) : null,
            Mine = Action(b, m),
            Theirs = Action(b, t),
        };
        context.Changes.Add(change);

        if (!theirsChanged)
        {
            return m;
        }

        if (!mineChanged || m.Same(t))
        {
            return t;
        }

        change.Conflict = true;
        change.Resolution = context.Resolve(change.Key);

        return change.Resolution == ContentMergeSides.Theirs ? t : m;
    }

    private static string SectionType(Part b, Part m, Part t) => GetItemType(m.Node) ?? GetItemType(t.Node) ?? GetItemType(b.Node);

    /// <summary>What the side did to the part; <c>null</c> when it left it as it was.</summary>
    private static string Action(Part from, Part to)
    {
        if (from.Same(to))
        {
            return null;
        }

        if (!from.Exists)
        {
            return ContentMergeActions.Added;
        }

        return to.Exists ? ContentMergeActions.Changed : ContentMergeActions.Removed;
    }

    /// <summary>
    /// The order of the side that moved sections, or of the saved side when neither did or both moved them alike; when both moved them differently, of the side
    /// the resolution of "order" picks. A section the other side added goes after the section it follows there.
    /// </summary>
    private static List<string> MergeOrder(List<string> baseOrder, List<string> mine, List<string> theirs, HashSet<string> kept, MergeContext context)
    {
        var skeleton = OrderSkeleton(baseOrder, mine, theirs, context);
        var result = new LinkedList<string>(skeleton.Where(kept.Contains).Distinct(StringComparer.Ordinal));
        var placed = new Dictionary<string, LinkedListNode<string>>(StringComparer.Ordinal);
        for (var node = result.First; node != null; node = node.Next)
        {
            placed[node.Value] = node;
        }

        foreach (var source in new[] { mine, theirs, baseOrder })
        {
            AddMissing(result, placed, source, kept);
        }

        return [.. result];
    }

    /// <summary>The order the merged sections follow, before the sections it lacks are put in.</summary>
    private static List<string> OrderSkeleton(List<string> baseOrder, List<string> mine, List<string> theirs, MergeContext context)
    {
        var mineMoved = Moved(baseOrder, mine);
        var theirsMoved = Moved(baseOrder, theirs);
        if (!mineMoved && !theirsMoved)
        {
            return mine;
        }

        var change = OrderChange(mineMoved, theirsMoved);
        context.Changes.Add(change);

        if (!mineMoved || !theirsMoved)
        {
            return mineMoved ? mine : theirs;
        }

        if (CommonOrder(mine, theirs, baseOrder).SequenceEqual(CommonOrder(theirs, mine, baseOrder), StringComparer.Ordinal))
        {
            return mine;
        }

        change.Conflict = true;
        change.Resolution = context.Resolve(change.Key);
        return change.Resolution == ContentMergeSides.Theirs ? theirs : mine;
    }

    private static ContentMergeChange OrderChange(bool mineMoved, bool theirsMoved) => new()
    {
        Key = ContentMergeKinds.Order,
        Kind = ContentMergeKinds.Order,
        Mine = mineMoved ? ContentMergeActions.Moved : null,
        Theirs = theirsMoved ? ContentMergeActions.Moved : null,
    };

    /// <summary>A section keeps its neighbour from <paramref name="source"/>: the leading ones, which follow none, go before the first placed one.</summary>
    private static void AddMissing(LinkedList<string> result, Dictionary<string, LinkedListNode<string>> placed, List<string> source, HashSet<string> kept)
    {
        LinkedListNode<string> previous = null;
        var leading = new List<string>();
        foreach (var id in source)
        {
            if (placed.TryGetValue(id, out var node))
            {
                foreach (var lead in leading)
                {
                    placed[lead] = result.AddBefore(node, lead);
                }

                leading.Clear();
                previous = node;
            }
            else if (kept.Contains(id))
            {
                if (previous == null)
                {
                    leading.Add(id);
                }
                else
                {
                    previous = placed[id] = result.AddAfter(previous, id);
                }
            }
        }

        foreach (var lead in leading)
        {
            placed[lead] = result.AddLast(lead);
        }
    }

    private static bool Moved(List<string> baseOrder, List<string> side) => !CommonOrder(side, baseOrder, baseOrder).SequenceEqual(CommonOrder(baseOrder, side, baseOrder), StringComparer.Ordinal);

    /// <summary>The ids of <paramref name="order"/> that are in <paramref name="other"/> and in the base, in the order of <paramref name="order"/>.</summary>
    private static List<string> CommonOrder(List<string> order, List<string> other, List<string> baseOrder)
    {
        var otherIds = other.ToHashSet(StringComparer.Ordinal);
        var baseIds = baseOrder.ToHashSet(StringComparer.Ordinal);
        return order.Where(x => otherIds.Contains(x) && baseIds.Contains(x)).ToList();
    }

    private static bool SameDocument(Parsed a, string aText, Parsed b, string bText)
    {
        if (a.Kind == DocumentKind.Missing || b.Kind == DocumentKind.Missing)
        {
            return a.Kind == b.Kind;
        }

        if (a.Kind == DocumentKind.Unreadable || b.Kind == DocumentKind.Unreadable)
        {
            return string.Equals(aText, bText, StringComparison.Ordinal);
        }

        return JsonNode.DeepEquals(a.Node, b.Node);
    }

    private static Dictionary<string, JsonNode> PropertiesOf(JsonNode node)
    {
        var result = new Dictionary<string, JsonNode>(StringComparer.Ordinal);
        if (node is JsonObject root)
        {
            foreach (var (key, value) in root)
            {
                result[key] = value;
            }
        }

        return result;
    }

    private static JsonObject ToObject(Dictionary<string, JsonNode> properties)
    {
        var result = new JsonObject();
        foreach (var (key, value) in properties)
        {
            result[key] = value?.DeepClone();
        }

        return result;
    }

    private static string Write(JsonNode node) => node.ToJsonString(WriteOptions);

    private static Parsed Parse(string content)
    {
        if (string.IsNullOrWhiteSpace(content))
        {
            return new Parsed(DocumentKind.Missing, null);
        }

        JsonNode node;
        try
        {
            node = JsonNode.Parse(content);
        }
        catch (JsonException)
        {
            return new Parsed(DocumentKind.Unreadable, null);
        }

        if (SiteBuilderPageDocument.Read(node) is { } page)
        {
            return new Parsed(DocumentKind.Sections, node, page);
        }

        return new Parsed(node is JsonObject ? DocumentKind.Object : DocumentKind.Other, node);
    }

    private enum DocumentKind
    {
        Missing,
        Unreadable,
        Sections,
        Object,
        Other,
    }

    private sealed record Parsed(DocumentKind Kind, JsonNode Node, SiteBuilderPageDocument Page = null);

    private readonly record struct Part(bool Exists, JsonNode Node)
    {
        public static Part Of(IDictionary<string, JsonNode> parts, string key) =>
            parts.TryGetValue(key, out var node) ? new Part(true, node) : new Part(false, null);

        public bool Same(Part other) => Exists == other.Exists && (!Exists || JsonNode.DeepEquals(Node, other.Node));
    }

    private sealed class MergeContext(IDictionary<string, string> resolutions)
    {
        public List<ContentMergeChange> Changes { get; } = [];

        public string Resolve(string key)
        {
            if (resolutions == null || !resolutions.TryGetValue(key, out var side))
            {
                return null;
            }

            return side is ContentMergeSides.Mine or ContentMergeSides.Theirs ? side : null;
        }
    }

    private sealed class SectionDocument
    {
        public Dictionary<string, JsonNode> Properties { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, JsonNode> Settings { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, JsonNode> Sections { get; } = new(StringComparer.Ordinal);

        public List<string> Order { get; } = [];

        public bool HasSettings { get; private set; }

        public bool IsLegacyShape { get; private set; }

        public static SectionDocument Read(Parsed parsed)
        {
            var document = new SectionDocument();
            if (parsed.Page == null)
            {
                return document;
            }

            document.IsLegacyShape = parsed.Page.IsLegacyShape;
            document.HasSettings = parsed.Page.IsLegacyShape;
            if (parsed.Node is JsonObject root)
            {
                document.HasSettings = root.ContainsKey(SettingsKey);
                foreach (var (key, value) in root.Where(x => x.Key is not SettingsKey and not ContentKey))
                {
                    document.Properties[key] = value;
                }
            }

            foreach (var (key, value) in parsed.Page.Settings)
            {
                document.Settings[key] = value;
            }

            document.Index(parsed.Page.Sections);
            return document;
        }

        /// <summary>A section sharing its id with one before it is keyed by its occurrence, so that the merge keeps it.</summary>
        private void Index(JsonArray sections)
        {
            var occurrences = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var section in sections.OfType<JsonObject>())
            {
                var id = GetId(section);
                var key = id;
                var occurrence = occurrences.GetValueOrDefault(id, 1);
                while (!Sections.TryAdd(key, section))
                {
                    key = $"{id}#{++occurrence}";
                }

                occurrences[id] = occurrence;
                Order.Add(key);
            }
        }
    }
}
