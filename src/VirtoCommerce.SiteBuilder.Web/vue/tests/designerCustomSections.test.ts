import assert from "node:assert/strict";
import test from "node:test";
import {
  customSectionPath,
  customSectionTypeOf,
  draftedCustomSectionTypes,
  keptCustomSections,
  namedSections,
  savedCustomSectionsReader,
  type CustomSectionType,
} from "../src/modules/designer/customSections";
import type { ThemeFileSource } from "../src/modules/designer/templateDrafts";
import type { ThemeStatus } from "../src/modules/designer/themePublication";
import type { ItemSchema } from "../src/modules/designer/types";
import { storefrontBlockGap, storefrontSectionGap, customSectionGap } from "../src/modules/designer/customSections";

const type = (name: string): CustomSectionType => ({ format: 1, name, schema: { settings: [] }, template: "<section></section>", css: "" });
const status = (drafts: string[], publication?: number): ThemeStatus => ({ publication, drafts, newDrafts: [] });

function source(files: Record<string, CustomSectionType | undefined>) {
  const requests: string[] = [];
  const answer = async (key: string) => {
    requests.push(key);
    return files[key];
  };
  const src: ThemeFileSource<CustomSectionType> = {
    keys: async () => {
      requests.push("keys");
      return Object.keys(files);
    },
    read: answer,
    live: answer,
  };
  return { src, requests, files };
}

test("a custom section type is the name of its file in the theme's custom-sections folder", () => {
  assert.equal(customSectionPath("default", "custom-hero"), "default/custom-sections/custom-hero.json");
  assert.equal(customSectionTypeOf("default/custom-sections/custom-hero.json"), "custom-hero");
  assert.equal(customSectionTypeOf("custom-sections/custom-hero-2.json-draft"), "custom-hero-2");
  for (const path of ["custom-sections/hero.json", "custom-sections/Custom-Hero.json", "custom-sections/custom-hero.css", "templates/custom-hero.json", `custom-sections/custom-${"a".repeat(58)}.json`])
    assert.equal(customSectionTypeOf(path), undefined, path);
});

test("draftedCustomSectionTypes: the custom types among the theme files with a draft", () => {
  assert.deepEqual(
    draftedCustomSectionTypes(status(["templates/product.json", "custom-sections/custom-promo.json", "config/brand.json", "custom-sections/custom-hero.json"])),
    ["custom-hero", "custom-promo"],
  );
  assert.deepEqual(draftedCustomSectionTypes(status(["templates/product.json"])), []);
  assert.deepEqual(draftedCustomSectionTypes(undefined), []);
});

test("no custom type with a draft: every type still goes, each as its file holds it, listed and read once per publication", async () => {
  const { src, requests } = source({ "custom-hero": type("Hero"), "custom-promo": type("Promo") });
  const read = savedCustomSectionsReader();
  assert.deepEqual(await read("s/default", status(["templates/product.json"], 3), src), { "custom-hero": type("Hero"), "custom-promo": type("Promo") });
  requests.length = 0;
  await read("s/default", status([], 3), src);
  assert.deepEqual(requests, []);
});

test("a theme with no custom type: none, so the published snapshot's stay", async () => {
  assert.equal(await savedCustomSectionsReader()("s/default", status([], 3), source({}).src), undefined);
});

test("a custom type with a draft: every type goes, each as its file holds it, a new one not listed yet among them", async () => {
  const { src, files } = source({ "custom-hero": type("Hero"), "custom-promo": type("Promo"), "custom-gone": undefined });
  src.read = async (key) => (key === "custom-new" ? type("New") : files[key]);
  const types = await savedCustomSectionsReader()("s/default", status(["custom-sections/custom-hero.json", "custom-sections/custom-new.json"], 3), src);
  assert.deepEqual(types, { "custom-hero": type("Hero"), "custom-promo": type("Promo"), "custom-new": type("New") });
});

test("live custom types are read once per publication, drafts on every read", async () => {
  const { src, requests } = source({ "custom-hero": type("Hero"), "custom-promo": type("Promo") });
  const read = savedCustomSectionsReader();
  await read("s/default", status(["custom-sections/custom-hero.json"], 3), src);
  requests.length = 0;
  await read("s/default", status(["custom-sections/custom-hero.json"], 3), src);
  assert.deepEqual(requests, ["custom-hero"]);
});

test("a type whose file is not JSON or does not answer costs only itself, and is read again the next time", async () => {
  const { src } = source({ "custom-hero": type("Hero"), "custom-promo": type("Promo"), "custom-new": type("New") });
  const { read: draft, live } = src;
  src.read = async () => {
    throw new Error("500");
  };
  src.live = async (key) => {
    if (key === "custom-promo") throw new SyntaxError("Unexpected token");
    return live(key);
  };
  const read = savedCustomSectionsReader();
  const drafted = status(["custom-sections/custom-new.json"], 3);

  assert.deepEqual(await read("s/default", drafted, src), { "custom-hero": type("Hero") });

  src.read = draft;
  src.live = live;
  assert.deepEqual(await read("s/default", drafted, src), { "custom-hero": type("Hero"), "custom-promo": type("Promo"), "custom-new": type("New") });
});

test("a custom type keeps only the fields and keys its save takes, so a type file written past the save runs no request", () => {
  const sections = {
    text: { name: "Text", settings: [{ id: "q", type: "search", request: { url: "https://x.example" } }] },
    "custom-hero": {
      name: "Hero",
      custom: true,
      displayField: "title",
      settings: [
        { id: "title", type: "string", label: "Title", request: { url: "https://x.example" }, visibility: "true" },
        { id: "lookup", type: "search", requests: { a: { url: "/graphql" } } },
        { id: "rows", type: "list", element: [{ id: "name", type: "string", requests: { a: { url: "/graphql" } } }, { id: "pick", type: "search" }] },
      ],
    },
  } as unknown as Record<string, ItemSchema>;

  assert.deepEqual(keptCustomSections(sections), {
    text: sections.text,
    "custom-hero": {
      name: "Hero",
      custom: true,
      settings: [
        { id: "title", type: "string", label: "Title" },
        { id: "rows", type: "list", element: [{ id: "name", type: "string" }] },
      ],
    },
  });
});

test("a custom type's name by language is shown in the designer's language, else the store's default, else its first", () => {
  const name = { "en-US": "Hero", "de-DE": "Held" } as unknown as string;
  const sections: Record<string, ItemSchema> = { text: { name: "Text" }, "custom-hero": { name, custom: true }, "custom-plain": { custom: true } };
  assert.deepEqual(namedSections(sections, "de", "en-US"), { text: { name: "Text" }, "custom-hero": { name: "Held", custom: true }, "custom-plain": { custom: true } });
  assert.equal(namedSections(sections, "fr", "de-DE")["custom-hero"].name, "Held");
  assert.equal(namedSections(sections, "fr", "")["custom-hero"].name, "Hero");
  assert.equal(namedSections({ odd: { name: { title: "Hero" } as unknown as string } }, "en", "en-US").odd.name, undefined);
});

test("a type never published is gone from the draft once its draft is discarded, though the folder was listed with it", async () => {
  const { src, files } = source({ "custom-hero": type("Hero"), "custom-new": type("New") });
  const read = savedCustomSectionsReader();
  const drafted = status(["custom-sections/custom-hero.json", "custom-sections/custom-new.json"], 3);
  assert.deepEqual(Object.keys((await read("s/default", drafted, src)) ?? {}), ["custom-hero", "custom-new"]);

  delete files["custom-new"];

  assert.deepEqual(Object.keys((await read("s/default", status(["custom-sections/custom-hero.json"], 3), src)) ?? {}), ["custom-hero"]);
  assert.deepEqual(Object.keys((await read("s/default", status([], 3), src)) ?? {}), ["custom-hero"]);
});

test("a type never published that is deleted is forgotten, so it is not read as a live file it never had", async () => {
  const { src, requests, files } = source({ "custom-hero": type("Hero"), "custom-new": type("New") });
  const read = savedCustomSectionsReader();
  await read("s/default", status(["custom-sections/custom-new.json"], 3), src);
  delete files["custom-new"];
  requests.length = 0;

  read.forget(["custom-new"]);

  assert.deepEqual(await read("s/default", status([], 3), src), { "custom-hero": type("Hero") });
  assert.deepEqual(requests, []);
});

test("a section of a custom type the theme does not hold, or holds only as a draft never published, is not shown on the storefront", () => {
  const sections: Record<string, ItemSchema> = { hero: { name: "Hero" }, "custom-hero": { name: "Coffee hero", custom: true }, "custom-numbers": { name: "Roastery in numbers", custom: true } };
  const drafted: ThemeStatus = { publication: 3, drafts: ["custom-sections/custom-numbers.json", "custom-sections/custom-hero.json"], newDrafts: ["custom-sections/custom-numbers.json"] };

  assert.equal(customSectionGap("custom-hero", { sections, status: drafted }), undefined);
  assert.equal(customSectionGap("custom-numbers", { sections, status: drafted }), "unpublished");
  assert.equal(customSectionGap("custom-gone", { sections, status: drafted }), "missing");
  assert.equal(customSectionGap("custom-numbers", { sections, status: status([], 3) }), undefined);
  // The preview may not hold a draft's type, as when the theme's custom types cannot be listed.
  assert.equal(customSectionGap("custom-new", { sections, status: { publication: 3, drafts: ["custom-sections/custom-new.json"], newDrafts: ["custom-sections/custom-new.json"] } }), "unpublished");
  // Only custom types: a built-in section the catalog lacks is the storefront's to render.
  assert.equal(customSectionGap("banner", { sections, status: drafted }), undefined);
  // Before the preview names its catalog nothing is known to be missing.
  assert.equal(customSectionGap("custom-gone", { status: drafted }), undefined);
  assert.equal(customSectionGap("custom-numbers", { status: drafted }), "unpublished");
});

test("a section of another type the catalog lacks, as when its plugin is off, is not in the storefront, once a catalog is known", () => {
  const sections: Record<string, ItemSchema> = { hero: { name: "Hero" } };

  assert.equal(storefrontSectionGap("sample-plugin-promo", sections), "notInStorefront");
  assert.equal(storefrontSectionGap("hero", sections), undefined);
  // A custom type is judged by the theme, which customSectionGap reads.
  assert.equal(storefrontSectionGap("custom-gone", sections), undefined);
  assert.equal(storefrontSectionGap("custom-Agent-Test", sections), undefined);
  assert.equal(storefrontSectionGap("sample-plugin-promo", undefined), undefined);
});

test("a block's type is looked up among the blocks, then among the sections, as the server does", () => {
  const catalog = { sections: { hero: { name: "Hero" } }, blocks: { link: { name: "Link" } } };

  assert.equal(storefrontBlockGap("link", catalog), undefined);
  assert.equal(storefrontBlockGap("hero", catalog), undefined);
  assert.equal(storefrontBlockGap("sample-plugin-badge", catalog), "notInStorefront");
  assert.equal(storefrontBlockGap("custom-gone", catalog), undefined);
  assert.equal(storefrontBlockGap("sample-plugin-badge", undefined), undefined);
});

test("a section of a type named custom- that breaks the naming rule is missing at once: no type can have its name", () => {
  for (const type of ["custom-Agent-Test", "custom-agent-test-", "custom-agent--test", "custom-", `custom-${"a".repeat(58)}`]) assert.equal(customSectionGap(type, {}), "missing", type);
  // The prefix is case-sensitive, as the server's: such a type is the storefront's own.
  assert.equal(customSectionGap("Custom-hero", {}), undefined);
});

test("the theme's custom types as the designer read them mark a missing type before the preview names its catalog", () => {
  const drafted: ThemeStatus = { publication: 3, drafts: ["custom-sections/custom-numbers.json"], newDrafts: ["custom-sections/custom-numbers.json"] };
  const types = ["custom-hero", "custom-numbers"];

  assert.equal(customSectionGap("custom-gone", { status: drafted, types }), "missing");
  assert.equal(customSectionGap("custom-hero", { status: drafted, types }), undefined);
  assert.equal(customSectionGap("custom-numbers", { status: drafted, types: ["custom-hero"] }), "unpublished");
  // A theme with no custom type at all.
  assert.equal(customSectionGap("custom-hero", { status: drafted, types: [] }), "missing");
  // The preview still has the last word: a type its catalog lacks is not shown.
  assert.equal(customSectionGap("custom-hero", { sections: {}, status: drafted, types }), "missing");
});
