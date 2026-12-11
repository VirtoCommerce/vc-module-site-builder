using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using VirtoCommerce.SiteBuilder.Data.Theme;
using VirtoCommerce.SiteBuilder.Data.Validation;
using Xunit;

namespace VirtoCommerce.SiteBuilder.Tests;

public class ThemeStylesTests
{
    private const string File = "config/styles.json";

    private static readonly JObject Catalog = JObject.Parse("""
        {
          "sections": {},
          "paletteTokens": { "light": ["color_body_bg"], "dark": ["color_body_bg", "color_neutral_900"] },
          "styleTokens": {
            "vc_frame_bg_color": { "type": "color", "level": "basic" },
            "vc_base_font_family": { "type": "font", "level": "basic" }, "vc_heading_font_family": { "type": "font", "level": "basic" },
            "vc_heading_font_weight": { "type": "weight", "level": "basic" }, "vc_heading_text_transform": { "type": "text-transform", "level": "basic" },
            "vc_heading_letter_spacing": { "type": "letter-spacing", "level": "advanced" }, "vc_heading_font_style": { "type": "font-style", "level": "advanced" },
            "vc_font_size_lg": { "type": "size", "level": "advanced" }, "vc_radius": { "type": "length", "level": "basic" },
            "vc_frame_max_width": { "type": "width", "level": "basic" }, "vc_future": { "type": "unknown-type", "level": "advanced" }
          }
        }
        """);

    private readonly SiteBuilderContentGuard _guard = new(new SiteBuilderHtmlSanitizer(), () => TestServices.CustomSectionUrlPolicy());

    private IList<string> Guard(string styles, JObject catalog = null) =>
        _guard.GuardThemeFile(File, JToken.Parse(styles), catalog ?? Catalog).Errors;

    private static string Token(string token, string value) => $$"""{ "tokens": { "{{token}}": "{{value}}" } }""";

    [Theory]
    [InlineData("vc_frame_bg_color", "color_body_bg")]
    [InlineData("vc_frame_bg_color", "color_neutral_900")]
    [InlineData("vc_radius", "0")]
    [InlineData("vc_radius", "4px")]
    [InlineData("vc_radius", "0.5rem")]
    [InlineData("vc_radius", "64px")]
    [InlineData("vc_radius", "4rem")]
    [InlineData("vc_heading_font_style", "italic")]
    [InlineData("vc_font_size_lg", "8px")]
    [InlineData("vc_font_size_lg", "1.125rem")]
    [InlineData("vc_font_size_lg", "160px")]
    [InlineData("vc_frame_max_width", "640px")]
    [InlineData("vc_frame_max_width", "2560px")]
    [InlineData("vc_frame_max_width", "87.5rem")]
    [InlineData("vc_heading_font_weight", "700")]
    [InlineData("vc_heading_text_transform", "uppercase")]
    [InlineData("vc_heading_letter_spacing", "-0.2em")]
    [InlineData("vc_heading_letter_spacing", "0.05em")]
    [InlineData("vc_heading_letter_spacing", "0")]
    public void AValueOfTheTokensType_IsAccepted(string token, string value) => Assert.Empty(Guard(Token(token, value)));

    [Theory]
    [InlineData("vc_frame_bg_color", "#ffffff")]
    [InlineData("vc_frame_bg_color", "color_other")]
    [InlineData("vc_radius", "65px")]
    [InlineData("vc_radius", "5rem")]
    [InlineData("vc_radius", "-1px")]
    [InlineData("vc_radius", "4")]
    [InlineData("vc_radius", "0.0")]
    [InlineData("vc_radius", "00")]
    [InlineData("vc_radius", "-0")]
    [InlineData("vc_radius", "4px;color:red")]
    [InlineData("vc_radius", "٤px")]
    [InlineData("vc_radius", "4px\\n")]
    [InlineData("vc_heading_font_style", "oblique")]
    [InlineData("vc_font_size_lg", "0")]
    [InlineData("vc_font_size_lg", "4px")]
    [InlineData("vc_font_size_lg", "11rem")]
    [InlineData("vc_future", "1px")]
    [InlineData("vc_frame_max_width", "0")]
    [InlineData("vc_frame_max_width", "300px")]
    [InlineData("vc_frame_max_width", "39rem")]
    [InlineData("vc_frame_max_width", "3000px")]
    [InlineData("vc_frame_max_width", "100%")]
    [InlineData("vc_heading_font_weight", "450")]
    [InlineData("vc_heading_font_weight", "bold")]
    [InlineData("vc_heading_text_transform", "full-width")]
    [InlineData("vc_heading_letter_spacing", "0.3em")]
    [InlineData("vc_heading_letter_spacing", "2px")]
    [InlineData("vc_heading_letter_spacing", "0.0")]
    public void AValueOfAnotherType_IsRefused(string token, string value)
    {
        var error = Assert.Single(Guard(Token(token, value)));

        Assert.StartsWith($"{File}: '{token}'", error);
    }

    [Fact]
    public void ATokenTheStorefrontLacks_IsRefused() =>
        Assert.Equal([$"{File}: 'vc_other' is not a style token the storefront has"], Guard(Token("vc_other", "4px")));

    [Theory]
    [InlineData("""{ "fonts": [ { "source": "google", "family": "Open Sans", "weights": [400, 700], "italic": true } ], "tokens": { "vc_base_font_family": "Open Sans" } }""")]
    [InlineData("""{ "fonts": [ { "source": "file", "family": "Acme", "files": [ { "url": "https://cdn.example/assets/acme.woff2", "weight": 700, "style": "italic" } ] } ] }""")]
    [InlineData("""{ "fonts": [ { "source": "google", "family": "A" }, { "source": "google", "family": "Noto Sans 2" } ] }""")]
    [InlineData("""{ "shadow": "none" }""")]
    [InlineData("""{ "shadow": "strong" }""")]
    [InlineData("{}")]
    [InlineData("null")]
    public void AValidFile_HasNoErrors(string styles) => Assert.Empty(Guard(styles));

    [Theory]
    [InlineData("[]", "not an object")]
    [InlineData("\"text\"", "not an object")]
    [InlineData("""{ "css": "body{}" }""", "'css' is not a part of the styles")]
    [InlineData("""{ "shadow": "huge" }""", "'shadow' must be none or strong")]
    [InlineData("""{ "tokens": [] }""", "'tokens' is not an object")]
    [InlineData("""{ "fonts": {} }""", "'fonts' is not a list")]
    [InlineData("""{ "tokens": { "vc_base_font_family": "Roboto" } }""", "'vc_base_font_family' names the font 'Roboto', which 'fonts' does not have")]
    [InlineData("""{ "fonts": [ { "source": "google", "family": "Robo\"to" } ] }""", "a font's family")]
    [InlineData("""{ "fonts": [ { "source": "google", "family": "Roboto " } ] }""", "a font's family")]
    [InlineData("""{ "fonts": [ { "source": "google", "family": " Roboto" } ] }""", "a font's family")]
    [InlineData("""{ "fonts": [ { "source": "google", "family": "Roboto", "weights": [450] } ] }""", "weights of 'Roboto'")]
    [InlineData("""{ "fonts": [ { "source": "google", "family": "Roboto", "weights": [400, 700, 400] } ] }""", "weights of 'Roboto' must be a list of 100 to 900, by 100, each once")]
    [InlineData("""{ "fonts": [ { "source": "google", "family": "Roboto", "url": "https://x.example/a.css" } ] }""", "'url' does not apply to the font 'Roboto'")]
    [InlineData("""{ "fonts": [ { "source": "css", "family": "Roboto" } ] }""", "'source' of 'Roboto' must be google or file")]
    [InlineData("""{ "fonts": [ { "source": "file", "family": "Acme", "files": [] } ] }""", "'Acme' needs 1 to 8 files")]
    [InlineData("""{ "fonts": [ { "source": "file", "family": "Acme", "files": [ { "url": "https://x.example/acme.woff2" } ] } ] }""", "'https://x.example/acme.woff2' is not a font file of the asset library")]
    [InlineData("""{ "fonts": [ { "source": "file", "family": "Acme", "files": [ { "url": "https://cdn.example/assets/acme.svg" } ] } ] }""", "'https://cdn.example/assets/acme.svg' is not a font file of the asset library")]
    [InlineData("""{ "fonts": [ { "source": "google", "family": "A" }, { "source": "google", "family": "A" } ] }""", "the font 'A' is listed twice")]
    public void AnInvalidFile_IsRefused_WithTheReason(string styles, string reason) =>
        Assert.Contains(Guard(styles), x => x.StartsWith($"{File}: ", System.StringComparison.Ordinal) && x.Contains(reason, System.StringComparison.Ordinal));

    [Fact]
    public void AColorToken_WithoutTheStorefrontsTokens_IsCheckedByItsShape() =>
        Assert.Empty(Guard(Token("vc_frame_bg_color", "color_body_bg"), new JObject()));

    [Fact]
    public void AWeightTooLargeForANumber_IsRefused_NotThrown() =>
        Assert.NotEmpty(Guard("""{ "fonts": [ { "source": "google", "family": "Roboto", "weights": [99999999999999999999] } ] }"""));

    [Fact]
    public void MoreThanFourFonts_AreRefused()
    {
        var fonts = new JArray(Enumerable.Range(1, 5).Select(x => new JObject { ["source"] = "google", ["family"] = $"Font {x}" }));

        Assert.Contains($"{File}: at most 4 fonts", Guard(new JObject { ["fonts"] = fonts }.ToString()));
    }

    [Fact]
    public void WithoutTheStorefrontsTokens_OnlyTheShapeIsChecked()
    {
        var catalog = JObject.Parse("""{ "sections": {} }""");

        Assert.Empty(Guard(Token("vc_radius", "65px"), catalog));
        Assert.Single(Guard(Token("vc_radius", "4px;}"), catalog));
        Assert.Single(Guard(Token("Bad Name", "4px"), catalog));
    }

    [Fact]
    public void WithoutAnAssetLibrary_AFontFileIsRefused()
    {
        var guard = new SiteBuilderContentGuard();
        var styles = JObject.Parse("""{ "fonts": [ { "source": "file", "family": "Acme", "files": [ { "url": "https://cdn.example/assets/acme.woff2" } ] } ] }""");

        Assert.Single(guard.GuardThemeFile(File, styles, Catalog).Errors);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("[]")]
    [InlineData("""{ "fonts": [], "tokens": {} }""")]
    [InlineData("""{ "fonts": [42, "Inter"] }""")]
    [InlineData("""{ "css": "body{}", "tokens": { "vc_radius": 4 }, "shadow": true }""")]
    [InlineData("""{ "fonts": [ { "family": "Inter" } ], "tokens": { "vc_radius": "4px;}" }, "shadow": "huge" }""")]
    public void AFileThatSetsNothing_GivesTheSnapshotNoStyles(string styles) => Assert.Null(ThemeStyles.Read(JToken.Parse(styles)));

    [Fact]
    public void TheSnapshot_GetsTheFontsTokensAndShadowOfTheRightShape_NotTheirRanges()
    {
        var styles = JToken.Parse("""
            {
              "fonts": [
                { "source": "google", "family": "Roboto", "weights": [400, 400] },
                { "source": "google", "family": "Bad;Family" },
                { "source": "css", "family": "Inter" },
                42,
                "Inter"
              ],
              "tokens": { "vc_radius": "99px", "vc_gap": "4px;}", "Bad Name": "4px", "vc_number": 4, "vc_object": { "a": "b" } },
              "shadow": "strong",
              "css": "body{}"
            }
            """);

        var expected = JObject.Parse("""
            {
              "fonts": [ { "source": "google", "family": "Roboto", "weights": [400, 400] } ],
              "tokens": { "vc_radius": "99px" },
              "shadow": "strong"
            }
            """);

        Assert.True(JToken.DeepEquals(expected, ThemeStyles.Read(styles)));
    }
}
