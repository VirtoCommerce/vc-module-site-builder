using System.Text;
using System.Text.RegularExpressions;
using static VirtoCommerce.SiteBuilder.Data.Theme.CssTokenizer;

namespace VirtoCommerce.SiteBuilder.Data.Theme;

/// <summary>
/// The CSS the storefront's preview compiles from a theme's design, checked before it is saved and again before it is published: a published
/// storefront loads it as it is, so it may only style the theme's own pages, in the theme's layers, with images of the asset library. Read from
/// its tokens as a browser reads it; a rule is accepted only flat, as Sass writes it, so that the structure checked is the one a browser applies.
/// </summary>
/// <remarks>Not the rules of <see cref="CustomSectionCssValidator"/>: a theme styles html and declares layers, which a custom section may not.</remarks>
public class ThemeCssValidator(CustomSectionUrlPolicy urlPolicy)
{
    public const int MaxErrors = 50;
    public const int MaxDepth = 16;

    public const string LayerRule = "layer";
    public const string SelectorRule = "selector";
    public const string UrlRule = "url";
    public const string ForbiddenRule = "forbidden";
    public const string SyntaxRule = "syntax";
    public const string SizeRule = "size";

    public const string PresetLayer = "vc.preset";
    public const string DesignAttribute = "data-design";
    public const string PresetAttribute = "data-preset";

    /// <summary>The layers a theme's CSS may put rules in, which the storefront orders among its own.</summary>
    public static IReadOnlyList<string> Layers { get; } = ["theme", "vc.design.app", "vc.design.kit", PresetLayer];

    /// <summary>The conditional at-rules a layer may hold; @keyframes and @font-face are allowed there too.</summary>
    public static IReadOnlyList<string> ConditionalRules { get; } = ["media", "supports", "container"];

    private const string ByteOrderMark = "\uFEFF";

    // of a URL or a selector in an error
    private const int MaxShownLength = 80;

    /// <summary>
    /// Text that runs script in some browser, refused anywhere in the CSS, a comment included; not inside a longer name, so that
    /// scroll-behavior: stays allowed.
    /// </summary>
    private static readonly Regex ForbiddenTextPattern = new("(?<![A-Za-z0-9_-])(?:expression\\(|behavior:|-moz-binding|javascript:)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    // .NET's $ also matches before a final line feed; a raw '#' is refused apart: an SVG with a fragment may load as a document
    private static readonly Regex DataImagePattern = new("\\Adata:image/(?:svg\\+xml|png|webp|gif|jpeg)[;,]",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    /// <param name="name">The theme's design name, which every selector is scoped to.</param>
    /// <returns>The errors, each as "line N: rule: message", in the order of their lines; none when the CSS may be saved.</returns>
    public virtual IList<string> Validate(string css, string name)
    {
        css ??= string.Empty;
        if (css.StartsWith(ByteOrderMark, StringComparison.Ordinal))
        {
            css = css[1..];
        }

        var errors = new List<CssError>();
        var size = ThemeDesignFiles.GetSize(css);
        if (size < 0 || size > ThemeDesignFiles.MaxCssSize)
        {
            errors.Add(new CssError(1, SizeRule, size < 0
                ? "the CSS is not UTF-8 text"
                : $"the CSS is {size} bytes, more than {ThemeDesignFiles.MaxCssSize}"));
            return Format(errors);
        }

        CheckForbiddenText(css, errors);
        var tokens = TokenizeWithLines(css);
        CheckValues(tokens, errors);
        new Parser(tokens, name, errors).ParseStylesheet();

        return Format(errors);
    }

    /// <summary>An image of the asset library, or one of the image data URLs the storefront's compiler inlines icons as.</summary>
    public virtual bool IsAllowedUrl(string url) =>
        url != null && (urlPolicy.IsAssetUrl(url) || (DataImagePattern.IsMatch(url) && !url.Contains('#')));

    protected virtual void CheckForbiddenText(string css, List<CssError> errors)
    {
        var text = css.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Replace('\f', '\n');
        var line = 1;
        var position = 0;
        foreach (Match match in ForbiddenTextPattern.Matches(text))
        {
            line += text.AsSpan(position, match.Index - position).Count('\n');
            position = match.Index;
            errors.Add(new CssError(line, ForbiddenRule, $"\"{match.Value.ToLowerInvariant()}\" is not allowed anywhere in the CSS"));
        }
    }

    /// <summary>The values a browser loads or runs, wherever they stand: URLs and the script properties and functions.</summary>
    protected virtual void CheckValues(IList<LineToken> tokens, List<CssError> errors)
    {
        var open = new OpenBlocks();
        for (var i = 0; i < tokens.Count; i++)
        {
            CheckValue(tokens, i, open, errors);
            open.Track(tokens[i].Token);
        }
    }

    private void CheckValue(IList<LineToken> tokens, int index, OpenBlocks open, List<CssError> errors)
    {
        var (token, line) = tokens[index];
        switch (token.Kind)
        {
            case TokenKind.Url:
                CheckUrl(token.Value, line, errors);
                break;
            case TokenKind.BadUrl:
                errors.Add(new CssError(line, UrlRule, "a url() that a browser cannot read"));
                break;
            case TokenKind.BadString:
                errors.Add(new CssError(line, SyntaxRule, "a string not closed on its line"));
                break;
            case TokenKind.String:
                CheckString(token.Value, line, open, errors);
                break;
            case TokenKind.Ident when CustomSectionCssValidator.ScriptProperties.Contains(token.Value):
                errors.Add(new CssError(line, ForbiddenRule, $"{token.Value.ToLowerInvariant()} runs script"));
                break;
            case TokenKind.Function:
                CheckFunction(tokens, index, open, errors);
                break;
        }
    }

    private void CheckString(string value, int line, OpenBlocks open, List<CssError> errors)
    {
        if (open.IsInnermostImage)
        {
            CheckUrl(value, line, errors);
        }
        else
        {
            CheckScriptText(value, line, errors);
        }
    }

    protected virtual void CheckFunction(IList<LineToken> tokens, int index, OpenBlocks open, List<CssError> errors)
    {
        var (token, line) = tokens[index];
        var name = token.Value.ToLowerInvariant();
        if (name == "expression")
        {
            errors.Add(new CssError(line, ForbiddenRule, "expression() runs script"));
        }

        // a custom function, --x(), is resolved late too, as the custom sections' check takes it
        if ((CustomSectionCssValidator.LateValueFunctions.Contains(name) || name.StartsWith("--", StringComparison.Ordinal)) &&
            open.ImageCount > 0)
        {
            errors.Add(new CssError(line, UrlRule, $"{name}() inside an image function, whose URL is then not known on save"));
        }

        // url("…") and src("…") take one quoted URL, which the string check reads
        if (name is "url" or "src" && NextNonWhitespace(tokens, index + 1) is not { Kind: TokenKind.String })
        {
            errors.Add(new CssError(line, UrlRule, $"{name}() takes one quoted URL"));
        }
    }

    protected virtual void CheckUrl(string url, int line, List<CssError> errors)
    {
        if (!IsAllowedUrl(url))
        {
            errors.Add(new CssError(line, UrlRule,
                $"\"{Shorten(url)}\" is neither a file of the asset library nor a data:image/ URL of svg+xml, png, webp, gif or jpeg"));
        }
    }

    private static void CheckScriptText(string value, int line, List<CssError> errors)
    {
        // a URL parser drops tabs and line breaks, so "java\tscript:" is read as "javascript:"
        var text = new string(value.Where(x => !char.IsWhiteSpace(x) && !char.IsControl(x)).ToArray());
        if (text.Contains("javascript:", StringComparison.OrdinalIgnoreCase))
        {
            errors.Add(new CssError(line, ForbiddenRule, "\"javascript:\" is not allowed anywhere in the CSS"));
        }
    }

    private static Token? NextNonWhitespace(IList<LineToken> tokens, int index)
    {
        for (var i = index; i < tokens.Count; i++)
        {
            if (tokens[i].Token.Kind != TokenKind.Whitespace)
            {
                return tokens[i].Token;
            }
        }

        return null;
    }

    private static string Shorten(string value) => value.Length > MaxShownLength ? value[..MaxShownLength] + "…" : value;

    private static List<string> Format(List<CssError> errors)
    {
        var sorted = errors.OrderBy(x => x.Line).ToList();
        var result = sorted.Take(MaxErrors).Select(x => $"line {x.Line}: {x.Rule}: {x.Message}").ToList();
        if (sorted.Count > MaxErrors)
        {
            result.Add($"and {sorted.Count - MaxErrors} more");
        }

        return result;
    }

    protected readonly record struct CssError(int Line, string Rule, string Message);

    /// <summary>The functions and brackets open at a token, as a browser nests them, and how many of them are image functions.</summary>
    protected sealed class OpenBlocks
    {
        private readonly Stack<string> _open = new();

        public int ImageCount { get; private set; }

        public bool IsInnermostImage => _open.TryPeek(out var innermost) && IsImage(innermost);

        // a closing token that is not the innermost one's is a token like another
        public void Track(Token token)
        {
            switch (token.Kind)
            {
                case TokenKind.Function:
                    Push(token.Value.ToLowerInvariant());
                    break;
                case TokenKind.OpenParen:
                    Push("(");
                    break;
                case TokenKind.OpenSquare:
                    Push("[");
                    break;
                case TokenKind.OpenCurly:
                    Push("{");
                    break;
                case TokenKind.CloseParen or TokenKind.CloseSquare or TokenKind.CloseCurly when ClosesInnermost(token.Kind):
                    ImageCount -= IsImage(_open.Pop()) ? 1 : 0;
                    break;
            }
        }

        private void Push(string name)
        {
            _open.Push(name);
            ImageCount += IsImage(name) ? 1 : 0;
        }

        private bool ClosesInnermost(TokenKind kind) =>
            _open.TryPeek(out var innermost) && kind switch
            {
                TokenKind.CloseSquare => innermost == "[",
                TokenKind.CloseCurly => innermost == "{",
                _ => innermost is not ("[" or "{"),
            };

        private static bool IsImage(string name) => CustomSectionCssValidator.ImageFunctions.Contains(name);
    }

    /// <summary>The rules of the CSS, read as a browser reads a style sheet; a rule that fails is skipped to its end and the reading goes on.</summary>
    private sealed class Parser(IList<LineToken> tokens, string name, List<CssError> errors)
    {
        // the tokens that are always the same text
        private static readonly Dictionary<TokenKind, string> FixedTexts = new()
        {
            [TokenKind.Whitespace] = " ",
            [TokenKind.Colon] = ":",
            [TokenKind.Comma] = ",",
            [TokenKind.OpenSquare] = "[",
            [TokenKind.CloseSquare] = "]",
            [TokenKind.OpenParen] = "(",
            [TokenKind.CloseParen] = ")",
        };

        private int _position;

        private bool AtEnd => _position >= tokens.Count;

        private LineToken Current => tokens[_position];

        private int Line => tokens.Count == 0 ? 1 : tokens[Math.Min(_position, tokens.Count - 1)].Line;

        public void ParseStylesheet()
        {
            while (SkipWhitespace())
            {
                var (token, line) = Current;
                if (token.Kind is TokenKind.Cdo or TokenKind.Cdc)
                {
                    // ignored by a browser at the top level of a style sheet
                    _position++;
                }
                else if (token.Kind == TokenKind.CloseCurly)
                {
                    Error(line, SyntaxRule, "a '}' that closes no block");
                    _position++;
                }
                else if (token.Kind == TokenKind.AtKeyword)
                {
                    ParseTopLevelAtRule(token.Value, line);
                }
                else
                {
                    Error(line, LayerRule, $"a rule outside @layer; a rule stands in one of the layers {string.Join(", ", Layers)}");
                    SkipRule();
                }
            }
        }

        private void ParseTopLevelAtRule(string keyword, int line)
        {
            var isFirst = _position == 0;
            _position++;
            if (Is(keyword, "charset"))
            {
                if (!isFirst)
                {
                    Error(line, SyntaxRule, "@charset only as the first thing in the CSS");
                }

                SkipRule();
            }
            else if (Is(keyword, "layer"))
            {
                ParseLayer(line, 0);
            }
            else if (Is(keyword, "keyframes"))
            {
                ParseKeyframes(line, 0);
            }
            else
            {
                Error(line, LayerRule, $"@{keyword.ToLowerInvariant()} is not allowed; outside a layer only @charset, @layer and @keyframes are");
                SkipRule();
            }
        }

        private void ParseLayer(int line, int depth)
        {
            var (prelude, valid) = ReadPrelude();
            if (!TryReadLayerNames(prelude, out var names) || !valid)
            {
                Error(line, LayerRule, "@layer names layers, separated by commas");
                SkipRuleEnd();
                return;
            }

            foreach (var layer in names.Where(x => !Layers.Contains(x, StringComparer.Ordinal)))
            {
                Error(line, LayerRule, $"the layer \"{layer}\" is not one of {string.Join(", ", Layers)}");
            }

            if (!AtEnd && Current.Token.Kind == TokenKind.Semicolon)
            {
                if (names.Count == 0)
                {
                    Error(line, LayerRule, "@layer names no layer");
                }

                _position++;
            }
            else if (!AtEnd && Current.Token.Kind == TokenKind.OpenCurly)
            {
                if (names.Count != 1)
                {
                    Error(line, LayerRule, "a @layer block names exactly one layer of the list; an anonymous layer is not ordered among the storefront's");
                    SkipBlock();
                    return;
                }

                _position++;
                ParseRules(names[0], depth + 1);
            }
            else
            {
                Error(line, SyntaxRule, "@layer without ';' or a block");
            }
        }

        // the rules of a layer, or of a conditional rule in one, up to the block's end
        private void ParseRules(string layer, int depth)
        {
            if (depth > MaxDepth)
            {
                Error(Line, SyntaxRule, $"rules nested more than {MaxDepth} deep");
                _position--;
                SkipBlock();
                return;
            }

            while (true)
            {
                if (!SkipWhitespace())
                {
                    Error(Line, SyntaxRule, "a block not closed");
                    return;
                }

                var (token, line) = Current;
                if (token.Kind == TokenKind.CloseCurly)
                {
                    _position++;
                    return;
                }

                if (token.Kind != TokenKind.AtKeyword)
                {
                    ParseStyleRule(layer);
                    continue;
                }

                _position++;
                if (ConditionalRules.Contains(token.Value, StringComparer.OrdinalIgnoreCase))
                {
                    ParseConditional(layer, line, token.Value, depth);
                }
                else if (Is(token.Value, "keyframes"))
                {
                    ParseKeyframes(line, depth);
                }
                else if (Is(token.Value, "font-face"))
                {
                    ParseFontFace(line);
                }
                else
                {
                    Error(line, LayerRule, $"@{token.Value.ToLowerInvariant()} is not allowed; a layer holds style rules, @media, @supports, " +
                        "@container, @keyframes and @font-face");
                    SkipRule();
                }
            }
        }

        private void ParseConditional(string layer, int line, string keyword, int depth)
        {
            var (prelude, valid) = ReadPrelude();
            if (AtEnd || Current.Token.Kind != TokenKind.OpenCurly)
            {
                Error(line, SyntaxRule, $"@{keyword.ToLowerInvariant()} without a block");
                SkipRuleEnd();
                return;
            }

            if (!valid || prelude.All(x => x.Token.Kind == TokenKind.Whitespace))
            {
                Error(line, SyntaxRule, $"@{keyword.ToLowerInvariant()} without a condition, or with a block in it");
            }

            _position++;
            ParseRules(layer, depth + 1);
        }

        private void ParseKeyframes(int line, int depth)
        {
            var (prelude, valid) = ReadPrelude();
            if (!valid || !IsKeyframesName(prelude) || AtEnd || Current.Token.Kind != TokenKind.OpenCurly)
            {
                Error(line, SyntaxRule, "@keyframes takes a name and a block");
                SkipRuleEnd();
                return;
            }

            if (depth > MaxDepth)
            {
                Error(line, SyntaxRule, $"rules nested more than {MaxDepth} deep");
                SkipBlock();
                return;
            }

            _position++;
            ParseKeyframeSteps();
        }

        // the steps of an animation, up to the block's end
        private void ParseKeyframeSteps()
        {
            while (true)
            {
                if (!SkipWhitespace())
                {
                    Error(Line, SyntaxRule, "a block not closed");
                    return;
                }

                var (token, stepLine) = Current;
                if (token.Kind == TokenKind.CloseCurly)
                {
                    _position++;
                    return;
                }

                var (steps, stepsValid) = ReadPrelude();
                if (AtEnd || Current.Token.Kind != TokenKind.OpenCurly)
                {
                    Error(stepLine, SyntaxRule, "a keyframe without a block");
                    SkipRuleEnd();
                    continue;
                }

                if (!stepsValid || !IsKeyframeSelector(steps))
                {
                    Error(stepLine, SyntaxRule, "a keyframe is from, to or percentages, separated by commas");
                }

                ParseDeclarations();
            }
        }

        private void ParseFontFace(int line)
        {
            var (prelude, valid) = ReadPrelude();
            if (AtEnd || Current.Token.Kind != TokenKind.OpenCurly)
            {
                Error(line, SyntaxRule, "@font-face without a block");
                SkipRuleEnd();
                return;
            }

            if (!valid || prelude.Any(x => x.Token.Kind != TokenKind.Whitespace))
            {
                Error(line, SyntaxRule, "@font-face takes nothing before its block");
            }

            ParseDeclarations();
        }

        private void ParseStyleRule(string layer)
        {
            var line = Current.Line;
            var (prelude, valid) = ReadPrelude();
            if (AtEnd || Current.Token.Kind != TokenKind.OpenCurly)
            {
                Error(line, SyntaxRule, "a declaration or a selector outside a rule's block");
                SkipRuleEnd();
                return;
            }

            if (!valid)
            {
                Error(line, SelectorRule, "a selector with a block in it");
            }
            else
            {
                CheckSelectors(prelude, layer, line);
            }

            ParseDeclarations();
        }

        // a rule's declarations: flat, as Sass writes them; a nested rule or at-rule would be applied where the selectors were not checked
        private void ParseDeclarations()
        {
            var line = Current.Line;
            _position++;
            var open = new Stack<TokenKind>();
            while (!AtEnd)
            {
                var (token, tokenLine) = Current;
                _position++;
                if (token.Kind == TokenKind.CloseCurly && open.Count == 0)
                {
                    return;
                }

                if (token.Kind == TokenKind.OpenCurly)
                {
                    Error(tokenLine, SyntaxRule, "a nested rule or block in declarations: the CSS must be flat");
                }
                else if (token.Kind == TokenKind.AtKeyword)
                {
                    Error(tokenLine, SyntaxRule, $"@{token.Value.ToLowerInvariant()} in declarations: the CSS must be flat");
                }

                Track(open, token.Kind);
            }

            Error(line, SyntaxRule, "a block not closed");
        }

        private void CheckSelectors(List<LineToken> prelude, string layer, int line)
        {
            var attribute = layer == PresetLayer ? PresetAttribute : DesignAttribute;
            foreach (var item in Split(prelude, TokenKind.Comma).Where(x => !StartsWithThemeCompound(x, attribute)))
            {
                var text = Shorten(string.Concat(item.Select(x => Text(x.Token))).Trim());
                Error(item.Count > 0 ? item[0].Line : line, SelectorRule,
                    $"\"{text}\" does not start with html[{attribute}=\"{name}\"] (html.dark[{attribute}=\"{name}\"] for dark)");
            }
        }

        // the first compound selector is html with [data-design="<name>"] at its top: whatever else it holds only narrows it
        private bool StartsWithThemeCompound(List<LineToken> item, string attribute)
        {
            var tokensOfItem = Trim(item);
            if (!StartsWithHtml(tokensOfItem))
            {
                return false;
            }

            var found = false;
            var open = new Stack<TokenKind>();
            for (var i = 1; i < tokensOfItem.Count; i++)
            {
                var token = tokensOfItem[i].Token;
                if (open.Count == 0 && EndsCompound(token))
                {
                    break;
                }

                if (open.Count == 0 && token.Kind == TokenKind.OpenSquare)
                {
                    var end = FindClose(tokensOfItem, i);
                    if (end < 0)
                    {
                        return false;
                    }

                    found |= IsThemeAttribute(tokensOfItem.GetRange(i + 1, end - i - 1), attribute);
                    i = end;
                    continue;
                }

                Track(open, token.Kind);
            }

            return found;
        }

        // the type selector html, and not a namespace prefix of that name
        private static bool StartsWithHtml(List<LineToken> item) =>
            item.Count > 0 && item[0].Token is { Kind: TokenKind.Ident } first && Is(first.Value, "html") && !HasNamespaceBar(item);

        private static bool HasNamespaceBar(List<LineToken> item) =>
            item.Count > 1 && item[1].Token is { Kind: TokenKind.Delim, Value: "|" };

        private static bool EndsCompound(Token token) =>
            token.Kind == TokenKind.Whitespace || token is { Kind: TokenKind.Delim, Value: ">" or "+" or "~" or "|" };

        // exactly [<attribute>="<name>"], the value as a string or an ident, with no flag
        private bool IsThemeAttribute(List<LineToken> inner, string attribute)
        {
            var parts = inner.Where(x => x.Token.Kind != TokenKind.Whitespace).Select(x => x.Token).ToList();

            return parts is [{ Kind: TokenKind.Ident } attributeName, { Kind: TokenKind.Delim, Value: "=" }, { Kind: TokenKind.String or TokenKind.Ident } value] &&
                   Is(attributeName.Value, attribute) && string.Equals(value.Value, name, StringComparison.Ordinal);
        }

        private static bool IsKeyframeSelector(List<LineToken> prelude) =>
            Split(prelude, TokenKind.Comma).All(item =>
            {
                var parts = Trim(item);
                return parts.Count == 1 && IsKeyframeStep(parts[0].Token);
            });

        private static bool IsKeyframeStep(Token token) =>
            token.Kind == TokenKind.Percentage || (token.Kind == TokenKind.Ident && (Is(token.Value, "from") || Is(token.Value, "to")));

        private static bool IsKeyframesName(List<LineToken> prelude)
        {
            var nameTokens = prelude.Where(x => x.Token.Kind != TokenKind.Whitespace).ToList();
            return nameTokens.Count == 1 && nameTokens[0].Token.Kind is TokenKind.Ident or TokenKind.String;
        }

        /// <summary>
        /// The layers a prelude names, none for an anonymous one; false when it is not a list of names. A dot inside an ident stays
        /// escaped: vc\.preset is one top-level layer, not vc.preset.
        /// </summary>
        private static bool TryReadLayerNames(List<LineToken> prelude, out List<string> names)
        {
            names = [];
            foreach (var item in Split(prelude, TokenKind.Comma))
            {
                var parts = Trim(item);
                if (parts.Count == 0 && names.Count == 0 && prelude.All(x => x.Token.Kind == TokenKind.Whitespace))
                {
                    return true;
                }

                if (!TryReadLayerName(parts, out var layer))
                {
                    return false;
                }

                names.Add(layer);
            }

            return true;
        }

        // a name is idents joined by dots, with nothing between them
        private static bool TryReadLayerName(List<LineToken> parts, out string layer)
        {
            layer = null;
            if (int.IsEvenInteger(parts.Count))
            {
                return false;
            }

            var result = new StringBuilder();
            for (var i = 0; i < parts.Count; i++)
            {
                var token = parts[i].Token;
                if (int.IsEvenInteger(i) ? token.Kind != TokenKind.Ident : token is not { Kind: TokenKind.Delim, Value: "." })
                {
                    return false;
                }

                result.Append(token.Kind == TokenKind.Ident ? token.Value.Replace(".", "\\.", StringComparison.Ordinal) : token.Value);
            }

            layer = result.ToString();
            return true;
        }

        /// <summary>The tokens up to a '{' or a ';' outside any parentheses or brackets, or to the end of the block; stops before it.</summary>
        /// <returns>The tokens, and whether they hold no block a browser would read as part of them.</returns>
        private (List<LineToken> Prelude, bool Valid) ReadPrelude()
        {
            var prelude = new List<LineToken>();
            var valid = true;
            var open = new Stack<TokenKind>();
            while (!AtEnd)
            {
                var token = Current.Token;
                if (open.Count == 0 && token.Kind is TokenKind.OpenCurly or TokenKind.Semicolon or TokenKind.CloseCurly)
                {
                    break;
                }

                if (token.Kind == TokenKind.OpenCurly)
                {
                    valid = false;
                }

                Track(open, token.Kind);
                prelude.Add(Current);
                _position++;
            }

            return (prelude, valid);
        }

        // after a rule that failed: past its block or its ';', or up to the end of the block it stands in
        private void SkipRule()
        {
            ReadPrelude();
            SkipRuleEnd();
        }

        private void SkipRuleEnd()
        {
            if (AtEnd)
            {
                return;
            }

            if (Current.Token.Kind == TokenKind.OpenCurly)
            {
                SkipBlock();
            }
            else if (Current.Token.Kind == TokenKind.Semicolon)
            {
                _position++;
            }
        }

        // from its '{' past its '}', nested blocks included
        private void SkipBlock()
        {
            _position++;
            var open = new Stack<TokenKind>();
            while (!AtEnd)
            {
                var kind = Current.Token.Kind;
                _position++;
                if (kind == TokenKind.CloseCurly && open.Count == 0)
                {
                    return;
                }

                Track(open, kind);
            }
        }

        private bool SkipWhitespace()
        {
            while (!AtEnd && Current.Token.Kind == TokenKind.Whitespace)
            {
                _position++;
            }

            return !AtEnd;
        }

        private void Error(int line, string rule, string message) => errors.Add(new CssError(line, rule, message));

        // as a browser nests blocks: only the innermost block's closing token ends it
        private static void Track(Stack<TokenKind> open, TokenKind kind)
        {
            switch (kind)
            {
                case TokenKind.Function:
                case TokenKind.OpenParen:
                    open.Push(TokenKind.CloseParen);
                    break;
                case TokenKind.OpenSquare:
                    open.Push(TokenKind.CloseSquare);
                    break;
                case TokenKind.OpenCurly:
                    open.Push(TokenKind.CloseCurly);
                    break;
                case TokenKind.CloseParen or TokenKind.CloseSquare or TokenKind.CloseCurly when open.TryPeek(out var expected) && expected == kind:
                    open.Pop();
                    break;
            }
        }

        private static int FindClose(List<LineToken> item, int index)
        {
            var open = new Stack<TokenKind>();
            for (var i = index; i < item.Count; i++)
            {
                Track(open, item[i].Token.Kind);
                if (open.Count == 0)
                {
                    return i;
                }
            }

            return -1;
        }

        private static List<List<LineToken>> Split(List<LineToken> prelude, TokenKind separator)
        {
            var items = new List<List<LineToken>> { new() };
            var open = new Stack<TokenKind>();
            foreach (var token in prelude)
            {
                if (open.Count == 0 && token.Token.Kind == separator)
                {
                    items.Add([]);
                    continue;
                }

                Track(open, token.Token.Kind);
                items[^1].Add(token);
            }

            return items;
        }

        private static List<LineToken> Trim(List<LineToken> item)
        {
            var start = 0;
            var end = item.Count;
            while (start < end && item[start].Token.Kind == TokenKind.Whitespace)
            {
                start++;
            }

            while (end > start && item[end - 1].Token.Kind == TokenKind.Whitespace)
            {
                end--;
            }

            return item.GetRange(start, end - start);
        }

        private static string Text(Token token) => token.Kind switch
        {
            TokenKind.Function => token.Value + "(",
            TokenKind.AtKeyword => "@" + token.Value,
            TokenKind.Hash => "#" + token.Value,
            TokenKind.String => $"\"{token.Value}\"",
            _ => FixedTexts.GetValueOrDefault(token.Kind, token.Value),
        };

        private static bool Is(string value, string expected) => string.Equals(value, expected, StringComparison.OrdinalIgnoreCase);
    }
}
