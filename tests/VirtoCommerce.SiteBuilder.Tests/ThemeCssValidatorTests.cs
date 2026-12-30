using System.Linq;
using VirtoCommerce.SiteBuilder.Data.Theme;
using Xunit;

namespace VirtoCommerce.SiteBuilder.Tests;

/// <summary>What the CSS of a theme's design may hold: every rule with an example it refuses, and the images it lets through.</summary>
public class ThemeCssValidatorTests
{
    private const string Name = "sb-acme";
    private const string Root = """html[data-design="sb-acme"]""";

    [Theory]
    [InlineData("@layer theme, vc.design.app;")]
    [InlineData("""@layer theme { html[data-design="sb-acme"] .vc-button, html.dark[data-design="sb-acme"] { color: red; } }""")]
    [InlineData("""@layer vc.preset { html[data-preset="sb-acme"] { --color-primary: #123; } }""")]
    [InlineData("""@layer theme { @media (min-width: 1px) { html[data-design="sb-acme"] { scroll-behavior: smooth; } } }""")]
    [InlineData("\uFEFF@layer theme, vc.design.app;")]
    [InlineData("""@layer theme { @supports (display: grid) { html[data-design="sb-acme"] { display: grid; } } }""")]
    [InlineData("""@layer theme { @container (min-width: 1px) { html[data-design="sb-acme"] { color: red; } } }""")]
    [InlineData("""@layer theme { html/* a > b */[data-design="sb-acme"] { color: red; } }""")]
    [InlineData("@keyframes sb-acme-in { from { opacity: 0; } 50%, to { opacity: 1; } }")]
    [InlineData("""@layer theme { @font-face { font-family: "Acme"; src: url("https://cdn.example/assets/acme.woff2"); } }""")]
    public void Validate_AllowedCss_HasNoErrors(string css)
    {
        Assert.Empty(Validate(css));
    }

    [Theory]
    [InlineData("""url("https://cdn.example/assets/a.png")""")]
    [InlineData("url(https://cdn.example/assets/a.png)")]
    [InlineData("""url("data:image/svg+xml,%3Csvg/%3E")""")]
    [InlineData("url(data:image/png;base64,AAAA)")]
    [InlineData("url(data:image/webp;base64,AAAA)")]
    [InlineData("url(data:image/gif;base64,AAAA)")]
    [InlineData("url(data:image/jpeg;base64,AAAA)")]
    [InlineData("""image-set("https://cdn.example/assets/a.png" 1x)""")]
    [InlineData("""image-set(url("https://cdn.example/assets/a.png") calc(1x * 1)), var(--next)""")]
    public void Validate_AllowedImage_HasNoErrors(string value)
    {
        Assert.Empty(Validate($$"""@layer theme { {{Root}} { background-image: {{value}}; } }"""));
    }

    [Theory]
    [InlineData("""url("https://evil.example/a.png")""", "neither a file of the asset library")]
    [InlineData("url(//evil.example/a.png)", "neither a file of the asset library")]
    [InlineData("url(data:text/html,x)", "neither a file of the asset library")]
    [InlineData("""url("data:image/svg+xml,%3Csvg/%3E#x")""", "neither a file of the asset library")]
    [InlineData("""image-set("https://evil.example/a.png" 1x)""", "neither a file of the asset library")]
    [InlineData(@"u\72l(https://evil.example/a.png)", "neither a file of the asset library")]
    [InlineData(@"u\72l(""https://evil.example/a.png"")", "neither a file of the asset library")]
    [InlineData("""-webkit-image-set("https://evil.example/a.png" 1x)""", "neither a file of the asset library")]
    [InlineData("""cross-fade("https://evil.example/a.png", red)""", "neither a file of the asset library")]
    [InlineData("""image-set(/**/"https://evil.example/a.png" 1x)""", "neither a file of the asset library")]
    [InlineData(@"url(""https://cdn.example\\@evil.example/a.png"")", "neither a file of the asset library")]
    [InlineData("""url("https://cdn.example/assets/%2e%2e/a.png")""", "neither a file of the asset library")]
    [InlineData("""url(/**/"https://evil.example/a.png")""", "a url() that a browser cannot read")]
    [InlineData("url(a b)", "a url() that a browser cannot read")]
    [InlineData("src(var(--x))", "src() takes one quoted URL")]
    [InlineData(@"image-set(\[() ""https://evil.example/a.png"" 1x)", "neither a file of the asset library")]
    [InlineData(@"image-set(\{() ""https://evil.example/a.png"" 1x)", "neither a file of the asset library")]
    [InlineData(@"-web\212A it-image-set(""https://evil.example/a.png"" 1x)", "neither a file of the asset library")]
    [InlineData("image-set(var(--x) 1x)", "var() inside an image function")]
    [InlineData("image-set(calc(var(--x)) 1x)", "var() inside an image function")]
    [InlineData("image-set(--x() 1x)", "--x() inside an image function")]
    public void Validate_RefusedImage_NamesTheUrlRule(string value, string message)
    {
        AssertRefused($$"""@layer theme { {{Root}} { background-image: {{value}}; } }""", ThemeCssValidator.UrlRule, message);
    }

    [Theory]
    [InlineData("width: expression(alert(1))", "\"expression(\" is not allowed")]
    [InlineData(@"width: e\78 pression(1)", "expression() runs script")]
    [InlineData("behavior: none", "\"behavior:\" is not allowed")]
    [InlineData("behavior : none", "behavior runs script")]
    [InlineData("-moz-binding: none", "\"-moz-binding\" is not allowed")]
    [InlineData("color: red; /* javascript: */", "\"javascript:\" is not allowed")]
    [InlineData("""content: "java\9 script:x" """, "\"javascript:\" is not allowed")]
    public void Validate_Script_NamesTheForbiddenRule(string declaration, string message)
    {
        AssertRefused($$"""@layer theme { {{Root}} { {{declaration}}; } }""", ThemeCssValidator.ForbiddenRule, message);
    }

    [Theory]
    [InlineData("""html[data-design="sb-acme"] { color: red; }""", "a rule outside @layer")]
    [InlineData("@import \"a.css\";", "@import is not allowed")]
    [InlineData(@"@\69mport ""a.css"";", "@import is not allowed")]
    [InlineData("\uFEFF@import \"a.css\";", "@import is not allowed")]
    [InlineData("@layer other { }", "the layer \"other\" is not one of")]
    [InlineData("@layer { }", "names exactly one layer")]
    [InlineData("@layer ;", "@layer names no layer")]
    [InlineData("@layer theme vc;", "@layer names layers, separated by commas")]
    [InlineData("@layer theme { @page { } }", "@page is not allowed")]
    [InlineData("""@layer vc\.design.app { html[data-design="sb-acme"] { margin: 0; } }""", @"the layer ""vc\.design.app"" is not one of theme, vc.design.app, vc.design.kit, vc.preset")]
    [InlineData("""@layer vc\2e preset { html[data-design="sb-acme"] { margin: 0; } }""", @"the layer ""vc\.preset"" is not one of")]
    [InlineData(@"@layer theme, vc\.preset;", @"the layer ""vc\.preset"" is not one of")]
    public void Validate_Layers_NamesTheLayerRule(string css, string message)
    {
        AssertRefused(css, ThemeCssValidator.LayerRule, message);
    }

    [Theory]
    [InlineData(".vc-button")]
    [InlineData("html")]
    [InlineData("html .vc-button")]
    [InlineData("""html [data-design="sb-acme"]""")]
    [InlineData("""html[data-design="sb-other"]""")]
    [InlineData("""html:not([data-design="sb-acme"])""")]
    [InlineData("""html[data-preset="sb-acme"]""")]
    [InlineData("""html[data-design="sb-acme"], body""")]
    [InlineData("""*|html[data-design="sb-acme"]""")]
    [InlineData("""html|a[data-design="sb-acme"]""")]
    [InlineData("""html/**/ body[data-design="sb-acme"]""")]
    public void Validate_SelectorOutsideTheDesign_NamesTheSelectorRule(string selector)
    {
        AssertRefused($$"""@layer theme { {{selector}} { color: red; } }""", ThemeCssValidator.SelectorRule, "does not start with html[data-design=\"sb-acme\"]");
    }

    [Theory]
    [InlineData("html")]
    [InlineData("""html[data-design="sb-acme"]""")]
    [InlineData("""html[data-preset="sb-other"]""")]
    public void Validate_PresetSelectorOutsideTheDesign_NamesTheSelectorRule(string selector)
    {
        AssertRefused($$"""@layer vc.preset { {{selector}} { color: red; } }""", ThemeCssValidator.SelectorRule, "does not start with html[data-preset=\"sb-acme\"]");
    }

    [Theory]
    [InlineData("@layer theme { ", "a block not closed")]
    [InlineData("}", "a '}' that closes no block")]
    [InlineData("""@layer theme; @charset "utf-8";""", "@charset only as the first thing")]
    [InlineData("""@layer theme { html[data-design="sb-acme"] { .a { color: red; } } }""", "the CSS must be flat")]
    [InlineData("""@layer theme { html[data-design="sb-acme"] { @media print { color: red; } } }""", "@media in declarations")]
    [InlineData("@layer theme { @media { } }", "@media without a condition")]
    [InlineData("@keyframes a { 5px { color: red; } }", "a keyframe is from, to or percentages")]
    [InlineData("@layer theme { color: red; }", "a declaration or a selector outside a rule's block")]
    [InlineData("@layer theme { html[data-design=\"sb-acme\"] { content: \"a\nb\"; } }", "a string not closed on its line")]
    public void Validate_BrokenStructure_NamesTheSyntaxRule(string css, string message)
    {
        AssertRefused(css, ThemeCssValidator.SyntaxRule, message);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("\uFEFF \n")]
    [InlineData("/* no rules */\n")]
    public void Validate_NothingButSpaceOrComments_NamesTheSyntaxRule(string css)
    {
        Assert.Equal(["line 1: syntax: the CSS has no rules"], Validate(css));
    }

    [Fact]
    public void Validate_RulesNestedPastTheLimit_NamesTheSyntaxRule()
    {
        var css = "@layer theme { " + string.Concat(Enumerable.Repeat("@media print { ", ThemeCssValidator.MaxDepth)) +
            new string('}', ThemeCssValidator.MaxDepth + 1);

        AssertRefused(css, ThemeCssValidator.SyntaxRule, "nested more than 16 deep");
    }

    [Fact]
    public void Validate_CssPastTheLimit_NamesTheSizeRule()
    {
        AssertRefused(new string(' ', ThemeDesignFiles.MaxCssSize + 1), ThemeCssValidator.SizeRule, "more than");
    }

    [Fact]
    public void Validate_LoneSurrogate_NamesTheSizeRule()
    {
        Assert.Equal(["line 1: size: the CSS is not UTF-8 text"], Validate("/* \uD800 */"));
    }

    [Fact]
    public void Validate_SeveralLines_NamesEachErrorsLineInOrder()
    {
        const string css = "@import \"a.css\";\r\n/* javascript: */\r\n@layer other { }\r\n\r\n/* behavior: */";

        Assert.Collection(Validate(css),
            x => Assert.StartsWith("line 1: layer: @import is not allowed", x, System.StringComparison.Ordinal),
            x => Assert.Equal("line 2: forbidden: \"javascript:\" is not allowed anywhere in the CSS", x),
            x => Assert.StartsWith("line 3: layer: the layer \"other\" is not one of", x, System.StringComparison.Ordinal),
            x => Assert.Equal("line 5: forbidden: \"behavior:\" is not allowed anywhere in the CSS", x));
    }

    [Theory]
    [InlineData("@import \"a.css\";\n")]
    [InlineData("/* javascript: */\n")]
    public void Validate_MoreErrorsThanTheLimit_CountsTheRest(string line)
    {
        var errors = Validate(string.Concat(Enumerable.Repeat(line, ThemeCssValidator.MaxErrors + 7)));

        Assert.Equal(ThemeCssValidator.MaxErrors + 1, errors.Length);
        Assert.StartsWith("line 50: ", errors[^2], System.StringComparison.Ordinal);
        Assert.Equal("and 7 more", errors[^1]);
    }

    [Fact]
    public void Validate_ImageFunctionClosed_LeavesTheNextValueAlone()
    {
        var css = $$"""@layer theme { {{Root}} { background: image-set("https://cdn.example/assets/a.png" 1x) var(--x); } }""";

        Assert.Empty(Validate(css));
    }

    private static string[] Validate(string css) => [.. new ThemeCssValidator(TestServices.CustomSectionUrlPolicy()).Validate(css, Name)];

    private static void AssertRefused(string css, string rule, string message) =>
        Assert.Contains(Validate(css), x => x.Contains($": {rule}: ", System.StringComparison.Ordinal) && x.Contains(message, System.StringComparison.Ordinal));
}
