import assert from "node:assert/strict";
import test from "node:test";
import { deletedTemplateKeys, draftTemplates, draftedTemplateKeys, savedTemplatesReader, withoutDeleted, type ThemeFileSource } from "../src/modules/designer/templateDrafts";
import type { ThemeStatus } from "../src/modules/designer/themePublication";
import type { Item, PageDocument } from "../src/modules/designer/types";

const doc = (...types: string[]): PageDocument => ({ settings: { type: "settings" } as Item, content: types.map((type, i) => ({ id: `${type}-${i}`, type })) });
const status = (drafts: string[], publication?: number): ThemeStatus => ({ publication, drafts, newDrafts: [] });

function source(files: Record<string, PageDocument | undefined>) {
  const requests: string[] = [];
  const answer = async (key: string) => {
    requests.push(key);
    return files[key];
  };
  const src: ThemeFileSource<PageDocument> = {
    keys: async () => {
      requests.push("keys");
      return Object.keys(files);
    },
    read: answer,
    live: answer,
  };
  return { src, requests, files };
}

test("draftedTemplateKeys: the templates among the theme files with a draft", () => {
  assert.deepEqual(
    draftedTemplateKeys(status(["templates/product.json", "sections/header-group.json", "templates/page.landing.json", "config/template_rules.json"])),
    ["page.landing", "product"],
  );
  assert.deepEqual(
    draftedTemplateKeys(status(["templates/product.ab.json", "templates/product.a-b.json", "templates/product.10.json", "templates/product.9.json"])),
    ["product.10", "product.9", "product.a-b", "product.ab"],
  );
  assert.deepEqual(draftedTemplateKeys(status(["config/brand.json"])), []);
  assert.deepEqual(draftedTemplateKeys(undefined), []);
});

test("deletedTemplateKeys: the templates whose draft deletes them", () => {
  const deleting: ThemeStatus = {
    ...status(["templates/product.old.json", "templates/product.json", "templates/page.landing.json", "config/brand.json"]),
    deletedDrafts: ["templates/page.landing.json", "templates/product.old.json", "config/brand.json"],
  };

  assert.deepEqual(deletedTemplateKeys(deleting), ["page.landing", "product.old"]);
  assert.deepEqual(deletedTemplateKeys(status([])), []);
  assert.deepEqual(deletedTemplateKeys(undefined), []);
});

test("no template with a draft: every template is still read, as published, for its name", async () => {
  const { src, requests } = source({ product: doc("product-info"), "page.landing": doc("hero") });
  const read = savedTemplatesReader();
  assert.deepEqual(await read("s/default", status(["sections/header-group.json"], 3), src), { product: doc("product-info"), "page.landing": doc("hero") });
  assert.deepEqual(requests.sort(), ["keys", "page.landing", "product"]);

  requests.length = 0;
  await read("s/default", status([], 3), src);
  assert.deepEqual(requests, []);
});

test("a template with a draft: every template goes, each as last saved", async () => {
  const { src } = source({ product: doc("product-info"), "page.landing": doc("hero", "page-content"), category: undefined });
  const templates = await savedTemplatesReader()("s/default", status(["templates/page.landing.json"], 3), src);
  assert.deepEqual(templates, { product: doc("product-info"), "page.landing": doc("hero", "page-content") });
});

test("a draft never published (a new template) is in the draft, though not listed yet", async () => {
  const { src } = source({ product: doc("product-info") });
  src.read = async (key) => (key === "product.printer" ? doc("product-info", "banner") : doc("product-info"));
  const templates = await savedTemplatesReader()("s/default", status(["templates/product.printer.json"], 1), src);
  assert.deepEqual(Object.keys(templates ?? {}).sort(), ["product", "product.printer"]);
});

test("a template the draft deletes is read as published, for its name", async () => {
  const live = { ...doc("hero"), settings: { type: "settings", name: "Spring landing" } as Item };
  const { src, requests } = source({ product: doc("product-info"), "page.landing": live });
  src.read = async () => assert.fail("the deletion marker reads as no file");
  const deleted: ThemeStatus = { publication: 3, drafts: ["templates/page.landing.json"], newDrafts: [], deletedDrafts: ["templates/page.landing.json"] };

  assert.deepEqual(await savedTemplatesReader()("s/default", deleted, src), { product: doc("product-info"), "page.landing": live });
  assert.deepEqual(requests.sort(), ["keys", "page.landing", "product"]);
});

test("withoutDeleted: what the publication keeps", () => {
  const templates = { product: doc("product-info"), "page.landing": doc("hero") };
  assert.deepEqual(withoutDeleted(templates, ["page.landing"]), { product: doc("product-info") });
  assert.equal(withoutDeleted(templates, []), templates);
  assert.equal(withoutDeleted(templates, ["product.gone"]), templates);
});

test("live templates are read once per publication, drafts on every read", async () => {
  const { src, requests, files } = source({ product: doc("product-info"), category: doc("category-listing") });
  const read = savedTemplatesReader();
  await read("s/default", status(["templates/product.json"], 3), src);
  assert.deepEqual(requests.sort(), ["category", "keys", "product"]);

  requests.length = 0;
  files.product = doc("product-info", "banner");
  assert.deepEqual((await read("s/default", status(["templates/product.json"], 3), src))?.product, doc("product-info", "banner"));
  assert.deepEqual(requests, ["product"]);

  requests.length = 0;
  files.product = doc("product-info");
  await read("s/default", status(["templates/category.json"], 3), src);
  await read("s/default", status(["templates/category.json"], 3), src);
  assert.deepEqual(requests.sort(), ["category", "category", "product"]);

  requests.length = 0;
  await read("s/default", status(["templates/category.json"], 4), src);
  assert.deepEqual(requests.sort(), ["category", "keys", "product"]);

  requests.length = 0;
  await read("s/b2c", status(["templates/category.json"], 4), src);
  assert.deepEqual(requests.sort(), ["category", "keys", "product"]);
});

test("a failed read fails the whole read: an incomplete set would hide the templates it lacks", async () => {
  const { src } = source({ product: doc("product-info"), category: doc("category-listing") });
  src.read = src.live = async (key) => {
    if (key === "category") throw new Error("503");
    return doc("product-info");
  };
  await assert.rejects(savedTemplatesReader()("s/default", status(["templates/product.json"], 3), src));
});

test("a template without a draft is read as its live file: a draft saved after the status was read does not stay once discarded", async () => {
  const { src, files } = source({ product: doc("product-info"), category: doc("category-listing") });
  const drafts: Record<string, PageDocument> = { category: doc("category-listing", "banner") };
  src.read = async (key) => drafts[key] ?? files[key];
  const read = savedTemplatesReader();
  const drafted = status(["templates/product.json"], 3);

  assert.deepEqual((await read("s/default", drafted, src))?.category, doc("category-listing"));
  delete drafts.category;
  assert.deepEqual((await read("s/default", drafted, src))?.category, doc("category-listing"));
});

test("draftTemplates: the open template as edited wins over its saved one; none while nothing has a draft", () => {
  const saved = { product: doc("product-info"), category: doc("category-listing") };
  const edited = doc("banner", "product-info");
  assert.deepEqual(draftTemplates(saved, { key: "product", document: edited }), { product: edited, category: saved.category });
  assert.deepEqual(draftTemplates(saved, { key: "product.printer", document: edited }), { ...saved, "product.printer": edited });
  assert.equal(draftTemplates(saved), saved);
  assert.equal(draftTemplates(undefined, { key: "product", document: edited }), undefined);
  assert.deepEqual(draftTemplates({}, { key: "page", document: { ...edited, version: 2 } as PageDocument }), { page: edited });
});
