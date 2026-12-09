import assert from "node:assert/strict";
import test from "node:test";
import { designerSaveBody } from "../src/modules/designer/designerSave";
import {
  allPicked,
  canMerge,
  conflictRows,
  conflictVersions,
  mergesItself,
  parseSaveConflict,
  pickKey,
  resolutionsOf,
  type SaveConflict,
} from "../src/modules/designer/saveConflict";

const HEADER = "default/sections/header-group.json";

const CONFLICT = {
  error: "Someone else saved the page or a theme file since it was read.",
  page: {
    id: "g1",
    eTag: '"v2"',
    content: '{"settings":{},"content":[]}',
    changes: [
      { key: "section:hero", kind: "section", id: "hero", type: "hero", mine: "changed", theirs: "changed", conflict: true, resolution: null },
      { key: "section:text", kind: "section", id: "text", type: "text", mine: "changed", conflict: false },
      { key: "setting:layout", kind: "setting", id: "layout", theirs: "changed", conflict: false },
      { key: "order", kind: "order", mine: "moved", theirs: "moved", conflict: true },
    ],
  },
  themeFiles: [{ id: HEADER, eTag: '"h2"', content: "{}", changes: [{ key: "section:bar", kind: "section", id: "bar", theirs: "removed", conflict: false }] }],
};

test("a 412 from the designer's save tells each object saved meanwhile with its version, content and what each side changed", () => {
  const conflict = parseSaveConflict(JSON.stringify(CONFLICT))!;

  assert.equal(conflict.error, CONFLICT.error);
  assert.deepEqual(
    { id: conflict.page!.id, eTag: conflict.page!.eTag, content: conflict.page!.content },
    { id: "g1", eTag: '"v2"', content: CONFLICT.page.content },
  );
  assert.deepEqual(conflict.page!.changes![0], { key: "section:hero", kind: "section", id: "hero", type: "hero", mine: "changed", theirs: "changed", conflict: true });
  assert.deepEqual(
    conflict.themeFiles.map((x) => [x.id, x.eTag]),
    [[HEADER, '"h2"']],
  );
});

test("a 412 that tells only an error, as an older server or another refusal answers, is no conflict to merge", () => {
  assert.equal(parseSaveConflict('"The page content version does not match the current version."'), undefined);
  assert.equal(parseSaveConflict("Precondition Failed"), undefined);
  assert.equal(parseSaveConflict(JSON.stringify({ error: "x", themeFiles: [] })), undefined);
  assert.equal(parseSaveConflict(JSON.stringify({ page: { id: "g1" } })), undefined);
});

test("the dialog lists what both changed apart from what only one side did", () => {
  const rows = conflictRows(parseSaveConflict(JSON.stringify(CONFLICT))!);

  assert.deepEqual(
    rows.conflicts.map((x) => [x.object, x.change.key]),
    [
      ["page", "section:hero"],
      ["page", "order"],
    ],
  );
  assert.deepEqual(
    rows.mine.map((x) => x.change.key),
    ["section:text"],
  );
  assert.deepEqual(
    rows.theirs.map((x) => [x.object, x.change.key]),
    [
      ["page", "setting:layout"],
      [HEADER, "section:bar"],
    ],
  );
});

test("a merge goes once every part both changed has a side, and sends each object only its own picks", () => {
  const conflict = parseSaveConflict(JSON.stringify(CONFLICT))!;
  const [hero, order] = conflictRows(conflict).conflicts;
  const picks = { [pickKey(hero)]: "theirs" as const };

  assert.equal(allPicked(conflict, picks), false);
  assert.equal(allPicked(conflict, { ...picks, [pickKey(order)]: "mine" }), true);
  assert.deepEqual(resolutionsOf({ ...picks, [pickKey(order)]: "mine" }, "page"), { "section:hero": "theirs", order: "mine" });
  assert.equal(resolutionsOf(picks, HEADER), undefined);
});

test("an object that sent no base cannot be merged, only saved over or loaded", () => {
  const conflict: SaveConflict = { themeFiles: [{ id: HEADER, eTag: '"h2"' }], page: { id: "g1", eTag: '"v2"', changes: [] } };

  assert.equal(canMerge(conflict), false);
  assert.equal(canMerge(parseSaveConflict(JSON.stringify(CONFLICT))!), true);
  assert.deepEqual(conflictVersions(conflict), { page: '"v2"', themeFiles: { [HEADER]: '"h2"' } });
});

test("a conflict merges by itself only when nothing was changed by both and every object sent its base", () => {
  const told = parseSaveConflict(JSON.stringify(CONFLICT))!;
  const apart: SaveConflict = { ...told, page: { ...told.page!, changes: told.page!.changes!.filter((x) => !x.conflict) } };

  assert.equal(mergesItself(told), false);
  assert.equal(mergesItself(apart), true);
  assert.equal(mergesItself({ ...apart, themeFiles: [{ id: HEADER, eTag: '"h2"' }] }), false);
});

test("the save body sends each part's base as JSON text with its picks, and asks for the merge", () => {
  const base = { settings: {}, content: [{ id: "a", type: "text" }] };
  const body = designerSaveBody({
    page: { groupId: "g1", eTag: '"v1"', content: { settings: {}, content: [] }, base, resolutions: { "section:a": "mine" } },
    themeFiles: [{ path: HEADER, eTag: '"h1"', content: { content: [] }, base: { content: [] }, resolutions: {} }],
    merge: true,
  });

  assert.deepEqual(Object.keys(body.page!), ["groupId", "eTag", "content", "baseContent", "resolutions"]);
  assert.equal(body.page!.baseContent, JSON.stringify(base, null, 2));
  assert.deepEqual(body.page!.resolutions, { "section:a": "mine" });
  assert.deepEqual(Object.keys(body.themeFiles![0]), ["path", "eTag", "content", "baseContent"]);
  assert.equal(body.merge, true);
  assert.equal("merge" in designerSaveBody({ themeFiles: [] }), false);
});
