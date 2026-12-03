using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using VirtoCommerce.SiteBuilder.Core.Models;
using static VirtoCommerce.SiteBuilder.Data.Services.SiteBuilderPageItems;

namespace VirtoCommerce.SiteBuilder.Data.Services;

/// <summary>
/// Three-way merge of a page, a template, a header or footer, or another JSON file of the theme: the version both sides started from
/// (base), the version being saved (mine) and the version saved meanwhile (theirs).
/// <para>
/// A document of sections (<c>{ settings, content }</c>, the legacy <c>[settings, ...sections]</c>, or a <c>{ type, name, content }</c> section group)
/// is merged section by section, matched by id, each page setting on its own, and the order of the sections; any other JSON object property by
/// property; anything else as a whole. A part only one side changed takes that side; a part both changed alike is kept; a part both changed
/// differently is a conflict, which takes the side its resolution picks.
/// </para>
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
            merged = MergeSections(SectionDocument.Read(parsed.Base.Node), SectionDocument.Read(parsed.Mine.Node), SectionDocument.Read(parsed.Theirs.Node), context);
        }
        else if (IsObjectMerge(parsed))
        {
            var properties = MergeMap(ContentMergeKinds.Property, PropertiesOf(parsed.Base.Node), PropertiesOf(parsed.Mine.Node), PropertiesOf(parsed.Theirs.Node), context);
            merged = Write(ToObject(properties));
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
        parsed.Mine.Kind == DocumentKind.Sections && IsSectionsOrMissing(parsed.Theirs) && IsSectionsOrMissing(parsed.Base);

    private static bool IsSectionsOrMissing(Parsed parsed) => parsed.Kind is DocumentKind.Sections or DocumentKind.Missing;

    private static bool IsObjectMerge((Parsed Base, Parsed Mine, Parsed Theirs) parsed) =>
        parsed.Mine.Node is JsonObject && IsObjectOrMissing(parsed.Theirs) && IsObjectOrMissing(parsed.Base);

    private static bool IsObjectOrMissing(Parsed parsed) => parsed.Kind is DocumentKind.Object || IsSectionsOrMissing(parsed);

    private static string MergeWhole(string baseContent, string mine, string theirs, (Parsed Base, Parsed Mine, Parsed Theirs) parsed, MergeContext context)
    {
        var mineChanged = !SameDocument(parsed.Base, baseContent, parsed.Mine, mine);
        var theirsChanged = !SameDocument(parsed.Base, baseContent, parsed.Theirs, theirs);
        if (!mineChanged)
        {
            if (theirsChanged)
            {
                context.Changes.Add(new ContentMergeChange { Key = ContentMergeKinds.Document, Kind = ContentMergeKinds.Document, Theirs = ContentMergeActions.Changed });
            }

            return theirs;
        }

        var change = new ContentMergeChange { Key = ContentMergeKinds.Document, Kind = ContentMergeKinds.Document, Mine = ContentMergeActions.Changed };
        context.Changes.Add(change);
        if (!theirsChanged || SameDocument(parsed.Mine, mine, parsed.Theirs, theirs))
        {
            change.Theirs = theirsChanged ? ContentMergeActions.Changed : null;
            return mine;
        }

        change.Theirs = ContentMergeActions.Changed;
        change.Conflict = true;
        change.Resolution = context.Resolve(change.Key);

        return change.Resolution == ContentMergeSides.Theirs ? theirs : mine;
    }

    private static string MergeSections(SectionDocument baseDocument, SectionDocument mine, SectionDocument theirs, MergeContext context)
    {
        theirs.AdoptIds(baseDocument);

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

    /// <summary>Merges the parts by key; a part missing from the answer is removed. Keys keep the order of the saved side, then the other.</summary>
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
        var result = skeleton.Where(kept.Contains).Distinct(StringComparer.Ordinal).ToList();
        foreach (var source in new[] { mine, theirs, baseOrder })
        {
            AddMissing(result, source, kept);
        }

        return result;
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

    /// <summary>Puts each section of <paramref name="source"/> that is kept and not yet in <paramref name="result"/> after the section it follows there.</summary>
    private static void AddMissing(List<string> result, List<string> source, HashSet<string> kept)
    {
        for (var i = 0; i < source.Count; i++)
        {
            if (kept.Contains(source[i]) && !result.Contains(source[i], StringComparer.Ordinal))
            {
                result.Insert(InsertionIndex(result, source, i), source[i]);
            }
        }
    }

    private static int InsertionIndex(List<string> result, List<string> source, int index)
    {
        for (var j = index - 1; j >= 0; j--)
        {
            var at = result.IndexOf(source[j]);
            if (at >= 0)
            {
                return at + 1;
            }
        }

        for (var j = index + 1; j < source.Count; j++)
        {
            var at = result.IndexOf(source[j]);
            if (at >= 0)
            {
                return at;
            }
        }

        return result.Count;
    }

    /// <summary>Whether the sections the side kept from the base are in another order than there.</summary>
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

        if (SectionDocument.IsSections(node))
        {
            return new Parsed(DocumentKind.Sections, node);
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

    private sealed record Parsed(DocumentKind Kind, JsonNode Node);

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

            if (string.Equals(side, ContentMergeSides.Mine, StringComparison.OrdinalIgnoreCase))
            {
                return ContentMergeSides.Mine;
            }

            return string.Equals(side, ContentMergeSides.Theirs, StringComparison.OrdinalIgnoreCase) ? ContentMergeSides.Theirs : null;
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

        /// <summary>The raw sections, before the ids they lack are given, for <see cref="AdoptIds"/>.</summary>
        private JsonArray _raw = [];

        private HashSet<int> _missingIds = [];

        public static bool IsSections(JsonNode node) => IsContentObject(node) || IsLegacyArray(node);

        private static bool IsContentObject(JsonNode node) => node is JsonObject root && root[ContentKey] is JsonArray;

        private static bool IsLegacyArray(JsonNode node) => node is JsonArray legacy && legacy.Count > 0 && legacy[0] is JsonObject;

        public static SectionDocument Read(JsonNode node)
        {
            var document = new SectionDocument();
            if (node == null)
            {
                return document;
            }

            JsonObject settings;
            JsonArray sections;
            if (node is JsonArray legacy)
            {
                document.IsLegacyShape = true;
                document.HasSettings = true;
                settings = (JsonObject)legacy[0];
                sections = [.. legacy.Skip(1).Select(x => x?.DeepClone())];
            }
            else
            {
                var root = (JsonObject)node;
                settings = root[SettingsKey] as JsonObject;
                document.HasSettings = root.ContainsKey(SettingsKey);
                sections = (JsonArray)root[ContentKey]!.DeepClone();
                foreach (var (key, value) in root.Where(x => x.Key is not SettingsKey and not ContentKey))
                {
                    document.Properties[key] = value;
                }
            }

            foreach (var (key, value) in settings ?? new JsonObject())
            {
                document.Settings[key] = value;
            }

            document._raw = sections;
            document._missingIds = sections.Select((x, i) => (x, i)).Where(x => x.x is JsonObject && string.IsNullOrWhiteSpace(GetId(x.x))).Select(x => x.i).ToHashSet();
            document.Index();
            return document;
        }

        /// <summary>
        /// A section stored without an id is given one by the designer when it opens the page, so the base and the saved side name it by that id:
        /// such a section takes the id the base has at its place, when the base section there is of its type and its id is not used here.
        /// </summary>
        public void AdoptIds(SectionDocument baseDocument)
        {
            if (_missingIds.Count == 0)
            {
                return;
            }

            var used = _raw.Select(GetId).Where(x => !string.IsNullOrWhiteSpace(x)).ToHashSet(StringComparer.Ordinal);
            foreach (var index in _missingIds.Order())
            {
                if (_raw[index] is JsonObject section && BaseIdAt(baseDocument, index, section) is { } id && used.Add(id))
                {
                    section[IdKey] = id;
                }
            }

            Sections.Clear();
            Order.Clear();
            Index();
        }

        /// <summary>The id of the base section at <paramref name="index"/>, when that section is of the type of <paramref name="section"/>.</summary>
        private static string BaseIdAt(SectionDocument baseDocument, int index, JsonObject section)
        {
            if (index >= baseDocument.Order.Count)
            {
                return null;
            }

            var key = baseDocument.Order[index];
            return baseDocument.Sections.TryGetValue(key, out var baseSection) && GetItemType(baseSection) == GetItemType(section) ? GetId(baseSection) : null;
        }

        /// <summary>A section sharing its id with one before it is keyed by its occurrence, so that the merge keeps it.</summary>
        private void Index()
        {
            var sections = (JsonArray)_raw.DeepClone();
            AssignMissingIds(sections);
            foreach (var section in sections.OfType<JsonObject>())
            {
                var id = GetId(section);
                var key = id;
                for (var occurrence = 2; !Sections.TryAdd(key, section); occurrence++)
                {
                    key = $"{id}#{occurrence}";
                }

                Order.Add(key);
            }
        }
    }
}
