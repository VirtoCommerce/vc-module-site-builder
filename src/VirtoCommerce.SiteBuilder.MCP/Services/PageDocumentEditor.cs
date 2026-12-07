using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using ModelContextProtocol;
using VirtoCommerce.SiteBuilder.Data.Services;
using VirtoCommerce.SiteBuilder.Data.Theme;
using static VirtoCommerce.SiteBuilder.Core.ModuleConstants;
using static VirtoCommerce.SiteBuilder.Data.Services.SiteBuilderPageItems;

namespace VirtoCommerce.SiteBuilder.MCP.Services;

// Each read checks the user's access.
public interface IPageEditSources
{
    Task<JsonArray> GetPageSectionsAsync(string pageId, CancellationToken cancellationToken);

    Task EnsureSharedComponentAsync(string sharedComponentId, CancellationToken cancellationToken);

    Task<JsonArray> GetSharedComponentSectionsAsync(string sharedComponentId, CancellationToken cancellationToken);

    // New sections and blocks start from it; null until the storefront sends one. Of the custom section types, only those among types are in it,
    // and the ones the default blocks of those types name, in turn.
    Task<JsonObject> GetSchemasAsync(IList<string> types, CancellationToken cancellationToken);

    // The store's default language: the text a new item keeps where the page has no language of its own, as in the designer.
    Task<string> GetDefaultLanguageAsync(CancellationToken cancellationToken);
}

public enum PageDocumentKind
{
    Page,
    Template,
    SectionGroup,
    FilePage,
    SharedComponent,
}

public sealed class PageDocumentEditor
{
    private const int BlockSettingStart = 2;

    public static readonly JsonSerializerOptions WriteOptions = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private static readonly string[] PageOwnedSettings = ["name", "permalink", "cultureName", TypeKey];
    private static readonly string[] ItemOwnedKeys = [IdKey, TypeKey, GroupKey, SharedComponents.ReferenceProperty];

    private readonly JsonObject _root;
    private readonly HashSet<string> _ids;
    private readonly PageDocumentKind _kind;
    private JsonObject _schemas;
    private string _defaultLanguage;

    private PageDocumentEditor(JsonObject root, SiteBuilderPageDocument content, PageDocumentKind kind)
    {
        _root = root;
        _kind = kind;
        Settings = content.Settings;
        Sections = content.Sections;
        IsLegacyShape = content.IsLegacyShape;
        _ids = CollectIds(Sections);
    }

    public JsonObject Settings { get; }

    public JsonArray Sections { get; }

    public bool IsLegacyShape { get; }

    public string PageLanguage { get; set; }

    // The edit added a section or block while the store has no schema catalog, so they start without the defaults of their types.
    public bool SchemasMissing { get; private set; }

    // Section types the edit added that the store's schema catalog does not have, so they start without defaults. On a page, stored as a
    // file or not, those that start with custom- are left out: each gets a warning of its own, valid name or not.
    public IList<string> UnknownSectionTypes { get; private set; } = [];

    public IList<string> UnknownBlockTypes { get; private set; } = [];

    public static PageDocumentEditor Read(string content) => Read(content, PageDocumentKind.Page);

    public static PageDocumentEditor Read(string content, PageDocumentKind kind)
    {
        if (string.IsNullOrWhiteSpace(content))
        {
            content = DefaultPageContent;
        }

        var document = SiteBuilderPageDocument.Read(content);
        if (document == null)
        {
            return null;
        }

        return new PageDocumentEditor(document.IsLegacyShape ? null : (JsonObject)JsonNode.Parse(content), document, kind);
    }

    private string Noun => _kind switch
    {
        PageDocumentKind.Template => "template",
        PageDocumentKind.SectionGroup => GetString(_root?[TypeKey]) ?? "section group",
        PageDocumentKind.FilePage => "page stored as a file",
        PageDocumentKind.SharedComponent => "Shared Component",
        _ => "page",
    };

    private string ReadHint => _kind switch
    {
        PageDocumentKind.Template => "Read the template with search_templates (template_key) for its section ids.",
        PageDocumentKind.SectionGroup => "Call edit_theme_draft with this part, dryRun and no operations for its section ids.",
        PageDocumentKind.FilePage => "Read the page with search_site_pages (page_id and store_id) for its section ids.",
        PageDocumentKind.SharedComponent => "Read the component with search_shared_components (shared_component_id) for its section ids.",
        _ => "Read the page with search_site_pages (page_id) for its section ids.",
    };

    // Kinds whose page-owned settings are refused, as they follow the page (or the component) itself.
    private bool HasPageSettings => _kind is PageDocumentKind.Page or PageDocumentKind.FilePage or PageDocumentKind.SharedComponent;

    // the storefront picks the language in templates, section groups and pages stored as files only; elsewhere it shows the dictionary
    private bool KeepsOneText => _kind is PageDocumentKind.Page or PageDocumentKind.SharedComponent;

    // The designer edits one text on a page stored as a file too, so a new item starts with one there.
    private bool StartsWithOneText => KeepsOneText || _kind == PageDocumentKind.FilePage;

    private bool WarnsOfCustomSectionTypes => _kind is PageDocumentKind.Page or PageDocumentKind.FilePage;

    public string Write()
    {
        if (IsLegacyShape)
        {
            return new JsonArray([Settings.DeepClone(), .. Sections.Select(x => x?.DeepClone())]).ToJsonString(WriteOptions);
        }

        var root = (JsonObject)_root.DeepClone();
        // a header or footer file is { type, name, content }: it gets no settings it did not have
        if (_kind != PageDocumentKind.SectionGroup || root.ContainsKey("settings"))
        {
            root["settings"] = Settings.DeepClone();
        }

        root["content"] = Sections.DeepClone();
        return root.ToJsonString(WriteOptions);
    }

    public async Task ApplyAsync(IReadOnlyList<PageEditOperation> operations, IPageEditSources sources, CancellationToken cancellationToken)
    {
        var added = operations.Where(x => OpName(x) is "add_section" or "add_block").Select(x => x.Type?.Trim()).Where(x => !string.IsNullOrEmpty(x))
            .ToHashSet(StringComparer.Ordinal);
        if (added.Count > 0)
        {
            _schemas = await sources.GetSchemasAsync([.. added], cancellationToken);
            SchemasMissing = _schemas == null;
            UnknownSectionTypes = SchemasMissing ? [] : GetUnknownTypes(operations, "add_section");
            UnknownBlockTypes = SchemasMissing ? [] : GetUnknownTypes(operations, "add_block");
            _defaultLanguage = StartsWithOneText && AddsTextPerLanguage(operations) ? await sources.GetDefaultLanguageAsync(cancellationToken) : null;
        }

        for (var i = 0; i < operations.Count; i++)
        {
            var operation = operations[i] ?? throw new McpException($"Operation {i + 1} is empty.");
            try
            {
                await ApplyAsync(operation, sources, cancellationToken);
            }
            catch (EditException ex)
            {
                throw new McpException($"Operation {i + 1} ({operation.Op}): {ex.Message} Nothing was changed.");
            }
        }
    }

    private async Task ApplyAsync(PageEditOperation operation, IPageEditSources sources, CancellationToken cancellationToken)
    {
        var name = OpName(operation);
        if (ApplySectionOperation(name, operation) || ApplyBlockOperation(name, operation))
        {
            return;
        }

        switch (name)
        {
            case "set_page_settings":
                if (_kind == PageDocumentKind.SectionGroup)
                {
                    throw new EditException($"The {Noun} has no settings of its own; set the settings of one of its sections with set_section_settings.");
                }

                SetValues(Settings, operation.Settings, operation.Language, page: HasPageSettings);
                break;
            case "copy_sections_from":
                await CopySectionsAsync(operation, sources, cancellationToken);
                break;
            case "place_shared_component":
                await PlaceSharedComponentAsync(operation, sources, cancellationToken);
                break;
            case "detach_shared_component":
                await DetachSharedComponentAsync(operation, sources, cancellationToken);
                break;
            default:
                throw new EditException($"'{operation.Op}' is not an operation. Use add_section, duplicate_section, move_section, hide_section, " +
                    "show_section, remove_section, set_section_settings, add_block, duplicate_block, move_block, hide_block, show_block, " +
                    "remove_block, set_page_settings, copy_sections_from, place_shared_component or detach_shared_component.");
        }
    }

    private bool ApplySectionOperation(string name, PageEditOperation operation)
    {
        switch (name)
        {
            case "add_section":
                Insert(Sections, NewItem(operation, block: false), operation, PageEnd(), sectionList: true);
                return true;
            case "duplicate_section":
                DuplicateSection(operation);
                return true;
            case "move_section":
                Move(Sections, FindSection(operation.SectionId), operation, sectionList: true);
                return true;
            case "hide_section":
                SetHidden(EditableSection(operation.SectionId, "be hidden"), hidden: true);
                return true;
            case "show_section":
                SetHidden(EditableSection(operation.SectionId, "be hidden"), hidden: false);
                return true;
            case "remove_section":
                Sections.Remove(FindSection(operation.SectionId));
                return true;
            case "set_section_settings":
                SetSectionSettings(operation);
                return true;
            default:
                return false;
        }
    }

    private bool ApplyBlockOperation(string name, PageEditOperation operation)
    {
        switch (name)
        {
            case "add_block":
                AddBlock(operation);
                return true;
            case "duplicate_block":
                DuplicateBlock(operation);
                return true;
            case "move_block":
                MoveBlock(operation);
                return true;
            case "hide_block":
                SetHidden(FindBlock(operation).Block, hidden: true);
                return true;
            case "show_block":
                SetHidden(FindBlock(operation).Block, hidden: false);
                return true;
            case "remove_block":
                RemoveBlock(operation);
                return true;
            default:
                return false;
        }
    }

    private List<string> GetUnknownTypes(IEnumerable<PageEditOperation> operations, string op)
    {
        var block = op == "add_block";
        var skipCustom = !block && WarnsOfCustomSectionTypes;
        return
        [
            .. operations.Where(x => OpName(x) == op)
                .Select(x => x.Type?.Trim())
                .Where(x => !string.IsNullOrEmpty(x) && !(skipCustom && ThemeStorage.HasCustomSectionTypePrefix(x))
                    && !SchemaDefaults.HasSchema(_schemas, x, block))
                .Distinct(StringComparer.Ordinal),
        ];
    }

    private static string OpName(PageEditOperation operation) => operation?.Op?.Trim().ToLowerInvariant();

    private JsonObject NewItem(PageEditOperation operation, bool block)
    {
        if (string.IsNullOrWhiteSpace(operation.Type))
        {
            throw new EditException($"Pass the type of the {(block ? "block" : "section")} to add.");
        }

        var type = operation.Type.Trim();
        if (type == SharedComponents.ReferenceType)
        {
            throw new EditException("A Shared Component is placed with place_shared_component.");
        }

        var item = SchemaDefaults.CreateItem(_schemas, type, block, _ids);
        if (StartsWithOneText)
        {
            item = (JsonObject)InOneText(item);
        }

        if (operation.Settings?.Count > 0)
        {
            if (operation.Language == null)
            {
                RemoveTranslatedDefaults(item, operation.Settings);
            }

            try
            {
                SetValues(item, operation.Settings, operation.Language, page: false);
            }
            catch (EditException ex) when (SchemasMissing && ex.MayLackDefaults)
            {
                throw new EditException($"{ex.Message} The storefront has not sent the store's schema catalog yet, so the new {(block ? "block" : "section")} " +
                    "has none of the defaults and default blocks of its type. Open the store once in the designer (its preview sends the catalog), " +
                    "then repeat the call.");
            }
        }

        return item;
    }

    // The item is new, so a text passed without language replaces a default that holds a text per language instead of being refused by it.
    private static void RemoveTranslatedDefaults(JsonObject item, Dictionary<string, JsonNode> values)
    {
        foreach (var (path, value) in values)
        {
            if (value is not JsonValue || string.IsNullOrEmpty(path))
            {
                continue;
            }

            var segments = path.Split('.');
            if (segments[..^1].Aggregate<string, JsonNode>(item, GetChild) is JsonObject parent && IsTranslations(parent[segments[^1]]))
            {
                parent.Remove(segments[^1]);
            }
        }
    }

    private void DuplicateSection(PageEditOperation operation)
    {
        var section = FindSection(operation.SectionId);
        Sections.Insert(Sections.IndexOf(section) + 1, Copy(section, _ids));
    }

    private void SetSectionSettings(PageEditOperation operation)
    {
        var target = string.IsNullOrWhiteSpace(operation.BlockId)
            ? EditableSection(operation.SectionId, "have its own settings; change the component with change_shared_component or detach it")
            : FindBlock(operation).Block;

        SetValues(target, operation.Settings, operation.Language, page: false);
    }

    private void AddBlock(PageEditOperation operation)
    {
        var section = EditableSection(operation.SectionId, "hold blocks of its own");
        if (GetBlocks(section) is not { } blocks)
        {
            blocks = [];
            section[BlocksKey] = blocks;
        }

        Insert(blocks, NewItem(operation, block: true), operation, blocks.Count, sectionList: false);
    }

    private void DuplicateBlock(PageEditOperation operation)
    {
        var (blocks, block) = FindBlock(operation);
        blocks.Insert(blocks.IndexOf(block) + 1, Copy(block, _ids));
    }

    private void RemoveBlock(PageEditOperation operation)
    {
        var (blocks, block) = FindBlock(operation);
        blocks.Remove(block);
    }

    private void MoveBlock(PageEditOperation operation)
    {
        var (blocks, block) = FindBlock(operation);
        Move(blocks, block, operation, sectionList: false);
    }

    private async Task CopySectionsAsync(PageEditOperation operation, IPageEditSources sources, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(operation.SourcePageId))
        {
            throw new EditException("Pass source_page_id, the page to copy sections from.");
        }

        var source = (await sources.GetPageSectionsAsync(operation.SourcePageId, cancellationToken)).OfType<JsonObject>().Where(x => !IsInGroup(x)).ToList();
        var picked = source;
        if (operation.SectionIds?.Count > 0)
        {
            var missing = operation.SectionIds.Where(id => source.All(x => GetId(x) != id)).ToList();
            if (missing.Count > 0)
            {
                throw new EditException($"Page '{operation.SourcePageId}' has no section {string.Join(", ", missing.Select(x => $"'{x}'"))}.");
            }

            picked = source.Where(x => operation.SectionIds.Contains(GetId(x))).ToList();
        }

        if (picked.Count == 0)
        {
            throw new EditException($"Page '{operation.SourcePageId}' has no sections to copy.");
        }

        if (picked.Any(IsPlacement))
        {
            EnsureCanHoldPlacements();
        }

        var index = GetInsertIndex(Sections, operation, PageEnd(), sectionList: true);
        foreach (var copy in picked.Select(x => Copy(x, _ids)))
        {
            Sections.Insert(index++, copy);
        }
    }

    private async Task PlaceSharedComponentAsync(PageEditOperation operation, IPageEditSources sources, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(operation.SharedComponentId))
        {
            throw new EditException("Pass shared_component_id; search_shared_components finds it.");
        }

        EnsureCanHoldPlacements();
        await sources.EnsureSharedComponentAsync(operation.SharedComponentId, cancellationToken);

        var placement = new JsonObject
        {
            [IdKey] = NewPlacementId(_ids),
            [TypeKey] = SharedComponents.ReferenceType,
            [SharedComponents.ReferenceProperty] = operation.SharedComponentId,
        };
        Insert(Sections, placement, operation, PageEnd(), sectionList: true);
    }

    private async Task DetachSharedComponentAsync(PageEditOperation operation, IPageEditSources sources, CancellationToken cancellationToken)
    {
        var placement = FindSection(operation.SectionId);
        if (!IsPlacement(placement))
        {
            throw new EditException($"Section '{operation.SectionId}' is not a placed Shared Component.");
        }

        var sections = await sources.GetSharedComponentSectionsAsync(GetComponentId(placement), cancellationToken);
        var index = Sections.IndexOf(placement);
        Sections.RemoveAt(index);
        foreach (var copy in sections.OfType<JsonObject>().Where(x => !IsPlacement(x)).Select(x => Copy(x, _ids)))
        {
            Sections.Insert(index++, copy);
        }
    }

    private void EnsureCanHoldPlacements()
    {
        if (_kind == PageDocumentKind.FilePage)
        {
            throw new EditException("A page stored as a file cannot hold a Shared Component: the storefront resolves them on database pages only.");
        }

        if (_kind != PageDocumentKind.Page)
        {
            throw new EditException($"A {Noun} cannot hold a Shared Component: the storefront shows Shared Components on pages only.");
        }

        if (IsLegacyShape)
        {
            throw new EditException("This page is stored in the older format, which cannot hold a Shared Component.");
        }
    }

    private JsonObject FindSection(string sectionId)
    {
        if (string.IsNullOrWhiteSpace(sectionId))
        {
            throw new EditException("Pass section_id.");
        }

        var section = Sections.OfType<JsonObject>().FirstOrDefault(x => GetId(x) == sectionId)
            ?? throw new EditException($"The {Noun} has no section '{sectionId}'. {ReadHint}");

        if (IsInGroup(section))
        {
            throw new EditException($"Section '{sectionId}' belongs to the theme's header or footer, not to the {Noun}; edit it with edit_theme_draft.");
        }

        return section;
    }

    private JsonObject EditableSection(string sectionId, string refusal)
    {
        var section = FindSection(sectionId);
        if (IsPlacement(section))
        {
            throw new EditException($"Section '{sectionId}' is a placed Shared Component, which cannot {refusal}.");
        }

        return section;
    }

    private (JsonArray Blocks, JsonObject Block) FindBlock(PageEditOperation operation)
    {
        var section = EditableSection(operation.SectionId, "hold blocks of its own");
        if (string.IsNullOrWhiteSpace(operation.BlockId))
        {
            throw new EditException("Pass block_id.");
        }

        var blocks = GetBlocks(section);
        var block = blocks?.OfType<JsonObject>().FirstOrDefault(x => GetId(x) == operation.BlockId)
            ?? throw new EditException($"Section '{operation.SectionId}' has no block '{operation.BlockId}'.");

        return (blocks, block);
    }

    // Mirrors the designer: new sections go before the footer when the document holds the theme's sections too.
    private int PageEnd()
    {
        var footer = Sections.Select((x, i) => (x, i)).FirstOrDefault(x => x.x is JsonObject item && GetString(item[GroupKey]) == "footer");
        return footer.x == null ? Sections.Count : footer.i;
    }

    private static void SetHidden(JsonObject item, bool hidden)
    {
        if (hidden)
        {
            item[HiddenKey] = true;
        }
        else if (item.ContainsKey(HiddenKey))
        {
            item[HiddenKey] = false;
        }
    }

    private void Insert(JsonArray list, JsonObject item, PageEditOperation operation, int end, bool sectionList)
    {
        list.Insert(GetInsertIndex(list, operation, end, sectionList), item);
    }

    private void Move(JsonArray list, JsonObject item, PageEditOperation operation, bool sectionList)
    {
        if (operation.Position == null && string.IsNullOrWhiteSpace(operation.After) && string.IsNullOrWhiteSpace(operation.Before))
        {
            throw new EditException("Pass position, after or before: where the item goes.");
        }

        var id = GetId(item);
        if (operation.After == id || operation.Before == id)
        {
            throw new EditException("An item cannot go next to itself; name another one in after or before.");
        }

        list.Remove(item);
        list.Insert(GetInsertIndex(list, operation, list.Count, sectionList), item);
    }

    private int GetInsertIndex(JsonArray list, PageEditOperation operation, int end, bool sectionList)
    {
        var named = new[] { operation.Position != null, !string.IsNullOrWhiteSpace(operation.After), !string.IsNullOrWhiteSpace(operation.Before) }.Count(x => x);
        if (named > 1)
        {
            throw new EditException("Pass only one of position, after and before.");
        }

        if (operation.Position is { } position)
        {
            return CheckPosition(position, list.Count);
        }

        var anchor = operation.After ?? operation.Before;
        if (string.IsNullOrWhiteSpace(anchor))
        {
            return end;
        }

        var index = FindAnchorIndex(list, anchor, sectionList);
        return string.IsNullOrWhiteSpace(operation.After) ? index : index + 1;
    }

    private static int CheckPosition(int position, int count)
    {
        if (position < 0 || position > count)
        {
            throw new EditException($"position {position} is outside 0..{count}.");
        }

        return position;
    }

    private int FindAnchorIndex(JsonArray list, string anchor, bool sectionList)
    {
        var what = sectionList ? "section" : "block";
        var index = list.Select((x, i) => (x, i)).FirstOrDefault(x => x.x is JsonObject item && GetId(item) == anchor && !(sectionList && IsInGroup(item)));
        if (index.x == null)
        {
            throw new EditException($"There is no {what} '{anchor}' to place it next to.");
        }

        return index.i;
    }

    private void SetValues(JsonObject target, Dictionary<string, JsonNode> values, string language, bool page)
    {
        if (values == null || values.Count == 0)
        {
            throw new EditException("Pass settings: the values to set.");
        }

        if (language != null && !IsLanguageCode(language))
        {
            throw new EditException($"'{language}' is not a language code such as en-US.");
        }

        foreach (var (path, value) in values)
        {
            var segments = (path ?? string.Empty).Split('.');
            if (segments.Any(string.IsNullOrWhiteSpace))
            {
                throw new EditException($"'{path}' is not a setting path such as 'title' or 'button.url'.");
            }

            if (page)
            {
                CheckPageKey(segments[0]);
                SetValue(target, segments, value?.DeepClone(), language, path);
            }
            else
            {
                SetItemValue(target, segments, value?.DeepClone(), language, path);
            }
        }
    }

    private static void CheckPageKey(string key)
    {
        if (PageOwnedSettings.Contains(key))
        {
            throw new EditException($"'{key}' follows the page's own name, address and language (or the component's name), which this tool does not " +
                "change: change_page_settings changes those of a database page, change_shared_component the name of a component.");
        }
    }

    private void SetItemValue(JsonObject item, string[] segments, JsonNode value, string language, string path)
    {
        var key = segments[0];
        if (ItemOwnedKeys.Contains(key))
        {
            throw new EditException($"'{key}' identifies the item and cannot be set.");
        }

        if (key == HiddenKey)
        {
            throw new EditException("Hide or show an item with hide_section, show_section, hide_block or show_block.");
        }

        if (key != BlocksKey)
        {
            SetValue(item, segments, value, language, path);
            return;
        }

        if (segments.Length <= BlockSettingStart)
        {
            throw new EditException("Blocks are added, moved and removed with their own operations; set a value of a block with " +
                "'blocks.<block id>.<setting>' or block_id.");
        }

        var block = FindListItem(GetBlocks(item), segments[1]) as JsonObject
            ?? throw new EditException($"There is no block '{segments[1]}' for '{path}'.", mayLackDefaults: true);
        SetItemValue(block, segments[BlockSettingStart..], value, language, path);
    }

    private void SetValue(JsonObject target, string[] segments, JsonNode value, string language, string path)
    {
        var parent = FindParent(target, segments, value, path);
        if (parent == null)
        {
            return;
        }

        var last = segments[^1];
        if (parent is JsonArray list)
        {
            SetListItem(list, last, value, language, path);
            return;
        }

        var parentObjectNode = (JsonObject)parent;
        language = GetTextLanguage(parentObjectNode[last], language, path);
        if (value == null && language == null)
        {
            parentObjectNode.Remove(last);
            return;
        }

        parentObjectNode[last] = SetText(parentObjectNode[last]?.DeepClone(), value, language, path);
    }

    private static JsonNode FindParent(JsonObject target, string[] segments, JsonNode value, string path)
    {
        JsonNode parent = target;
        foreach (var segment in segments[..^1])
        {
            var child = GetChild(parent, segment);
            if (child == null)
            {
                if (value == null)
                {
                    return null;
                }

                if (parent is not JsonObject parentObject)
                {
                    throw new EditException($"The list in '{path}' has no item '{segment}'.");
                }

                child = new JsonObject();
                parentObject[segment] = child;
            }

            if (child is JsonValue)
            {
                throw new EditException($"'{path}' goes through '{segment}', which holds a value rather than settings.");
            }

            parent = child;
        }

        return parent;
    }

    private void SetListItem(JsonArray list, string last, JsonNode value, string language, string path)
    {
        var index = FindListIndex(list, last);
        if (index < 0)
        {
            throw new EditException($"The list in '{path}' has no item '{last}'.");
        }

        if (value == null)
        {
            throw new EditException($"'{path}' is an item of a list; to remove it, set the whole list.");
        }

        language = GetTextLanguage(list[index], language, path);
        list[index] = SetText(list[index]?.DeepClone(), value, language, path);
    }

    // On a page, a setting that holds one text takes the page's own language: the value is then set as a text without one.
    private string GetTextLanguage(JsonNode current, string language, string path)
    {
        if (language == null || IsTranslations(current))
        {
            return language;
        }

        if (string.IsNullOrEmpty(PageLanguage))
        {
            throw new EditException($"'{path}' holds one text for every language, so language does not apply; set it without language.",
                mayLackDefaults: current == null && !StartsWithOneText);
        }

        if (!language.Equals(PageLanguage, StringComparison.OrdinalIgnoreCase))
        {
            throw new EditException($"'{path}' holds one text, in the page's language {PageLanguage}, so the text's language must be " +
                $"{PageLanguage}; a {language} text goes into the page's {language} language version.");
        }

        return null;
    }

    private JsonNode SetText(JsonNode current, JsonNode value, string language, string path) =>
        language == null ? SetUntranslatedText(current, value, path) : SetTranslatedText(current, value, language, path);

    private JsonNode SetUntranslatedText(JsonNode current, JsonNode value, string path)
    {
        if (IsTranslations(current) && value is JsonValue)
        {
            throw new EditException($"'{path}' holds a text per language ({string.Join(", ", ((JsonObject)current).Select(x => x.Key))}); " +
                "pass language to set one of them.");
        }

        if (KeepsOneText && ContainsTranslations(value))
        {
            throw new EditException(_kind == PageDocumentKind.SharedComponent
                ? $"'{path}' takes one text, not a text per language: a Shared Component shows the same text in every language version it stands on."
                : $"'{path}' takes one text, not a text per language: each language version of a Multilanguage Page holds its own texts, so set the text in that version.");
        }

        return value;
    }

    private static JsonObject SetTranslatedText(JsonNode current, JsonNode value, string language, string path)
    {
        var translations = (JsonObject)current;
        var key = translations.Select(x => x.Key).FirstOrDefault(x => x.Equals(language, StringComparison.OrdinalIgnoreCase)) ?? language;
        if (value == null)
        {
            translations.Remove(key);
        }
        else if (GetString(value) is { } text)
        {
            translations[key] = text;
        }
        else
        {
            throw new EditException($"The {language} text of '{path}' must be a string.");
        }

        return translations;
    }

    // The store's language is read, and pinned in a review, only when a new item would start with a text per language.
    private bool AddsTextPerLanguage(IEnumerable<PageEditOperation> operations) =>
        operations.Where(x => OpName(x) is "add_section" or "add_block" && !string.IsNullOrWhiteSpace(x.Type))
            .Any(x => ContainsTranslations(SchemaDefaults.CreateItem(_schemas, x.Type.Trim(), OpName(x) == "add_block", new HashSet<string>(StringComparer.Ordinal))));

    // A default's text per language would show as is where one text is kept, so it becomes the text of the page's language, else of the store's,
    // as in the designer.
    private JsonNode InOneText(JsonNode node) => node switch
    {
        _ when IsTranslations(node) => ThemeTranslations.Translate(ThemeJson.ParseObject(node.ToJsonString()), PageLanguage ?? _defaultLanguage, _defaultLanguage),
        JsonObject value => new JsonObject(value.Select(x => KeyValuePair.Create(x.Key, InOneText(x.Value)))),
        JsonArray list => new JsonArray([.. list.Select(InOneText)]),
        _ => node?.DeepClone(),
    };

    private static bool ContainsTranslations(JsonNode node) => node switch
    {
        _ when IsTranslations(node) => true,
        JsonObject value => value.Any(x => ContainsTranslations(x.Value)),
        JsonArray list => list.Any(ContainsTranslations),
        _ => false,
    };

    private static JsonNode GetChild(JsonNode parent, string segment) => parent switch
    {
        JsonObject value => value[segment],
        JsonArray list => FindListItem(list, segment),
        _ => null,
    };

    private static JsonNode FindListItem(JsonArray list, string segment)
    {
        var index = list == null ? -1 : FindListIndex(list, segment);
        return index < 0 ? null : list[index];
    }

    private static int FindListIndex(JsonArray list, string segment)
    {
        for (var i = 0; i < list.Count; i++)
        {
            if (list[i] is JsonObject item && GetId(item) == segment)
            {
                return i;
            }
        }

        return int.TryParse(segment, out var index) && index >= 0 && index < list.Count ? index : -1;
    }

    // mayLackDefaults: the error can come from a default or a default block the new item would have had with the store's schema catalog.
    public sealed class EditException(string message, bool mayLackDefaults = false) : Exception(message)
    {
        public bool MayLackDefaults { get; } = mayLackDefaults;
    }
}
