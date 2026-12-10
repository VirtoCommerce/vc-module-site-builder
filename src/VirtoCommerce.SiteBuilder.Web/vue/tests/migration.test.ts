import assert from "node:assert/strict";
import test from "node:test";
import * as locales from "../src/modules/site-builder/locales";
import {
  MIGRATION_REASONS,
  addedSectionsKey,
  allowedActions,
  hasPagesToMove,
  migrationResult,
  outcomeKey,
  progressPercent,
  reasonKey,
  type MigrationDocument,
  type MigrationRun,
  type MigrationStatus,
} from "../src/modules/site-builder/migration";

const NO_TOTALS = { changed: 0, changedPublished: 0, unchanged: 0, skipped: 0, deferred: 0, failed: 0 };

const run = (action: MigrationRun["action"], state: MigrationRun["state"], totals: Partial<MigrationRun["totals"]> = {}): MigrationRun => ({
  id: "r1",
  action,
  state,
  processedCount: 0,
  totalCount: 0,
  totals: { ...NO_TOTALS, ...totals },
});

const status = (given: Partial<MigrationStatus> = {}): MigrationStatus => ({
  canRun: true,
  missingPermissions: [],
  storefrontReady: true,
  missingSections: [],
  canRollback: false,
  run: null,
  ...given,
});

const allowed = (given: Partial<MigrationStatus>) =>
  Object.entries(allowedActions(status(given)))
    .filter(([, on]) => on)
    .map(([action]) => action);

test("the result of a run follows from its action, state and totals", () => {
  assert.equal(migrationResult(run("Check", "Queued")), undefined);
  assert.equal(migrationResult(run("Move", "Running")), undefined);
  assert.equal(migrationResult(run("Check", "Completed")), "nothing");
  assert.equal(migrationResult(run("Check", "Completed", { skipped: 2 })), "nothing");
  assert.equal(migrationResult(run("Check", "Completed", { changed: 1 })), "checked");
  assert.equal(migrationResult(run("Check", "Completed", { changed: 1, failed: 1 })), "checked");
  assert.equal(migrationResult(run("Check", "Completed", { failed: 1 })), "checked_partly");
  assert.equal(migrationResult(run("Check", "Completed", { skipped: 2, deferred: 1 })), "checked_partly");
  assert.equal(migrationResult({ ...run("Check", "Completed", { skipped: 2 }), error: "The repository cannot be used" }), "checked_partly");
  assert.equal(migrationResult(run("Move", "Completed", { changed: 1 })), "moved");
  assert.equal(migrationResult(run("Move", "Completed", { changed: 1, skipped: 1 })), "moved_partly");
  assert.equal(migrationResult(run("Move", "Completed", { failed: 1 })), "moved_partly");
  assert.equal(migrationResult(run("Rollback", "Completed", { changed: 1 })), "rolled_back");
  assert.equal(migrationResult(run("Rollback", "Completed", { skipped: 1 })), "rolled_back_partly");
  assert.equal(migrationResult(run("Move", "Failed", { changed: 1 })), "failed");
  assert.equal(migrationResult(run("Move", "Interrupted")), "interrupted");
});

test("a move follows only a check that found changes, and a rollback only what the server can roll back", () => {
  assert.deepEqual(allowedActions(undefined), { Check: false, Move: false, Rollback: false });
  assert.deepEqual(allowed({}), ["Check"]);
  assert.deepEqual(allowed({ run: run("Check", "Completed") }), ["Check"]);
  assert.deepEqual(allowed({ run: run("Check", "Completed", { changed: 1 }) }), ["Check", "Move"]);
  assert.deepEqual(allowed({ run: run("Check", "Completed", { failed: 1 }) }), ["Check"]);
  assert.deepEqual(allowed({ run: run("Move", "Completed", { changed: 1 }), canRollback: true }), ["Check", "Rollback"]);
  assert.deepEqual(allowed({ run: run("Move", "Interrupted", { changed: 1 }), canRollback: true }), ["Check", "Rollback"]);
});

test("no action is allowed during a run or without the permissions; a storefront that is not ready leaves the rollback", () => {
  const checked = run("Check", "Completed", { changed: 1 });

  assert.deepEqual(allowed({ run: run("Check", "Queued"), canRollback: true }), []);
  assert.deepEqual(allowed({ run: run("Move", "Running"), canRollback: true }), []);
  assert.deepEqual(allowed({ run: checked, canRun: false, canRollback: true }), []);
  assert.deepEqual(allowed({ run: checked, storefrontReady: false, canRollback: true }), ["Rollback"]);
});

test("the page list points to the migration until it was checked to be clean or the pages were moved", () => {
  assert.equal(hasPagesToMove(status()), true);
  assert.equal(hasPagesToMove(status({ run: run("Check", "Completed", { changed: 1 }) })), true);
  assert.equal(hasPagesToMove(status({ run: run("Check", "Failed") })), true);
  assert.equal(hasPagesToMove(status({ run: run("Check", "Interrupted") })), true);
  assert.equal(hasPagesToMove(status({ run: run("Move", "Failed", { changed: 1 }) })), true);
  assert.equal(hasPagesToMove(status({ run: run("Move", "Interrupted", { changed: 1 }) })), true);
  assert.equal(hasPagesToMove(status({ run: run("Check", "Completed") })), false);
  assert.equal(hasPagesToMove(status({ run: run("Check", "Completed", { failed: 1 }) })), true);
  assert.equal(hasPagesToMove(status({ run: run("Check", "Completed", { skipped: 1, deferred: 1 }) })), true);
  assert.equal(hasPagesToMove(status({ run: run("Check", "Running", { changed: 1 }) })), false);
  assert.equal(hasPagesToMove(status({ run: run("Move", "Running") })), false);
  assert.equal(hasPagesToMove(status({ run: run("Move", "Completed", { changed: 1 }) })), false);
  assert.equal(hasPagesToMove(status({ run: run("Move", "Completed", { changed: 1, skipped: 1 }) })), true);
  assert.equal(hasPagesToMove(status({ run: run("Rollback", "Completed", { changed: 1 }) })), false);
  assert.equal(hasPagesToMove(status({ run: run("Rollback", "Interrupted", { changed: 1 }) })), false);
  assert.equal(hasPagesToMove(status({ canRun: false })), false);
  assert.equal(hasPagesToMove(status({ storefrontReady: false })), false);
});

test("the progress stays within a hundred percent and is zero while the total is unknown", () => {
  assert.equal(progressPercent(run("Move", "Queued")), 0);
  assert.equal(progressPercent({ ...run("Move", "Running"), processedCount: 1, totalCount: 3 }), 33);
  assert.equal(progressPercent({ ...run("Move", "Running"), processedCount: 4, totalCount: 3 }), 100);
});

test("every reason code and outcome has its text in every language", () => {
  const document = { kind: "FilePage", version: "Draft", outcome: "Changed" } as MigrationDocument;
  const added = [{}, { addedHeading: true }, { addedBreadcrumbs: true }, { addedHeading: true, addedBreadcrumbs: true }].map((x) => addedSectionsKey({ ...document, ...x }));
  const outcomes = (["Changed", "Unchanged", "Skipped", "Failed"] as const).flatMap((x) => (["Check", "Move", "Rollback"] as const).map((action) => outcomeKey(x, action)));
  assert.equal(new Set(added).size, 4);
  assert.equal(new Set(outcomes).size, 6);
  assert.equal(reasonKey("write-failed"), "WRITE_FAILED");
  assert.equal(reasonKey("something-new"), "UNKNOWN");

  for (const [code, locale] of Object.entries(locales)) {
    const { MIGRATION } = ("default" in locale ? (locale.default as typeof locale) : locale).SITE_BUILDER;
    for (const reason of [...MIGRATION_REASONS.map(reasonKey), "UNKNOWN"]) assert.ok(MIGRATION.REASON[reason as keyof typeof MIGRATION.REASON], `${code} ${reason}`);
    for (const outcome of outcomes) assert.ok(MIGRATION.OUTCOME[outcome as keyof typeof MIGRATION.OUTCOME], `${code} ${outcome}`);
    for (const key of added) assert.ok(MIGRATION.DOCUMENTS[key as keyof typeof MIGRATION.DOCUMENTS], `${code} ${key}`);
  }
});

test("the migration's sentences are translated, not copied from English", () => {
  const strings = (group: object): string[] => Object.values(group).flatMap((x) => (typeof x === "string" ? [x] : strings(x)));
  const texts = (locale: object) =>
    strings((("default" in locale ? locale.default : locale) as typeof locales.en).SITE_BUILDER.MIGRATION).filter((x) => x.includes(" "));
  const english = new Set(texts(locales.en));

  for (const [code, locale] of Object.entries(locales)) {
    if (code !== "en") assert.deepEqual(texts(locale).filter((x) => english.has(x)), [], code);
  }
});
