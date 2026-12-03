using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace VirtoCommerce.SiteBuilder.Data.Services;

public enum PageSettingsConversionStatus
{
    Unchanged,
    Converted,
    Skipped,
}

public static class PageSettingsConversionProblems
{
    public const string Empty = "empty";
    public const string InvalidJson = "invalid-json";
    public const string UnknownFormat = "unknown-format";
    public const string HeaderIsNotText = "header-is-not-text";
}

/// <param name="Content">The converted page; the page as it was given when nothing is converted.</param>
/// <param name="Problem">One of <see cref="PageSettingsConversionProblems"/> for a skipped page; <c>null</c> otherwise.</param>
public sealed record PageSettingsConversion(PageSettingsConversionStatus Status, string Content, bool AddedBreadcrumbs = false, bool AddedHeading = false,
    string Problem = null);

/// <summary>
/// Moves a page's H1 and breadcrumbs from its settings, where Page Builder kept them, into sections at its top, where the storefront drew them.
/// The rest of the page stays as it is written: it is not sanitized, which would rewrite the HTML of every page.
/// </summary>
public static class PageSettingsConverter
{
    public const string BreadcrumbsType = "breadcrumbs";
    public const string HeadingType = "page-heading";

    private const int EscapedCodeLength = 4;
    /// <summary>A backslash and the character it escapes, such as <c>\u</c>.</summary>
    private const int EscapeLength = 2;
    private const int LastControlCharacter = 0x9F;

    private const string HeaderSetting = "header";
    private const string HideBreadcrumbsSetting = "hideBreadcrumbs";
    private const string NameSetting = "name";
    private const string SettingsType = "settings";
    private const string TypeProperty = "type";

    private static readonly JsonSerializerOptions _compact = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    private static readonly JsonSerializerOptions _indented = new(_compact) { WriteIndented = true, NewLine = "\n" };

    public static PageSettingsConversion Convert(string content)
    {
        if (string.IsNullOrWhiteSpace(content))
        {
            return Skip(content, PageSettingsConversionProblems.Empty);
        }

        try
        {
            return ConvertDocument(content, JsonNode.Parse(content));
        }
        // a repeated property is found when it is first read, half of a surrogate pair when it is written
        catch (Exception ex) when (ex is JsonException or ArgumentException or InvalidOperationException)
        {
            return Skip(content, PageSettingsConversionProblems.InvalidJson);
        }
    }

    private static PageSettingsConversion ConvertDocument(string content, JsonNode root)
    {
        if (!TryRead(root, out var settings, out var sections, out var firstSection))
        {
            return Skip(content, PageSettingsConversionProblems.UnknownFormat);
        }

        var header = settings[HeaderSetting];
        if (header != null && header.GetValueKind() != JsonValueKind.String)
        {
            return Skip(content, PageSettingsConversionProblems.HeaderIsNotText);
        }

        var headerText = (string)header;
        var hidesBreadcrumbs = IsTruthy(settings[HideBreadcrumbsSetting]);
        if (hidesBreadcrumbs && string.IsNullOrEmpty(headerText))
        {
            return new PageSettingsConversion(PageSettingsConversionStatus.Unchanged, content);
        }

        var (addBreadcrumbs, addHeading) = AddSections(sections, firstSection, headerText, hidesBreadcrumbs);

        settings.Remove(HeaderSetting);
        settings[HideBreadcrumbsSetting] = true;

        // the storefront names a page without a name by its header
        if (!string.IsNullOrWhiteSpace(headerText) && !IsTruthy(settings[NameSetting]))
        {
            settings[NameSetting] = headerText;
        }

        var converted = UnescapeText(root.ToJsonString(content.Contains('\n') ? _indented : _compact));

        return new PageSettingsConversion(PageSettingsConversionStatus.Converted, converted, addBreadcrumbs, addHeading);
    }

    /// <summary>A section of a type the page holds already, even hidden, is not added again.</summary>
    private static (bool AddedBreadcrumbs, bool AddedHeading) AddSections(JsonArray sections, int firstSection, string headerText, bool hidesBreadcrumbs)
    {
        var existing = sections.Skip(firstSection).OfType<JsonObject>().ToList();
        var addBreadcrumbs = !hidesBreadcrumbs && !existing.Exists(x => IsOfType(x, BreadcrumbsType));
        var addHeading = !string.IsNullOrWhiteSpace(headerText) && !existing.Exists(x => IsOfType(x, HeadingType));

        if (addHeading)
        {
            sections.Insert(firstSection, new JsonObject { ["id"] = NewId(existing, "pageheading"), [TypeProperty] = HeadingType, ["text"] = headerText });
        }

        if (addBreadcrumbs)
        {
            sections.Insert(firstSection, new JsonObject { ["id"] = NewId(existing, BreadcrumbsType), [TypeProperty] = BreadcrumbsType });
        }

        return (addBreadcrumbs, addHeading);
    }

    /// <param name="firstSection">Where the sections start in <paramref name="sections"/>: the old format keeps the settings as the first item.</param>
    private static bool TryRead(JsonNode root, out JsonObject settings, out JsonArray sections, out int firstSection)
    {
        switch (root)
        {
            case JsonObject page when page["settings"] is JsonObject pageSettings && page["content"] is JsonArray pageSections:
                (settings, sections, firstSection) = (pageSettings, pageSections, 0);
                return true;
            case JsonArray { Count: > 0 } legacy when legacy[0] is JsonObject legacySettings && IsOfType(legacySettings, SettingsType):
                (settings, sections, firstSection) = (legacySettings, legacy, 1);
                return true;
            default:
                (settings, sections, firstSection) = (null, null, 0);
                return false;
        }
    }

    private static bool IsOfType(JsonObject item, string type) =>
        item[TypeProperty] is JsonValue value && value.GetValueKind() == JsonValueKind.String && (string)value == type;

    /// <summary>As JavaScript reads it, since the storefront decides by it what to draw.</summary>
    private static bool IsTruthy(JsonNode node) => node?.GetValueKind() switch
    {
        null or JsonValueKind.Null or JsonValueKind.Undefined or JsonValueKind.False => false,
        JsonValueKind.String => ((string)node).Length > 0,
        JsonValueKind.Number => (double)node is not 0,
        _ => true,
    };

    private static string NewId(List<JsonObject> sections, string prefix)
    {
        var ids = sections.Select(x => x["id"]?.ToString()).ToHashSet(StringComparer.Ordinal);
        var number = 1;
        while (ids.Contains($"{prefix}{number}"))
        {
            number++;
        }

        return $"{prefix}{number}";
    }

    /// <summary>Even the relaxed encoder escapes emoji, non-breaking spaces and icon font characters, which pages hold as they are.</summary>
    private static string UnescapeText(string json)
    {
        var result = new StringBuilder(json.Length);
        for (var i = 0; i < json.Length; i++)
        {
            if (json[i] != '\\')
            {
                result.Append(json[i]);
            }
            else if (json[i + 1] == 'u' && ParseCode(json, i + EscapeLength) is > LastControlCharacter and var code)
            {
                result.Append((char)code);
                i += 1 + EscapedCodeLength;
            }
            else
            {
                result.Append(json, i, EscapeLength);
                i += EscapeLength - 1;
            }
        }

        return result.ToString();
    }

    private static int ParseCode(string json, int start) =>
        int.Parse(json.AsSpan(start, EscapedCodeLength), NumberStyles.HexNumber, CultureInfo.InvariantCulture);

    private static PageSettingsConversion Skip(string content, string problem) =>
        new(PageSettingsConversionStatus.Skipped, content, Problem: problem);
}
