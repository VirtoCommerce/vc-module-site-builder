using System.Diagnostics.CodeAnalysis;
using Newtonsoft.Json.Linq;
using VirtoCommerce.SiteBuilder.Core;
using VirtoCommerce.SiteBuilder.Core.Models;
using VirtoCommerce.SiteBuilder.Core.Services;
using VirtoCommerce.SiteBuilder.Data.Theme;
using VirtoCommerce.Platform.Core.Common;

namespace VirtoCommerce.SiteBuilder.Data.Validation;

/// <param name="urlPolicyFactory">Called for each check, as a policy reads the asset library's address once; without it no font file is accepted.</param>
public class SiteBuilderContentGuard(ISiteBuilderHtmlSanitizer htmlSanitizer, Func<CustomSectionUrlPolicy> urlPolicyFactory)
    : ThemeContentReader, ISiteBuilderContentGuard
{
    private const string HtmlFieldType = "html";
    private const string RichTextFieldType = "text";
    private const string MarkdownFieldType = "markdown";
    private const string UrlFieldType = "url";
    private const string LinkFieldType = "link";
    private const string ImagesFieldType = "images";
    private const string UrlFormat = "url";
    private const string MarkdownProperty = "markdown";
    private const string HtmlProperty = "html";
    private const string PaletteTokensKey = "paletteTokens";

    private static readonly string[] UrlKeyEndings = ["url", "link", "href", "src", "image", "images"];

    public SiteBuilderContentGuard()
        : this(new SiteBuilderHtmlSanitizer())
    {
    }

    public SiteBuilderContentGuard(ISiteBuilderHtmlSanitizer htmlSanitizer)
        : this(htmlSanitizer, urlPolicyFactory: null)
    {
    }

    public virtual SiteBuilderContentGuardResult GuardPage(JToken document, string name, JObject catalog)
    {
        var result = AbstractTypeFactory<SiteBuilderContentGuardResult>.TryCreateInstance();
        if (document == null)
        {
            return result;
        }

        if (catalog != null)
        {
            GuardItems(GetItems(document), ModuleConstants.SchemaKinds.Sections, name, catalog, result);
        }

        GuardValues(document, name, result);

        return result;
    }

    public virtual SiteBuilderContentGuardResult GuardThemeFile(string file, JToken content, JObject catalog)
    {
        var result = AbstractTypeFactory<SiteBuilderContentGuardResult>.TryCreateInstance();
        if (content == null)
        {
            return result;
        }

        if (IsPaletteFile(file))
        {
            GuardPalette(content, file, catalog, result);
        }
        else if (file.Equals(ThemeStorage.StylesFile, StringComparison.OrdinalIgnoreCase))
        {
            GuardStyles(content, file, catalog, result);
        }
        else if (catalog != null && file.StartsWith(ThemeStorage.TemplatesFolder + "/", StringComparison.OrdinalIgnoreCase))
        {
            GuardItems(GetItems(content), ModuleConstants.SchemaKinds.Sections, file, catalog, result);
        }
        else if (catalog != null && IsSectionGroupFile(file))
        {
            GuardItems((content as JObject)?["content"] as JArray ?? [], ModuleConstants.SchemaKinds.Sections, file, catalog, result);
        }

        GuardValues(content, file, result);

        return result;
    }

    /// <summary>The document's own tokens, as the guard sanitizes them in place; a legacy array starts with the page settings.</summary>
    protected virtual IEnumerable<JToken> GetItems(JToken document) => document switch
    {
        JObject envelope => envelope["content"] as JArray ?? [],
        JArray legacy => legacy.Skip(1),
        _ => [],
    };

    protected virtual void GuardItems(IEnumerable<JToken> items, string kind, string name, JObject catalog, SiteBuilderContentGuardResult result)
    {
        foreach (var item in items.OfType<JObject>().ToList())
        {
            var fields = GetFields(GetItemSchema(catalog, kind, GetString(item, "type")), kind, catalog);
            VisitValues(item, fields, path: null, (field, value, _) => GuardField(field, value, name, result));

            if (item["blocks"] is JArray blocks)
            {
                GuardItems(blocks, ModuleConstants.SchemaKinds.Blocks, name, catalog, result);
            }
        }
    }

    protected virtual void GuardField(JObject field, JToken value, string name, SiteBuilderContentGuardResult result)
    {
        if (value == null)
        {
            return;
        }

        if (IsLinkField(field) || GetString(field, "type") == ImagesFieldType)
        {
            GuardFieldUrls(field, value, name, result);
        }

        GuardFieldHtml(field, value, result);
    }

    private void GuardFieldUrls(JObject field, JToken value, string name, SiteBuilderContentGuardResult result)
    {
        foreach (var text in GetTexts(value))
        {
            var schemes = ContentUrlScheme.GetSchemes((string)text).ToList();
            if (schemes.FirstOrDefault(ContentUrlScheme.RunsScript) is { } scheme)
            {
                AddScriptUrlError(text, scheme, name, result);
            }
            // a link may not open a document it carries; an image may
            else if (IsLinkField(field) && schemes.Contains(ContentUrlScheme.Data))
            {
                result.Errors.Add($"{name}: '{GetPath(text)}' links to a data: URL");
            }
        }
    }

    private void GuardFieldHtml(JObject field, JToken value, SiteBuilderContentGuardResult result)
    {
        var type = GetString(field, "type");
        var resultType = GetString(field, "resultType");
        if (IsHtmlValue(type, resultType))
        {
            // every text of the value is HTML, but for a markdown value's source
            foreach (var text in GetTexts(value).Where(x => x.Parent is not JProperty { Name: MarkdownProperty }))
            {
                Sanitize(text, result);
            }
        }
        else if (type == MarkdownFieldType && resultType != MarkdownFieldType)
        {
            // a plain or translated text of a markdown value is the HTML the storefront shows
            foreach (var text in GetMarkdownHtmlTexts(value))
            {
                Sanitize(text, result);
            }
        }
    }

    /// <summary>The checks that need no schema, so content saved without a catalog gets them too.</summary>
    protected virtual void GuardValues(JToken content, string name, SiteBuilderContentGuardResult result)
    {
        foreach (var token in GetTokens(content))
        {
            if (token is JObject markdown && IsMarkdownValue(markdown))
            {
                Sanitize((JValue)markdown[HtmlProperty], result);
            }
            else if (token is JProperty property && IsUrlKey(property.Name))
            {
                GuardUrlTexts(property.Value, name, result);
            }
        }
    }

    private static bool IsHtmlValue(string type, string resultType) =>
        type is HtmlFieldType or RichTextFieldType || (type == MarkdownFieldType && resultType == HtmlFieldType);

    /// <summary>A <c>{ markdown, html }</c> value is left out: <see cref="GuardValues"/> sanitizes its HTML.</summary>
    private static IEnumerable<JValue> GetMarkdownHtmlTexts(JToken value) => value switch
    {
        JValue { Type: JTokenType.String } text => [text],
        JObject translation when !IsMarkdownValue(translation) => translation.Properties().Select(x => x.Value).OfType<JValue>().Where(x => x.Type == JTokenType.String),
        _ => [],
    };

    private void GuardUrlTexts(JToken value, string name, SiteBuilderContentGuardResult result)
    {
        foreach (var text in GetUrlTexts(value))
        {
            if (ContentUrlScheme.GetSchemes((string)text).FirstOrDefault(ContentUrlScheme.RunsScript) is { } scheme)
            {
                AddScriptUrlError(text, scheme, name, result);
            }
        }
    }

    /// <summary>Only URLs are checked: a text such as "JavaScript: tips" is no link.</summary>
    protected virtual bool IsUrlKey(string key) =>
        UrlKeyEndings.Any(x => key.EndsWith(x, StringComparison.OrdinalIgnoreCase));

    /// <summary>Any other object is left out: its own keys decide whether it holds a URL.</summary>
    protected virtual IEnumerable<JValue> GetUrlTexts(JToken value) => value switch
    {
        JValue { Type: JTokenType.String } text => [text],
        JArray list => list.OfType<JValue>().Where(x => x.Type == JTokenType.String),
        JObject translation when !IsMarkdownValue(translation) => translation.Properties().Select(x => x.Value).OfType<JValue>().Where(x => x.Type == JTokenType.String),
        _ => [],
    };

    // a value can be both a schema field and of a key that names a URL
    private static void AddScriptUrlError(JValue text, string scheme, string name, SiteBuilderContentGuardResult result)
    {
        var error = $"{name}: '{GetPath(text)}' holds a {scheme}: URL, which runs script";
        if (!result.Errors.Contains(error))
        {
            result.Errors.Add(error);
        }
    }

    protected virtual void GuardStyles(JToken content, string file, JObject catalog, SiteBuilderContentGuardResult result)
    {
        var urlPolicy = urlPolicyFactory?.Invoke();
        result.Errors.AddRange(ThemeStyles.Validate(content, file, catalog, GetPaletteTokens(catalog), url => urlPolicy?.IsAssetUrl(url) == true));
    }

    protected virtual void GuardPalette(JToken content, string file, JObject catalog, SiteBuilderContentGuardResult result)
    {
        if (content.Type == JTokenType.Null)
        {
            return;
        }

        if (content is not JObject palette)
        {
            result.Errors.Add($"{file}: not an object of token colors");
            return;
        }

        var tokens = GetPaletteTokens(catalog);
        foreach (var property in palette.Properties())
        {
            if (tokens != null ? !tokens.Contains(property.Name) : !ThemePaletteValues.IsTokenName(property.Name))
            {
                result.Errors.Add($"{file}: '{property.Name}' is not a palette token the storefront has");
            }

            if (property.Value.Type != JTokenType.Null && !(property.Value is JValue { Type: JTokenType.String } color && ThemePaletteValues.IsColor((string)color)))
            {
                result.Errors.Add($"{file}: '{property.Name}' is not a CSS color");
            }
        }
    }

    // light and dark together: a palette written for an older storefront may hold a token of either
    [SuppressMessage("Major Code Smell", "S1168:Empty arrays and collections should be returned instead of null",
        Justification = "null means the catalog lists no palette tokens, so token names are checked by their form; an empty set would refuse every token.")]
    protected virtual ISet<string> GetPaletteTokens(JObject catalog)
    {
        if (catalog?[PaletteTokensKey] is not JObject tokens)
        {
            return null;
        }

        var names = GetStrings(tokens["light"]).Concat(GetStrings(tokens["dark"])).ToHashSet(StringComparer.Ordinal);
        return names.Count > 0 ? names : null;
    }

    protected virtual void Sanitize(JValue text, SiteBuilderContentGuardResult result)
    {
        if (text is not { Type: JTokenType.String })
        {
            return;
        }

        var html = (string)text;
        var sanitized = htmlSanitizer.Sanitize(html);
        if (!string.Equals(html, sanitized, StringComparison.Ordinal))
        {
            text.Value = sanitized;
            result.Changed = true;
        }
    }

    protected virtual bool IsLinkField(JObject field) =>
        GetString(field, "format") == UrlFormat || GetString(field, "type") is UrlFieldType or LinkFieldType;

    /// <summary>What a markdown setting stores when its schema names no result type: <c>{ markdown, html }</c>.</summary>
    protected static bool IsMarkdownValue(JObject value) =>
        value.ContainsKey(MarkdownProperty) && value[HtmlProperty] is JValue { Type: JTokenType.String };

    private static bool IsPaletteFile(string file) =>
        string.Equals(file, ThemeStorage.PaletteFile, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(file, ThemeStorage.DarkPaletteFile, StringComparison.OrdinalIgnoreCase);

    private static bool IsSectionGroupFile(string file) =>
        string.Equals(file, ThemeStorage.HeaderGroupFile, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(file, ThemeStorage.FooterGroupFile, StringComparison.OrdinalIgnoreCase);

    private static List<JValue> GetTexts(JToken value) =>
        GetTokens(value).OfType<JValue>().Where(x => x.Type == JTokenType.String).ToList();

    private static List<JToken> GetTokens(JToken value) => value is JContainer container ? container.DescendantsAndSelf().ToList() : [value];

    private static string GetPath(JToken token) => string.IsNullOrEmpty(token.Path) ? "$" : token.Path;
}
