using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using VirtoCommerce.SiteBuilder.Data.Theme;
using Xunit;
using static VirtoCommerce.SiteBuilder.Tests.ThemeSources;

namespace VirtoCommerce.SiteBuilder.Tests;

public class ThemeValidatorTests
{
    private readonly ThemeValidator _validator = new ThemeValidator();

    [Fact]
    public void Validate_TypeMissingFromCatalog_ReturnsErrors()
    {
        var catalog = JObject.Parse("""{ "sections": { "banner": {} }, "blocks": {}, "shared": {} }""");
        var source = Source(
            templates: new()
            {
                ["page"] = JObject.Parse("""{ "settings": {}, "content": [ { "id": "a", "type": "banner" }, { "id": "p", "type": "page-content" } ] }"""),
                ["product.big"] = JObject.Parse("""{ "settings": {}, "content": [ { "id": "b", "type": "carousel" }, { "type": "banner" } ] }"""),
            },
            header: JObject.Parse("""{ "content": [ { "id": "h", "type": "banner", "blocks": [ { "id": "x", "type": "nope" } ] } ] }"""));

        var errors = _validator.Validate(source, catalog);

        Assert.Equal(
            [
                "templates/product.big.json: 'b' has a type the storefront does not have, 'carousel'",
                "templates/product.big.json: an item without an id or a type",
                "sections/header-group.json: 'x' has a type the storefront does not have, 'nope'",
            ],
            errors);
        Assert.Single(_validator.Validate(source, null));
    }

    [Fact]
    public void Validate_ItemTheLiveFileHolds_IsAccepted()
    {
        // A plugin's types leave the catalog when the plugin is off, and its sections stay in the theme until it is back.
        var catalog = JObject.Parse("""{ "sections": { "banner": {}, "site-header": {} }, "blocks": {}, "shared": {} }""");
        var template = JObject.Parse("""
            { "settings": {}, "content": [
              { "id": "a", "type": "banner" },
              { "id": "p", "type": "sample-plugin-promo", "title": "Sale", "blocks": [ { "id": "b", "type": "banner" } ] } ] }
            """);
        var header = JObject.Parse("""{ "content": [ { "id": "h", "type": "site-header", "sticky": true, "blocks": [ { "id": "x", "type": "sample-plugin-badge" } ] } ] }""");
        var source = Source(templates: new() { ["product"] = template }, header: header);
        source.Live = Source(
            templates: new() { ["product"] = JObject.Parse("""{ "settings": {}, "content": [ { "id": "p", "type": "sample-plugin-promo", "title": "Sale" } ] }""") },
            header: JObject.Parse("""{ "content": [ { "id": "h", "type": "site-header", "blocks": [ { "id": "x", "type": "sample-plugin-badge" } ] } ] }"""));

        Assert.Empty(_validator.Validate(source, catalog));
    }

    [Fact]
    public void Validate_ItemTheLiveFileHoldsMovedWithinTheFile_IsAccepted()
    {
        var catalog = JObject.Parse("""{ "sections": { "site-header": {} }, "blocks": {}, "shared": {} }""");
        var source = Source(header: JObject.Parse("""
            { "content": [
              { "id": "p", "type": "sample-plugin-bar" },
              { "id": "h1", "type": "site-header", "blocks": [] },
              { "id": "h2", "type": "site-header", "blocks": [ { "id": "x", "type": "sample-plugin-badge" } ] } ] }
            """));
        source.Live = Source(header: JObject.Parse("""
            { "content": [
              { "id": "h1", "type": "site-header", "blocks": [ { "id": "x", "type": "sample-plugin-badge" } ] },
              { "id": "h2", "type": "site-header" },
              { "id": "p", "type": "sample-plugin-bar" } ] }
            """));

        Assert.Empty(_validator.Validate(source, catalog));
    }

    [Fact]
    public void Validate_NewItemOfATypeTheLiveFileHolds_IsRefused()
    {
        var catalog = JObject.Parse("""{ "sections": { "banner": {} }, "blocks": {}, "shared": {} }""");
        var source = Source(templates: new()
        {
            ["product"] = JObject.Parse("""{ "settings": {}, "content": [ { "id": "p", "type": "sample-plugin-promo" }, { "id": "p2", "type": "sample-plugin-promo" } ] }"""),
        });
        source.Live = Source(templates: new() { ["product"] = JObject.Parse("""{ "settings": {}, "content": [ { "id": "p", "type": "sample-plugin-promo" } ] }""") });

        Assert.Equal(["templates/product.json: 'p2' has a type the storefront does not have, 'sample-plugin-promo'"], _validator.Validate(source, catalog));
    }

    [Fact]
    public void Validate_ItemTheLiveFileHoldsWithASettingChanged_IsRefused()
    {
        var catalog = JObject.Parse("""{ "sections": { "banner": {} }, "blocks": {}, "shared": {} }""");
        var source = Source(templates: new()
        {
            ["product"] = JObject.Parse("""{ "settings": {}, "content": [ { "id": "p", "type": "sample-plugin-promo", "text": "<img src=x onerror=alert(1)>" } ] }"""),
        });
        source.Live = Source(templates: new()
        {
            ["product"] = JObject.Parse("""{ "settings": {}, "content": [ { "id": "p", "type": "sample-plugin-promo", "text": "Sale" } ] }"""),
        });

        Assert.Equal(["templates/product.json: 'p' has a type the storefront does not have, 'sample-plugin-promo'"], _validator.Validate(source, catalog));
    }

    [Theory]
    [InlineData("""{ "id": "p", "type": "sample-plugin-promo", "tags": [ "a", "b" ] }""")]
    [InlineData("""{ "id": "p", "type": "sample-plugin-promo", "title": "Sale", "tags": [ "a" ] }""")]
    [InlineData("""{ "id": "p", "type": "sample-plugin-promo", "title": "Sale", "tags": [ "a", "b", "c" ] }""")]
    public void Validate_ItemTheLiveFileHoldsWithASettingOrAListEntryRemovedOrAdded_IsRefused(string item)
    {
        var catalog = JObject.Parse("""{ "sections": { "banner": {} }, "blocks": {}, "shared": {} }""");
        var source = Source(templates: new() { ["product"] = JObject.Parse($$"""{ "settings": {}, "content": [ {{item}} ] }""") });
        source.Live = Source(templates: new()
        {
            ["product"] = JObject.Parse("""{ "settings": {}, "content": [ { "id": "p", "type": "sample-plugin-promo", "title": "Sale", "tags": [ "a", "b" ] } ] }"""),
        });

        Assert.Equal(["templates/product.json: 'p' has a type the storefront does not have, 'sample-plugin-promo'"], _validator.Validate(source, catalog));
    }

    [Fact]
    public void Validate_ItemTheLiveFileHoldsPlacedTwice_IsRefusedTheSecondTime()
    {
        var catalog = JObject.Parse("""{ "sections": { "site-header": {} }, "blocks": {}, "shared": {} }""");
        var source = Source(
            templates: new()
            {
                ["product"] = JObject.Parse("""{ "settings": {}, "content": [ { "id": "p", "type": "sample-plugin-promo" }, { "id": "p", "type": "sample-plugin-promo" } ] }"""),
            },
            header: JObject.Parse("""
                { "content": [
                  { "id": "h1", "type": "site-header", "blocks": [ { "id": "x", "type": "sample-plugin-badge" } ] },
                  { "id": "h2", "type": "site-header", "blocks": [ { "id": "x", "type": "sample-plugin-badge" } ] } ] }
                """));
        source.Live = Source(
            templates: new() { ["product"] = JObject.Parse("""{ "settings": {}, "content": [ { "id": "p", "type": "sample-plugin-promo" } ] }""") },
            header: JObject.Parse("""{ "content": [ { "id": "h1", "type": "site-header", "blocks": [ { "id": "x", "type": "sample-plugin-badge" } ] } ] }"""));

        Assert.Equal(
            [
                "templates/product.json: 'p' has a type the storefront does not have, 'sample-plugin-promo'",
                "sections/header-group.json: 'x' has a type the storefront does not have, 'sample-plugin-badge'",
            ],
            _validator.Validate(source, catalog));
    }

    [Fact]
    public void Validate_BlockTheLiveFileHoldsInsideABlock_IsAccepted()
    {
        var catalog = JObject.Parse("""{ "sections": { "site-header": {} }, "blocks": { "banner": {} }, "shared": {} }""");
        const string header = """{ "content": [ { "id": "h", "type": "site-header", "blocks": [ { "id": "b", "type": "banner", "blocks": [ { "id": "x", "type": "sample-plugin-badge" } ] } ] } ] }""";
        var source = Source(header: JObject.Parse(header));
        source.Live = Source(header: JObject.Parse(header));

        Assert.Empty(_validator.Validate(source, catalog));
    }

    [Fact]
    public void Validate_ItemTheLiveFileHoldsMovedToAnotherFile_IsRefused()
    {
        var catalog = JObject.Parse("""{ "sections": {}, "blocks": {}, "shared": {} }""");
        var source = Source(header: JObject.Parse("""{ "content": [] }"""), footer: JObject.Parse("""{ "content": [ { "id": "p", "type": "sample-plugin-bar" } ] }"""));
        source.Live = Source(header: JObject.Parse("""{ "content": [ { "id": "p", "type": "sample-plugin-bar" } ] }"""));

        Assert.Equal(["sections/footer-group.json: 'p' has a type the storefront does not have, 'sample-plugin-bar'"], _validator.Validate(source, catalog));
    }

    [Fact]
    public void Validate_ItemTheLiveFileHoldsWithItsNumberWrittenWithoutAFraction_IsAccepted()
    {
        var catalog = JObject.Parse("""{ "sections": { "banner": {} }, "blocks": {}, "shared": {} }""");
        var source = Source(templates: new()
        {
            ["product"] = JObject.Parse("""{ "settings": {}, "content": [ { "id": "p", "type": "sample-plugin-promo", "columns": 3, "ratio": [ 1, 1.5 ] } ] }"""),
        });
        source.Live = Source(templates: new()
        {
            ["product"] = ThemeJson.Parse("""{ "settings": {}, "content": [ { "id": "p", "type": "sample-plugin-promo", "columns": 3.0, "ratio": [ 1.0, 1.5 ] } ] }"""),
        });

        Assert.Empty(_validator.Validate(source, catalog));
    }

    [Theory]
    [InlineData("3.5")]
    [InlineData("\"3\"")]
    public void Validate_ItemTheLiveFileHoldsWithAnotherNumber_IsRefused(string liveColumns)
    {
        var catalog = JObject.Parse("""{ "sections": { "banner": {} }, "blocks": {}, "shared": {} }""");
        var source = Source(templates: new()
        {
            ["product"] = JObject.Parse("""{ "settings": {}, "content": [ { "id": "p", "type": "sample-plugin-promo", "columns": 3 } ] }"""),
        });
        source.Live = Source(templates: new()
        {
            ["product"] = ThemeJson.Parse($$"""{ "settings": {}, "content": [ { "id": "p", "type": "sample-plugin-promo", "columns": {{liveColumns}} } ] }"""),
        });

        Assert.Equal(["templates/product.json: 'p' has a type the storefront does not have, 'sample-plugin-promo'"], _validator.Validate(source, catalog));
    }

    [Fact]
    public void Validate_SectionTheLiveFileHoldsAsABlock_IsRefused()
    {
        var catalog = JObject.Parse("""{ "sections": { "site-header": {} }, "blocks": {}, "shared": {} }""");
        var source = Source(header: JObject.Parse("""{ "content": [ { "id": "h", "type": "site-header" }, { "id": "x", "type": "sample-plugin-badge" } ] }"""));
        source.Live = Source(header: JObject.Parse("""{ "content": [ { "id": "h", "type": "site-header", "blocks": [ { "id": "x", "type": "sample-plugin-badge" } ] } ] }"""));

        Assert.Equal(["sections/header-group.json: 'x' has a type the storefront does not have, 'sample-plugin-badge'"], _validator.Validate(source, catalog));
    }

    [Fact]
    public void Validate_TypeTheChangeBringsIn_IsRefused()
    {
        var catalog = JObject.Parse("""{ "sections": { "banner": {} }, "blocks": {}, "shared": {} }""");
        var source = Source(
            templates: new()
            {
                ["product"] = JObject.Parse("""{ "settings": {}, "content": [ { "id": "p", "type": "sample-plugin-promo" }, { "id": "t", "type": "sample-plugin-promp" } ] }"""),
                ["page"] = JObject.Parse("""{ "settings": {}, "content": [ { "id": "q", "type": "sample-plugin-promo" } ] }"""),
            });
        source.Live = Source(templates: new() { ["product"] = JObject.Parse("""{ "settings": {}, "content": [ { "id": "p", "type": "sample-plugin-promo" } ] }""") });

        Assert.Equal(
            [
                "templates/product.json: 't' has a type the storefront does not have, 'sample-plugin-promp'",
                "templates/page.json: 'q' has a type the storefront does not have, 'sample-plugin-promo'",
            ],
            _validator.Validate(source, catalog));
    }

    [Fact]
    public void Validate_CustomTypeTheLiveFileHolds_IsStillRefused()
    {
        var catalog = JObject.Parse("""{ "sections": { "banner": {} }, "blocks": {}, "shared": {} }""");
        var template = JObject.Parse("""{ "settings": {}, "content": [ { "id": "s1", "type": "custom-old" } ] }""");
        var source = Source(templates: new() { ["product"] = template });
        source.Live = Source(templates: new() { ["product"] = template.DeepClone() });

        Assert.Equal(["templates/product.json: 's1' has a type the storefront does not have, 'custom-old'"], _validator.Validate(source, catalog));
    }

    [Fact]
    public void Validate_KnownTypeTheLiveFileHolds_IsCheckedAgainstTheCatalog()
    {
        var header = JObject.Parse("""{ "content": [ { "id": "h", "type": "site-header", "blocks": [ { "id": "b", "type": "banner", "size": "xl" } ] } ] }""");
        var source = Source(header: header);
        source.Live = Source(header: header.DeepClone());

        Assert.Equal(
            ["sections/header-group.json: 'b' has a value in 'size' the storefront does not have, 'xl'"],
            _validator.Validate(source, CatalogWithBlockAsSection));
    }

    [Fact]
    public void Validate_ValuesOfClosedSets_ReturnsAnErrorForEachValueTheCatalogLacks()
    {
        var catalog = JObject.Parse("""
            {
              "sections": {
                "banner": {
                  "settings": [
                    { "id": "tone", "type": "color-token" },
                    { "id": "size", "type": "select", "options": [ { "value": "s" }, { "value": 2 } ] },
                    { "id": "sizes", "type": "select", "multiple": true, "options": [ { "value": "s" }, { "value": "m" } ] },
                    { "id": "level", "type": "select", "required": true, "options": [ { "value": "h2" } ] },
                    { "id": "remote", "type": "select", "request": { "url": "/x" } },
                    { "id": "items", "type": "list", "element": [ { "id": "size", "type": "select", "options": [ { "value": "s" } ] } ] }
                  ]
                }
              },
              "shared": { "_sections": { "settings": [ { "id": "background", "type": "color-token" } ] } },
              "paletteTokens": { "light": [ "color_primary_500" ], "dark": [ "color_dark_only" ] }
            }
            """);
        var header = JObject.Parse("""
            { "content": [
              { "id": "ok", "type": "banner", "tone": "color_dark_only", "size": 2, "sizes": [ "s", "m" ], "level": "h2", "remote": "anything", "items": [ { "size": "s" } ], "background": "" },
              { "id": "bad", "type": "banner", "tone": "#ff0000", "size": "2", "sizes": [ "s", "xl" ], "remote": "anything", "items": [ { "size": "s" }, { "size": { "a": 1 } } ], "background": [ "x" ] }
            ] }
            """);

        var errors = _validator.Validate(Source(header: header), catalog);

        Assert.Equal(
            [
                "sections/header-group.json: 'bad' has a value in 'tone' the storefront does not have, '#ff0000'",
                "sections/header-group.json: 'bad' has a value in 'size' the storefront does not have, '2'",
                "sections/header-group.json: 'bad' has a value in 'sizes' the storefront does not have, 'xl'",
                "sections/header-group.json: 'bad' has no value in 'level', which the storefront requires",
                "sections/header-group.json: 'bad' has a value in 'items[1].size' the storefront does not have, an object",
                "sections/header-group.json: 'bad' has a value in 'background' the storefront does not have, a list",
            ],
            errors);
        Assert.Empty(_validator.Validate(Source(header: header), null));
    }

    [Fact]
    public void Validate_CatalogWithoutPaletteTokens_DoesNotCheckColorTokens()
    {
        var catalog = JObject.Parse("""{ "sections": { "banner": { "settings": [ { "id": "tone", "type": "color-token", "required": true, "default": "color_primary_500" } ] } } }""");
        var header = JObject.Parse("""{ "content": [ { "id": "a", "type": "banner", "tone": "#ff0000" }, { "id": "b", "type": "banner" } ] }""");

        Assert.Empty(_validator.Validate(Source(header: header), catalog));
    }

    [Fact]
    public void Validate_NonTextIdOrType_ReturnsErrors()
    {
        var source = Source(header: JObject.Parse("""{ "content": [ { "id": {}, "type": "banner" }, { "id": "b", "type": ["banner"] } ] }"""));

        Assert.Equal(
            ["sections/header-group.json: an item without an id or a type", "sections/header-group.json: an item without an id or a type"],
            _validator.Validate(source, JObject.Parse("""{ "sections": { "banner": {} } }""")));
    }

    [Fact]
    public void Validate_BlocksNotAList_ReturnsError()
    {
        var source = Source(header: JObject.Parse("""{ "content": [ { "id": "h", "type": "banner", "blocks": { "id": "x", "type": "nope" } } ] }"""));

        Assert.Equal(["sections/header-group.json: 'h' has blocks that are not a list"], _validator.Validate(source, null));
    }

    [Fact]
    public void Validate_SharedComponentInThemeFile_ReturnsErrors()
    {
        // A snapshot is read as it is, so the placement would reach the storefront unresolved.
        var catalog = JObject.Parse("""{ "sections": { "product-info": {} } }""");

        Assert.Equal(
        [
            "templates/product.json: 'ref1' places a shared component, which only a page can hold",
            "sections/footer-group.json: 'ref1' places a shared component, which only a page can hold",
        ], _validator.Validate(WithSharedComponent(), catalog));
    }

    [Fact]
    public void Validate_CustomSectionInAHeaderOrFooterGroup_ReturnsErrors_ButNotOnAFirstPublicationWithoutCatalog()
    {
        // The storefront renders only a group's own sections, so the custom one would not show.
        var catalog = JObject.Parse("""{ "sections": { "site-header": {}, "product-info": {} } }""");
        var source = Source(
            templates: new() { ["product"] = JObject.Parse("""{ "content": [ { "id": "s0", "type": "product-info" }, { "id": "s1", "type": "custom-hero" } ] }""") },
            header: JObject.Parse("""{ "content": [ { "id": "h", "type": "site-header" }, { "id": "promo", "type": "custom-hero" } ] }"""),
            footer: JObject.Parse("""{ "content": [ { "id": "news", "type": "custom-hero" } ] }"""));
        source.CustomSections["custom-hero"] = JObject.Parse("""
            { "format": 1, "name": "Hero", "schema": { "settings": [] }, "template": "<section></section>", "css": "" }
            """);
        string[] errors =
        [
            "sections/header-group.json: 'promo' places a custom section, which only a page or a template can hold",
            "sections/footer-group.json: 'news' places a custom section, which only a page or a template can hold",
        ];

        Assert.Equal(errors, _validator.Validate(source, catalog));
        Assert.Empty(_validator.Validate(source, null));
    }

    [Fact]
    public void Validate_CustomSectionAsABlockInAHeaderOrFooterGroup_ReturnsErrors_ButNotOnAFirstPublicationWithoutCatalog()
    {
        var catalog = JObject.Parse("""{ "sections": { "site-header": {}, "site-footer": {} }, "blocks": { "column": {} } }""");
        var source = Source(
            header: JObject.Parse("""{ "content": [ { "id": "h", "type": "site-header", "blocks": [ { "id": "promo", "type": "custom-hero" } ] } ] }"""),
            footer: JObject.Parse("""
                { "content": [ { "id": "f", "type": "site-footer", "blocks": [ { "id": "c", "type": "column", "blocks": [ { "id": "news", "type": "custom-news" } ] } ] } ] }
                """));
        source.CustomSections["custom-hero"] = JObject.Parse("""
            { "format": 1, "name": "Hero", "schema": { "settings": [] }, "template": "<section></section>", "css": "" }
            """);
        source.CustomSections["custom-news"] = source.CustomSections["custom-hero"];
        string[] errors =
        [
            "sections/header-group.json: 'promo' places a custom section, which only a page or a template can hold",
            "sections/footer-group.json: 'news' places a custom section, which only a page or a template can hold",
        ];

        Assert.Equal(errors, _validator.Validate(source, catalog));
        Assert.Empty(_validator.Validate(source, null));
    }

    [Fact]
    public void Validate_BlockOfTheCatalogNamedLikeACustomType_IsAccepted()
    {
        var catalog = JObject.Parse("""{ "sections": { "site-footer": {} }, "blocks": { "custom-links": {} } }""");
        var source = Source(footer: JObject.Parse("""{ "content": [ { "id": "f", "type": "site-footer", "blocks": [ { "id": "b1", "type": "custom-links" } ] } ] }"""));

        Assert.Empty(_validator.Validate(source, catalog));

        source.CustomSections["custom-links"] = JObject.Parse("""
            { "format": 1, "name": "Links", "schema": { "settings": [] }, "template": "<section></section>", "css": "" }
            """);

        Assert.Empty(_validator.Validate(source, catalog));
    }

    [Fact]
    public void Validate_BlockWithItsSchemaInSections_IsAccepted()
    {
        var header = JObject.Parse("""{ "content": [ { "id": "h", "type": "site-header", "blocks": [ { "id": "b", "type": "banner", "size": "s" } ] } ] }""");

        Assert.Empty(_validator.Validate(Source(header: header), CatalogWithBlockAsSection));
    }

    [Fact]
    public void Validate_BlockWithItsSchemaInSections_ChecksItsValues()
    {
        var header = JObject.Parse("""{ "content": [ { "id": "h", "type": "site-header", "blocks": [ { "id": "b", "type": "banner", "size": "xl" } ] } ] }""");

        Assert.Equal(
            ["sections/header-group.json: 'b' has a value in 'size' the storefront does not have, 'xl'"],
            _validator.Validate(Source(header: header), CatalogWithBlockAsSection));
    }

    [Fact]
    public void Validate_SharedComponentWithoutCatalog_ReturnsNoErrors()
    {
        // Live files may predate the check.
        Assert.Empty(_validator.Validate(WithSharedComponent(), null));
    }
}
