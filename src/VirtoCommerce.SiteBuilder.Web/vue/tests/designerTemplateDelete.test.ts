import assert from "node:assert/strict";
import test from "node:test";
import { deleteConfirmation, deleteTemplateUrl, describeReferences, isDeletableTemplate, parseDeletion, parseReferences } from "../src/modules/designer/templateDelete";
import { deletedTemplateKeys } from "../src/modules/designer/templateDrafts";

const query = (url: string) => Object.fromEntries(new URL(url, "https://admin.example").searchParams);

test("isDeletableTemplate: only an alternate template, as the storefront has the default ones whatever the theme holds", () => {
  assert.equal(isDeletableTemplate("product.with-video"), true);
  assert.equal(isDeletableTemplate("page.landing"), true);
  assert.equal(isDeletableTemplate("product"), false);
  assert.equal(isDeletableTemplate("category"), false);
  assert.equal(isDeletableTemplate("page"), false);
  assert.equal(isDeletableTemplate("blog.post"), false);
});

test("deleteTemplateUrl names the store and the key, and the version when there is one", () => {
  assert.equal(new URL(deleteTemplateUrl("s1", "product.x"), "https://admin.example").pathname, "/api/site-builder/theme/template");
  assert.deepEqual(query(deleteTemplateUrl("s1", "product.x")), { storeId: "s1", key: "product.x" });
  assert.deepEqual(query(deleteTemplateUrl("s 1", "product.x", "v1")), { storeId: "s 1", key: "product.x", eTag: "v1" });
});

test("parseReferences reads the rules and pages of a 409 answer and skips the rest", () => {
  const body = {
    error: "in use",
    references: [
      { kind: "rule", id: "bikes", name: "product", position: 2, published: false },
      { kind: "page", id: "g1", name: "Spring sale", permalink: "/spring", cultureName: "en-US", published: true },
      { kind: "shelf", id: "x" },
      { kind: "page" },
      "rule",
    ],
  };

  assert.deepEqual(parseReferences(body), [
    { kind: "rule", id: "bikes", name: "product", position: 2, permalink: undefined, cultureName: undefined, published: false },
    { kind: "page", id: "g1", name: "Spring sale", position: undefined, permalink: "/spring", cultureName: "en-US", published: true },
  ]);
  assert.deepEqual(parseReferences({ error: "in use" }), []);
  assert.deepEqual(parseReferences(undefined), []);
});

test("parseDeletion: a published template unless the answer says otherwise", () => {
  assert.deepEqual(parseDeletion({ key: "product.x", path: "default/templates/product.x.json", published: false }, "product.x"), {
    key: "product.x",
    path: "default/templates/product.x.json",
    published: false,
  });
  assert.deepEqual(parseDeletion(undefined, "product.x"), { key: "product.x", path: "", published: true });
});

test("describeReferences lists the rules first, then the pages, with their language, a draft-only page said so", () => {
  const t = (key: string, values?: Record<string, unknown>) => `${key.split(".").pop()} ${JSON.stringify(values)}`;

  assert.deepEqual(
    describeReferences(
      [
        { kind: "page", id: "g1", name: "Sale", permalink: "/sale", cultureName: "de-DE", published: false },
        { kind: "rule", id: "bikes", name: "product", position: 2 },
        { kind: "page", id: "g2", permalink: "/home", published: true },
      ],
      t,
    ),
    [
      'DELETE_REF_RULE {"number":2}',
      'DELETE_REF_PAGE_DRAFT {"name":"Sale","permalink":"/sale, de-DE"}',
      'DELETE_REF_PAGE {"name":"g2","permalink":"/home"}',
    ],
  );
});

test("deletedTemplateKeys reads the keys of the templates whose draft deletes them", () => {
  const status = {
    drafts: ["templates/product.old.json", "templates/page.landing.json", "config/brand.json"],
    newDrafts: [],
    deletedDrafts: ["templates/page.landing.json", "templates/product.old.json", "config/brand.json"],
  };

  assert.deepEqual(deletedTemplateKeys(status), ["page.landing", "product.old"]);
  assert.deepEqual(deletedTemplateKeys({ drafts: [], newDrafts: [] }), []);
  assert.deepEqual(deletedTemplateKeys(undefined), []);
});

test("describeReferences lists at most ten references and counts the others in one more line", () => {
  const t = (key: string, values?: Record<string, unknown>) => `${key.split(".").pop()} ${JSON.stringify(values)}`;
  const pages = Array.from({ length: 100 }, (_, i) => ({ kind: "page" as const, id: `g${i}`, name: `P${i}`, permalink: `/p${i}`, published: true }));

  const lines = describeReferences([{ kind: "rule", id: "bikes", name: "product", position: 1 }, ...pages], t);

  assert.equal(lines.length, 11);
  assert.match(lines[0], /^DELETE_REF_RULE/);
  assert.equal(lines[10], 'DELETE_REF_MORE {"count":91}');
  assert.equal(describeReferences(pages.slice(0, 10), t).length, 10);
});

test("deleteConfirmation: a template never published cannot come back; one with a draft loses its unpublished changes", () => {
  const path = "default/templates/product.x.json";
  const file = "templates/product.x.json";
  const status = (drafts: string[], newDrafts: string[] = []) => ({ publication: 3, drafts, newDrafts });
  const asked = (value: Parameters<typeof deleteConfirmation>[0]) => deleteConfirmation(value, "default", path).split(".").pop();

  assert.equal(asked(status([file], [file])), "CONFIRM_DELETE_NEW");
  assert.equal(asked(status([file])), "CONFIRM_DELETE_CHANGES");
  assert.equal(asked(status(["templates/product.y.json"])), "CONFIRM_DELETE");
  assert.equal(asked(undefined), "CONFIRM_DELETE");
});
