import assert from "node:assert/strict";
import test from "node:test";
import { plainText, propertyChange, propertyValue, sectionChanges, settingChange, shownValue, type ItemSchemas, type ValueWords } from "../src/modules/designer/conflictValues";
import type { Field, Item } from "../src/modules/designer/types";

const WORDS: ValueWords = {
  empty: "(empty)",
  on: "On",
  off: "Off",
  items: (count) => `Items: ${count}`,
  visibility: "Visibility",
  hidden: "Hidden",
  shown: "Shown",
  absent: "Not on the page",
  present: "On the page",
};

const FIELDS: Record<string, Field[]> = {
  hero: [
    { id: "title", type: "string", label: "Heading" },
    { id: "text", type: "text", label: "Text" },
    { id: "align", type: "select", label: "Alignment", options: [{ value: "left", label: "Left" }, { value: "center", label: "Centered" }] },
  ],
  card: [{ id: "label", type: "string", label: "Label" }],
};

const SCHEMAS: ItemSchemas = {
  fields: (item) => FIELDS[item.type] ?? [],
  title: (item) => (typeof item.label === "string" ? item.label : item.type),
};

const hero = (values: Partial<Item>): Item => ({ id: "hero1", type: "hero", ...values });

test("a section changed on both sides shows each changed setting with its label and both values, and nothing it did not change", () => {
  const mine = hero({ title: "Spring tool week", text: { markdown: "Save **10%**", html: "<p>Save <strong>10%</strong></p>" }, align: "left" });
  const theirs = hero({ title: "Spring order week", text: { markdown: "Save **10%**", html: "<p>Save <strong>10%</strong></p>" }, align: "center" });

  assert.deepEqual(sectionChanges(mine, theirs, SCHEMAS, WORDS), [
    { label: "Heading", mine: "Spring tool week", theirs: "Spring order week" },
    { label: "Alignment", mine: "Left", theirs: "Centered" },
  ]);
});

test("rich text is shown without its markup, and a value only one side has shows as empty on the other", () => {
  const mine = hero({ text: { markdown: "Free **delivery**", html: "<p>Free <strong>delivery</strong></p>" } });
  const theirs = hero({ title: "New", text: "<p>Free delivery &amp; returns</p>" });

  assert.deepEqual(sectionChanges(mine, theirs, SCHEMAS, WORDS), [
    { label: "Heading", mine: "(empty)", theirs: "New" },
    { label: "Text", mine: "Free delivery", theirs: "Free delivery & returns" },
  ]);
});

test("blocks are compared one by one under their own title, a block one side lacks is named, and visibility counts as a change", () => {
  const mine = hero({ hidden: true, blocks: [{ id: "b1", type: "card", label: "Delivery" }, { id: "b2", type: "card", label: "Returns" }] });
  const theirs = hero({ blocks: [{ id: "b1", type: "card", label: "Free delivery" }, { id: "b3", type: "card", label: "Support" }] });

  assert.deepEqual(sectionChanges(mine, theirs, SCHEMAS, WORDS), [
    { label: "Visibility", mine: "Hidden", theirs: "Shown" },
    { label: "Free delivery › Label", mine: "Delivery", theirs: "Free delivery" },
    { label: "Support", mine: "Not on the page", theirs: "On the page" },
    { label: "Returns", mine: "On the page", theirs: "Not on the page" },
  ]);
});

test("a value without a field in the schema is still shown, by its humanized key", () => {
  assert.deepEqual(sectionChanges(hero({ background_color: "#fff" }), hero({ background_color: "#000" }), SCHEMAS, WORDS), [
    { label: "Background color", mine: "#fff", theirs: "#000" },
  ]);
});

test("a section added or removed by one side shows no values: the row already says so", () => {
  assert.deepEqual(sectionChanges(undefined, hero({ title: "x" }), SCHEMAS, WORDS), []);
  assert.deepEqual(sectionChanges(hero({ title: "x" }), undefined, SCHEMAS, WORDS), []);
});

test("values are cut short, lists of objects are counted, and empty values on both sides are the same", () => {
  const long = "word ".repeat(40);
  assert.ok(shownValue(long, undefined, WORDS).length <= 80);
  assert.ok(shownValue(long, undefined, WORDS).endsWith("…"));
  assert.equal(shownValue([{ a: 1 }, { a: 2 }], undefined, WORDS), "Items: 2");
  assert.equal(shownValue(true, undefined, WORDS), "On");
  assert.equal(shownValue({ "en-US": "Hello", "de-DE": "Hallo" }, undefined, WORDS), "Hello");
  assert.deepEqual(sectionChanges(hero({ title: "" }), hero({ title: null }), SCHEMAS, WORDS), []);
});

test("a page setting shows both values, or nothing when they are the same", () => {
  assert.deepEqual(settingChange("Layout", "wide", "narrow", WORDS), [{ label: "Layout", mine: "wide", theirs: "narrow" }]);
  assert.deepEqual(settingChange("Layout", "wide", "wide", WORDS), []);
});

test("markup is dropped from text and entities are read", () => {
  assert.equal(plainText("<h2>Spring&nbsp;week</h2>\n<p>Save <em>10%</em></p>"), "Spring week Save 10%");
});

test("a palette color shows both codes with a swatch for each side that has a color", () => {
  assert.deepEqual(propertyChange("Primary", "color", "#1F6FEB", "#e5484d", WORDS), [
    { label: "Primary", mine: "#1F6FEB", theirs: "#e5484d", swatches: { mine: "#1F6FEB", theirs: "#e5484d" } },
  ]);
  assert.deepEqual(propertyChange("Accent", "color", undefined, "rgb(1, 2, 3)", WORDS), [
    { label: "Accent", mine: "(empty)", theirs: "rgb(1, 2, 3)", swatches: { mine: undefined, theirs: "rgb(1, 2, 3)" } },
  ]);
  assert.deepEqual(propertyChange("Primary", "color", "#fff", "#fff", WORDS), []);
});

test("a brand image is shown by its file name", () => {
  assert.deepEqual(propertyChange("Logo", "image", "https://cdn.example/assets/b2b/logo%20old.svg?v=2", "/assets/logo-new.png", WORDS), [
    { label: "Logo", mine: "logo old.svg", theirs: "logo-new.png" },
  ]);
});

test("a page type's rules are shown by the templates they pick, rules switched off left out", () => {
  const name = (key: string) => (key === "product.b2c" ? "B2C" : key === "product.sale" ? "Sale" : key);
  const mine = [{ id: "a", template: "product.b2c" }];
  const theirs = [{ id: "a", template: "product.b2c" }, { id: "b", template: "product.sale" }, { id: "c", template: "product.old", disabled: true }];
  assert.deepEqual(propertyChange("Product pages", "rules", mine, theirs, WORDS, name), [{ label: "Product pages", mine: "B2C", theirs: "B2C, Sale" }]);
  assert.deepEqual(propertyChange("Product pages", "rules", [], mine, WORDS, name), [{ label: "Product pages", mine: "(empty)", theirs: "B2C" }]);
});

test("a style token is found by the id the merge gives it, and the fonts are shown by their families", () => {
  const styles = { fonts: [{ source: "google", family: "Inter" }], tokens: { vc_radius: "4px" }, shadow: "soft" };
  assert.equal(propertyValue(styles, "tokens/vc_radius"), "4px");
  assert.equal(propertyValue(styles, "tokens/vc_gap"), undefined);
  assert.equal(propertyValue(styles, "shadow"), "soft");
  assert.deepEqual(propertyChange("Fonts", "style", styles.fonts, [...styles.fonts, { source: "file", family: "Acme Sans" }], WORDS), [
    { label: "Fonts", mine: "Inter", theirs: "Inter, Acme Sans" },
  ]);
});
