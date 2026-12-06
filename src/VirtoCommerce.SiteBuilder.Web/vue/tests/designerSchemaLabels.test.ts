import assert from "node:assert/strict";
import test from "node:test";
import { localizedSchemas } from "../src/modules/designer/schemaLabels";
import type { ItemSchema } from "../src/modules/designer/types";

const texts = (en: string, de: string, ja?: string) => ({ "en-US": en, "de-DE": de, ...(ja ? { "ja-JP": ja } : {}) }) as unknown as string;

test("a custom type's name by language is shown in the designer's language, else English, else the store's default, else its first", () => {
  const name = { "en-US": "Hero", "de-DE": "Held" } as unknown as string;
  const sections: Record<string, ItemSchema> = { text: { name: "Text" }, "custom-hero": { name, custom: true }, "custom-plain": { custom: true } };
  assert.deepEqual(localizedSchemas({ sections }, "de", "en-US").sections, { text: { name: "Text" }, "custom-hero": { name: "Held", custom: true }, "custom-plain": { custom: true } });
  assert.equal(localizedSchemas({ sections }, "fr", "de-DE").sections["custom-hero"].name, "Hero");
  const noEnglish = { "de-DE": "Held", "fr-FR": "Héros" } as unknown as string;
  assert.equal(localizedSchemas({ sections: { hero: { name: noEnglish } } }, "ja", "fr-FR").sections.hero.name, "Héros");
  assert.equal(localizedSchemas({ sections: { hero: { name: noEnglish } } }, "ja", "").sections.hero.name, "Held");
  assert.equal(localizedSchemas({ sections: { odd: { name: { title: "Hero" } as unknown as string } } }, "en", "en-US").sections.odd.name, undefined);
});

test("the storefront's built-in texts by language, a field's label, hint, tab and title and an option's label, are shown in the designer's language", () => {
  const catalog = {
    hash: "h",
    sections: {
      banner: {
        name: texts("Banner", "Banner-Bereich", "バナー"),
        settings: [
          { id: "title", type: "string", label: texts("Title", "Titel"), tab: texts("Content", "Inhalt"), info: texts("Hint", "Hinweis"), default: "Title" },
          { id: "align", type: "select", label: "Align", options: [{ label: texts("Left", "Links"), value: "left" }] },
          { id: "seo", type: "object", title: texts("SEO", "SEO-Daten"), element: [{ id: "alt", type: "string", placeholder: texts("Text", "Text DE") }] },
        ],
      },
    },
    blocks: { image: { name: texts("Image", "Bild"), settings: [{ id: "src", type: "image", label: texts("Image", "Bild") }] } },
    shared: {},
    objects: {},
    templates: { product: { name: texts("Product", "Produkt") } },
  };

  const de = localizedSchemas(catalog, "de-DE", "en-US");
  assert.equal(de.hash, "h");
  assert.deepEqual(de.sections.banner, {
    name: "Banner-Bereich",
    settings: [
      { id: "title", type: "string", label: "Titel", tab: "Inhalt", info: "Hinweis", default: "Title" },
      { id: "align", type: "select", label: "Align", options: [{ label: "Links", value: "left" }] },
      { id: "seo", type: "object", title: "SEO-Daten", element: [{ id: "alt", type: "string", placeholder: "Text DE" }] },
    ],
  });
  assert.equal(de.blocks.image.settings?.[0].label, "Bild");
  assert.equal(de.templates.product.name, "Produkt");
  // the catalog is uploaded as the storefront sent it
  assert.deepEqual(catalog.sections.banner.settings[0].label, texts("Title", "Titel"));
});

test("a built-in text the designer's language has none for is shown in English, not in the store's default language", () => {
  const sections = { banner: { name: texts("Banner", "Banner-Bereich", "バナー"), settings: [{ id: "title", type: "string", label: texts("Title", "Titel") }] } };
  const ja = localizedSchemas({ sections }, "ja", "de-DE");
  assert.equal(ja.sections.banner.name, "バナー");
  assert.equal(ja.sections.banner.settings[0].label, "Title");
});

test("a type's default and preview values by language stay as the theme holds them", () => {
  const value = { "en-US": "Welcome", "de-DE": "Willkommen" };
  const hero = { default: { title: value }, preview: { title: value }, settings: [{ id: "title", type: "string", label: "Title" }] };
  const { sections } = localizedSchemas({ sections: { hero } }, "de", "en-US");
  assert.deepEqual(sections.hero.default, { title: value });
  assert.deepEqual(sections.hero.preview, { title: value });
});
