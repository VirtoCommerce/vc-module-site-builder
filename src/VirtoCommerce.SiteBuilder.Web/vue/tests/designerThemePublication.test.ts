import assert from "node:assert/strict";
import test from "node:test";
import {
  hasThemeDraft,
  parseThemeStatus,
  publishActions,
  publishThemeUrl,
  templateStatus,
  themeErrors,
  themePublishButton,
  themePublishChanges,
  type ThemeStatus,
} from "../src/modules/designer/themePublication";

const query = (url: string) => Object.fromEntries(new URL(url, "https://admin.example").searchParams);

const status = (drafts: string[], publication?: number): ThemeStatus => ({ publication, drafts, newDrafts: [] });

test("parseThemeStatus reads the publication, the drafts and the new ones, and nothing else", () => {
  assert.deepEqual(parseThemeStatus({ publication: 3, drafts: ["templates/product.json", "sections/header-group.json"], newDrafts: ["templates/product.json"] }), {
    publication: 3,
    drafts: ["templates/product.json", "sections/header-group.json"],
    newDrafts: ["templates/product.json"],
    deletedDrafts: [],
  });
  // The platform leaves out a null publication, which is the state before the first one.
  assert.deepEqual(parseThemeStatus({ drafts: [] }), { publication: undefined, drafts: [], newDrafts: [], deletedDrafts: [] });
  assert.deepEqual(parseThemeStatus({ publication: "3", drafts: ["config/brand.json", 7, null] }), { publication: undefined, drafts: ["config/brand.json"], newDrafts: [], deletedDrafts: [] });
  assert.deepEqual(parseThemeStatus(null), { publication: undefined, drafts: [], newDrafts: [], deletedDrafts: [] });
  assert.deepEqual(parseThemeStatus({ drafts: ["templates/product.old.json"], deletedDrafts: ["templates/product.old.json", 3] }).deletedDrafts, [
    "templates/product.old.json",
  ]);
});

test("hasThemeDraft matches a file as saves name it to the status's path in the theme", () => {
  const drafts = status(["sections/header-group.json", "config/template_rules.json"], 2);

  assert.equal(hasThemeDraft(drafts, "default", "default/sections/header-group.json"), true);
  assert.equal(hasThemeDraft(drafts, "default", "default/config/template_rules.json"), true);
  assert.equal(hasThemeDraft(drafts, "default", "default/sections/footer-group.json"), false);
  assert.equal(hasThemeDraft(drafts, "b2c", "default/sections/header-group.json"), false);
  assert.equal(hasThemeDraft(undefined, "default", "default/sections/header-group.json"), false);
});

test("templateStatus: changed while the template has a draft, published while it has a live file, the theme published or not", () => {
  const path = "default/templates/product.json";

  assert.deepEqual(templateStatus(status(["templates/product.json"], 4), "default", path), { published: true, hasChanges: true });
  assert.deepEqual(templateStatus(status(["sections/header-group.json"], 4), "default", path), { published: true, hasChanges: false });
  assert.deepEqual(templateStatus(status(["templates/product.json"]), "default", path), { published: true, hasChanges: true });
  assert.deepEqual(templateStatus({ drafts: ["templates/product.json"], newDrafts: ["templates/product.json"] }, "default", path), { published: false, hasChanges: true });
  assert.deepEqual(templateStatus(undefined, "default", path), { published: true, hasChanges: false });
});

test("templateStatus: a template never published is a draft, though the theme was published", () => {
  const path = "default/templates/product.printers.json";
  const created: ThemeStatus = { publication: 4, drafts: ["templates/product.printers.json"], newDrafts: ["templates/product.printers.json"] };

  assert.deepEqual(templateStatus(created, "default", path), { published: false, hasChanges: true });
  assert.deepEqual(templateStatus(created, "default", "default/templates/product.json"), { published: true, hasChanges: false });
});

test("Publish theme counts the theme files waiting and is enabled only with some, nothing unsaved and nothing running", () => {
  const waiting = status(["templates/product.json", "sections/header-group.json", "config/template_rules.json"], 1);

  assert.deepEqual(themePublishButton({ status: waiting, unsaved: false, busy: false }), {
    label: { key: "SITE_BUILDER.DESIGNER.PUBLISH_THEME_COUNT", count: 3 },
    disabled: false,
  });
  assert.deepEqual(themePublishButton({ status: status([], 1), unsaved: false, busy: false }), {
    label: { key: "SITE_BUILDER.DESIGNER.PUBLISH_THEME" },
    disabled: true,
  });
  assert.equal(themePublishButton({ status: waiting, unsaved: true, busy: false }).disabled, true);
  assert.equal(themePublishButton({ status: waiting, unsaved: false, busy: true }).disabled, true);
  assert.equal(themePublishButton({ status: undefined, unsaved: false, busy: false }).disabled, true);
});

test("publishActions: a page publishes itself, a template only with the theme, a shared component neither; nothing without builder:publish", () => {
  assert.deepEqual(publishActions({ template: false, shared: false, mayPublish: true }), { page: true, theme: true });
  assert.deepEqual(publishActions({ template: false, shared: false, mayPublish: false }), { page: false, theme: false });
  assert.deepEqual(publishActions({ template: true, shared: false, mayPublish: true }), { page: false, theme: true });
  assert.deepEqual(publishActions({ template: true, shared: false, mayPublish: false }), { page: false, theme: false });
  assert.deepEqual(publishActions({ template: false, shared: true, mayPublish: true }), { page: false, theme: false });
});

test("the theme's publication names the catalog previewed", () => {
  const url = new URL(publishThemeUrl("B2B-store", "abc12345"), "https://admin.example");

  assert.equal(url.pathname, "/api/site-builder/theme/publish");
  assert.deepEqual(Object.fromEntries(url.searchParams), { storeId: "B2B-store", catalogHash: "abc12345" });
  assert.deepEqual(query(publishThemeUrl("B2B-store")), { storeId: "B2B-store" });
});

test("themeErrors lists what a refused theme save or publication names", () => {
  const body = JSON.stringify({ error: "The theme is not valid: …", errors: ["templates/product.json: 's1' has a type the storefront does not have, 'carousel'"] });

  assert.deepEqual(themeErrors(400, body), ["templates/product.json: 's1' has a type the storefront does not have, 'carousel'"]);
  assert.deepEqual(themeErrors(400, JSON.stringify({ error: "theme files are published with theme/publish" })), ["theme files are published with theme/publish"]);
  assert.deepEqual(themeErrors(400, JSON.stringify({ errors: [], error: "" })), []);
  assert.deepEqual(themeErrors(400, "Bad Request"), []);
  assert.deepEqual(themeErrors(409, body), []);
  assert.deepEqual(themeErrors(500, body), []);
});

test("themePublishChanges names each own design changed or deleted once, apart from the theme's parts", () => {
  const designs: Record<string, { label: string; deleted: boolean }> = {
    "sb-acme": { label: "Acme", deleted: false },
    "sb-spring": { label: "Spring", deleted: false },
    "sb-gone": { label: "Gone", deleted: true },
  };
  const drafts = [
    "design/choice.json",
    "design/sb-acme/sources.json",
    "design/sb-acme/build.json",
    "design/sb-spring/meta.json",
    "design/sb-gone/meta.json",
    "design/sb-gone/sources.json",
    "design/sb-unread/meta.json",
    "config/palette.json",
    "templates/product.json",
  ];

  const changes = themePublishChanges(status(drafts), { shown: "Acme", own: (name) => designs[name] });

  assert.deepEqual(changes.design, { key: "SITE_BUILDER.DESIGNER.PUBLISH_CONFIRM.DESIGN", params: { name: "Acme" } });
  assert.deepEqual(changes.changed, ["Acme", "Spring", "sb-unread"]);
  assert.deepEqual(changes.deleted, ["Gone"]);
  assert.equal(changes.parts.length, 2);
  assert.deepEqual(changes.parts[1], { key: "SITE_BUILDER.DESIGNER.PUBLISH_CONFIRM.TEMPLATES", params: { count: 1 } });
});
