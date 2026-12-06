import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { flushPromises, mount, type VueWrapper } from "@vue/test-utils";
import SiteBuilderMigration from "../../src/modules/pages/SiteBuilderMigration.vue";
import { pagesChanged } from "../../src/modules/site-builder/composables/useSiteBuilderList";
import type { MigrationDocument, MigrationRun, MigrationStatus } from "../../src/modules/site-builder/migration";
import { blade, popup } from "./support/vcShell";
import { fakePlatform, status as answer, type FakePlatform } from "./support/fakePlatform";

const MIGRATION = "/api/site-builder/page-settings-migration";
const ROLLBACK = `${MIGRATION}/rollback`;
const DOCUMENTS = `${MIGRATION}/documents`;

let platform: FakePlatform;
let server: MigrationStatus;

const run = (given: Partial<MigrationRun> = {}, totals: Partial<MigrationRun["totals"]> = {}): MigrationRun => ({
  id: "r1",
  action: "Check",
  state: "Completed",
  createdBy: "ann",
  createdDate: "2026-12-01T10:00:00Z",
  finishedDate: "2026-12-01T10:05:00Z",
  processedCount: 5,
  totalCount: 5,
  error: null,
  hasProductTemplate: false,
  totals: { changed: 0, changedPublished: 0, unchanged: 0, skipped: 0, deferred: 0, failed: 0, ...totals },
  ...given,
});
const checked = () => run({}, { changed: 3, changedPublished: 2, unchanged: 1, skipped: 1 });
const queued = (action: MigrationRun["action"], id = "r2") => run({ id, action, state: "Queued", processedCount: 0, totalCount: 0, finishedDate: null });

async function mountBlade() {
  const wrapper = mount(SiteBuilderMigration, { attachTo: document.body });
  await flushPromises();
  return wrapper;
}
const button = (wrapper: VueWrapper, id: string) => wrapper.find(`[data-test-id="${id}"]`);
const isOn = (wrapper: VueWrapper) => ["check", "move", "rollback"].filter((id) => button(wrapper, id).exists() && !button(wrapper, id).attributes("aria-disabled"));
const alerts = (wrapper: VueWrapper) => wrapper.findAll("[role=alert]").map((x) => x.text());
const announced = (wrapper: VueWrapper) => wrapper.find("[aria-live=polite]").text();
const retry = (wrapper: VueWrapper) => wrapper.findAll("button").find((x) => x.text() === "Try again");
const reads = () => platform.to(MIGRATION, "GET").length;
const starts = () => platform.to(MIGRATION, "POST");

async function click(wrapper: VueWrapper, id: string) {
  await button(wrapper, id).trigger("click");
  await flushPromises();
}

async function pass(ms: number) {
  await vi.advanceTimersByTimeAsync(ms);
  await flushPromises();
}

beforeEach(() => {
  vi.useFakeTimers({ toFake: ["setTimeout", "clearTimeout"] });
  // jsdom counts the deadline of a request among the page's timers, unlike a browser.
  vi.spyOn(AbortSignal, "timeout").mockImplementation(() => new AbortController().signal);
  vi.stubGlobal("defineBlade", () => undefined);
  blade.param.value = "s1";
  popup.showConfirmation.mockImplementation(async () => popup.confirm);
  server = { canRun: true, missingPermissions: [], storefrontReady: true, missingSections: [], canRollback: false, run: null };
  platform = fakePlatform()
    .install()
    .on("GET", MIGRATION, () => server)
    .on("GET", DOCUMENTS, { totalCount: 0, results: [] });
});
afterEach(() => {
  vi.useRealTimers();
  vi.restoreAllMocks();
});

describe("what the migration shows", () => {
  it("a skeleton while it loads", async () => {
    let finish = (_: unknown) => {};
    platform.on("GET", MIGRATION, () => new Promise((resolve) => (finish = resolve)));
    const wrapper = await mountBlade();
    expect(wrapper.find(".vc-skeleton").exists()).toBe(true);

    finish(server);
    await flushPromises();

    expect(wrapper.find(".vc-skeleton").exists()).toBe(false);
  });

  it("the error and Try again when the state cannot be loaded, without polling", async () => {
    platform.on("GET", MIGRATION, answer(500));
    const wrapper = await mountBlade();
    expect(alerts(wrapper)).toEqual(["The state of the migration couldn't be loaded."]);
    await pass(60_000);
    expect(reads()).toBe(1);

    platform.on("GET", MIGRATION, () => server);
    await retry(wrapper)!.trigger("click");
    await flushPromises();

    expect(alerts(wrapper)).toEqual([]);
    expect(wrapper.text()).toContain("Start with Check");
    expect(document.activeElement).not.toBe(document.body);
  });

  it("that the access is restricted when the state is refused", async () => {
    platform.on("GET", MIGRATION, answer(403));

    expect(alerts(await mountBlade())).toEqual(["PERMISSION_MESSAGES.ACCESS_RESTRICTED"]);
  });

  it("the missing permissions and no actions to a user who may only read", async () => {
    server = { ...server, canRun: false, missingPermissions: ["builder:update", "builder:publish"], run: checked(), canRollback: true };
    const wrapper = await mountBlade();

    expect(alerts(wrapper)).toContain("You can view the migration but not run it. Missing permissions: builder:update, builder:publish.");
    expect(wrapper.findAll("[data-test-id]")).toEqual([]);
  });

  it("what to do while the storefront is not ready, and reads the state again on Try again", async () => {
    server = { ...server, storefrontReady: false, missingSections: ["breadcrumbs", "page-heading"] };
    const wrapper = await mountBlade();
    expect(alerts(wrapper)[0]).toContain("does not have these sections yet: breadcrumbs, page-heading. Update the storefront, open the designer once");
    expect(isOn(wrapper)).toEqual([]);

    server = { ...server, storefrontReady: true, missingSections: [] };
    await retry(wrapper)!.trigger("click");
    await flushPromises();

    expect(alerts(wrapper)).toEqual([]);
    expect(isOn(wrapper)).toEqual(["check"]);
  });

  it("what the tool does and Check when nothing was ever run", async () => {
    const wrapper = await mountBlade();

    expect(wrapper.text()).toContain("This tool moves them to sections");
    expect(button(wrapper, "check").text()).toBe("Check");
    expect(isOn(wrapper)).toEqual(["check"]);
  });

  it.each([
    ["nothing to move", run({}, { unchanged: 4 }), "There is nothing to move.", ["check"]],
    ["pages to move", checked(), "found pages to move. The move reads every page again", ["check", "move"]],
    ["a check that left pages until they are published", run({}, { unchanged: 2, skipped: 1, deferred: 1 }), "The check found nothing it can move now", ["check"]],
    ["a move", run({ action: "Move" }, { changed: 3 }), "The pages are moved.", ["check", "rollback"]],
    ["a move with skips", run({ action: "Move" }, { changed: 3, skipped: 1 }), "The pages are moved, except for the documents listed first.", ["check", "rollback"]],
    ["a failed move", run({ action: "Move", state: "Failed", error: "Disk full", processedCount: 2 }), "The run failed. Processed: 2 of 5.", ["check", "rollback"]],
    ["an interrupted move", run({ action: "Move", state: "Interrupted", processedCount: 2 }), "The run was interrupted. Processed: 2 of 5.", ["check", "rollback"]],
    ["a rollback", run({ action: "Rollback" }, { changed: 3 }), "The move is rolled back.", ["check"]],
    ["a rollback that left documents", run({ action: "Rollback" }, { changed: 2, skipped: 1 }), "The move is rolled back, except for the documents listed first.", ["check"]],
  ])("the result of %s", async (_case, last, text, on) => {
    server = { ...server, run: last, canRollback: last.action === "Move" };
    const wrapper = await mountBlade();

    expect(wrapper.text()).toContain(text);
    if (last.error) expect(wrapper.text()).toContain(last.error);
    expect(button(wrapper, "check").text()).toBe("Check");
    expect(isOn(wrapper)).toEqual(on);
    await pass(60_000);
    expect(reads()).toBe(1);
  });

  it("every document in one column when the blade is narrow", async () => {
    const size = [{ inlineSize: 320, blockSize: 600 }];
    class FakeResizeObserver {
      constructor(private readonly report: (entries: unknown[]) => void) {}
      observe = () => this.report([{ contentRect: { width: 320, height: 600 }, contentBoxSize: size, borderBoxSize: size }]);
      disconnect = () => undefined;
    }
    vi.stubGlobal("ResizeObserver", FakeResizeObserver);
    const document: MigrationDocument = { kind: "DatabasePage", id: "g1", name: "About", path: "/about", language: "en-US", version: "Published", outcome: "Skipped", reason: "invalid-json" };
    platform.on("GET", DOCUMENTS, { totalCount: 1, results: [document] });
    server = { ...server, run: checked() };
    const wrapper = await mountBlade();

    const name = wrapper.find("[role=row] td").text();

    for (const text of ["About", "/about", "en-US", "Skipped", "The page's content is not valid JSON."]) expect(name).toContain(text);
  });

  it("a warning for a completed run that could not reach everything", async () => {
    server.run = run({ error: "The repository could not be read." });

    expect(alerts(await mountBlade())).toEqual(["The check found nothing it can move now, but some pages could not be read or are waiting to be published. Check again later. The repository could not be read."]);
    expect(announced(await mountBlade())).toBe("");
  });

  it("the totals of the last run, who started it, and the product template that is not moved", async () => {
    server.run = { ...checked(), hasProductTemplate: true };
    const wrapper = await mountBlade();

    expect(wrapper.findAll(".git-card__rows > div").map((x) => x.text())).toEqual(["Will change3", "Published pages among them2", "Unchanged1", "Skipped1", "Failed0"]);
    expect(wrapper.find(".git-card__subtitle").text()).toContain("ann");
    expect(wrapper.text()).toContain("content/templates/product.json");
  });
});

describe("a run in progress", () => {
  it("is polled until it ends, with every action off, and then shows its result", async () => {
    server = { ...server, run: queued("Move"), canRollback: true };
    const wrapper = await mountBlade();
    expect(isOn(wrapper)).toEqual([]);
    expect(announced(wrapper)).toBe("Move: Queued, 0%");
    expect(platform.to(DOCUMENTS)).toEqual([]);

    server.run = { ...queued("Move"), state: "Running", processedCount: 19, totalCount: 50 };
    await pass(2_000);
    expect(wrapper.find("[role=progressbar]").attributes("aria-valuenow")).toBe("38");
    expect(wrapper.text()).toContain("Processed: 19 of 50.");
    expect(announced(wrapper)).toBe("Move: Running, 30%");

    const listed = pagesChanged.value;
    server.run = run({ id: "r2", action: "Move" }, { changed: 50 });
    await pass(2_000);
    expect(wrapper.find("[role=progressbar]").exists()).toBe(false);
    expect(announced(wrapper)).toBe("The pages are moved.");
    expect(platform.to(DOCUMENTS)[0].query).toEqual({ storeId: "s1", runId: "r2", skip: "0", take: "20" });
    expect(pagesChanged.value).toBe(listed + 1);

    const before = reads();
    await pass(60_000);
    expect(reads()).toBe(before);
  });

  it("keeps the last progress when polling fails, backs off, and recovers", async () => {
    server.run = { ...queued("Check"), state: "Running", processedCount: 1, totalCount: 4 };
    const wrapper = await mountBlade();
    platform.on("GET", MIGRATION, () => Promise.reject(new TypeError("Failed to fetch")));

    await pass(2_000);
    expect(alerts(wrapper)).toEqual(["Connection lost, retrying. This is the last known state."]);
    expect(wrapper.text()).toContain("Processed: 1 of 4.");
    expect(reads()).toBe(2);
    await pass(2_000);
    expect(reads()).toBe(2);
    await pass(2_000);
    expect(reads()).toBe(3);
    await pass(300_000);
    const slow = reads();
    await pass(30_000);
    expect(reads()).toBe(slow + 1);

    platform.on("GET", MIGRATION, () => server);
    await pass(30_000);
    expect(alerts(wrapper)).toEqual([]);
    const recovered = reads();
    await pass(2_000);
    expect(reads()).toBe(recovered + 1);
  });

  it("is not polled once the access to it is refused", async () => {
    server.run = queued("Check");
    const wrapper = await mountBlade();
    platform.on("GET", MIGRATION, answer(403));

    await pass(2_000);

    expect(alerts(wrapper)).toEqual(["PERMISSION_MESSAGES.ACCESS_RESTRICTED"]);
    const before = reads();
    await pass(60_000);
    expect(reads()).toBe(before);
  });

  it("shows the server's refusal instead of polling once the store is gone", async () => {
    server.run = queued("Check");
    const wrapper = await mountBlade();
    platform.on("GET", MIGRATION, answer(400, { error: 'Store "s1" does not exist.' }));

    await pass(2_000);

    expect(alerts(wrapper)).toEqual(['Store "s1" does not exist.']);
    expect(retry(wrapper)).toBeDefined();
    const before = reads();
    await pass(60_000);
    expect(reads()).toBe(before);
  });

  it("is not polled after the blade closes, not even by an answer that comes later", async () => {
    server.run = queued("Check");
    const wrapper = await mountBlade();
    let finish = (_: unknown) => {};
    platform.on("GET", MIGRATION, () => new Promise((resolve) => (finish = resolve)));
    await pass(2_000);

    wrapper.unmount();
    finish(server);
    await flushPromises();

    expect(vi.getTimerCount()).toBe(0);
    await pass(60_000);
    expect(reads()).toBe(2);
  });

  it("gives way to the state of another store the blade is moved to", async () => {
    server.run = queued("Check");
    const wrapper = await mountBlade();
    platform.on("GET", MIGRATION, (request) => (request.query.storeId === "s2" ? { ...server, run: null } : server));

    blade.param.value = "s2";
    await flushPromises();

    expect(wrapper.text()).toContain("Start with Check");
    const before = reads();
    await pass(60_000);
    expect(reads()).toBe(before);
  });
});

describe("starting an action", () => {
  it("checks without a confirmation, and once for a double click", async () => {
    platform.on("POST", MIGRATION, () => (server.run = queued("Check")));
    const wrapper = await mountBlade();

    // Past the toolbar, which holds back a second click by itself.
    const [{ clickHandler }] = wrapper.findComponent({ name: "VcBlade" }).props("toolbarItems") as { clickHandler: () => void }[];
    clickHandler();
    clickHandler();
    await flushPromises();

    expect(starts().map((x) => x.query)).toEqual([{ storeId: "s1", dryRun: "true" }]);
    expect(popup.showConfirmation).not.toHaveBeenCalled();
    expect(wrapper.find("[role=progressbar]").exists()).toBe(true);
    expect(isOn(wrapper)).toEqual([]);
  });

  it("moves after a confirmation that names the published pages, and keeps the button to return the focus to", async () => {
    server.run = checked();
    platform.on("POST", MIGRATION, () => (server.run = queued("Move")));
    const wrapper = await mountBlade();
    const opener = button(wrapper, "move").element as HTMLElement;
    opener.focus();

    await click(wrapper, "move");

    expect(popup.showConfirmation).toHaveBeenCalledWith(expect.stringContaining("Published pages that customers see and that will change right away: 2."));
    expect(starts().map((x) => x.query)).toEqual([{ storeId: "s1", dryRun: "false" }]);
    expect(document.activeElement).toBe(opener);
  });

  it("moves nothing when the confirmation is declined", async () => {
    popup.confirm = false;
    server.run = checked();
    const wrapper = await mountBlade();

    await click(wrapper, "move");

    expect(starts()).toEqual([]);
    expect(isOn(wrapper)).toEqual(["check", "move"]);
  });

  it("moves nothing when the blade went to another store while the confirmation was open", async () => {
    server.run = checked();
    let confirm = (_: boolean) => {};
    popup.showConfirmation.mockImplementation(() => new Promise((resolve) => (confirm = resolve)));
    const wrapper = await mountBlade();
    await click(wrapper, "move");

    blade.param.value = "s2";
    await flushPromises();
    confirm(true);
    await flushPromises();

    expect(starts()).toEqual([]);
    expect(isOn(wrapper)).toEqual(["check", "move"]);
  });

  it("rolls back after a confirmation filled by the dry run", async () => {
    server = { ...server, run: run({ action: "Move" }, { changed: 9 }), canRollback: true };
    platform.on("POST", ROLLBACK, (request) =>
      request.query.dryRun === "true" ? { totals: { changed: 8, changedPublished: 4, unchanged: 0, skipped: 1, failed: 0 } } : (server.run = queued("Rollback")),
    );
    const wrapper = await mountBlade();

    await click(wrapper, "rollback");

    const [[message]] = popup.showConfirmation.mock.calls;
    expect(message).toContain("Documents to restore: 8.");
    expect(message).toContain("will change right away: 4.");
    expect(message).toContain("left as they are: 1.");
    expect(platform.to(ROLLBACK).map((x) => x.query.dryRun)).toEqual(["true", "false"]);
    expect(announced(wrapper)).toBe("Rollback: Queued, 0%");
  });

  it("asks for no confirmation when the dry run finds nothing to restore", async () => {
    server = { ...server, run: run({ action: "Move" }, { changed: 1 }), canRollback: true };
    platform.on("POST", ROLLBACK, { totals: { changed: 0, changedPublished: 0, unchanged: 0, skipped: 1, failed: 0 } });
    const wrapper = await mountBlade();

    await click(wrapper, "rollback");

    expect(popup.showConfirmation).not.toHaveBeenCalled();
    expect(wrapper.text()).toContain("There is nothing to roll back");
    expect(announced(wrapper)).toContain("There is nothing to roll back");
    expect(platform.to(ROLLBACK)).toHaveLength(1);
  });

  it("keeps quiet while the dry run is asked, so that a second press does not read the last result out again", async () => {
    server = { ...server, run: run({ action: "Move" }, { changed: 1 }), canRollback: true };
    let answerDryRun = (_: unknown) => {};
    platform.on("POST", ROLLBACK, () => new Promise((resolve) => (answerDryRun = resolve)));
    const wrapper = await mountBlade();
    expect(announced(wrapper)).toBe("The pages are moved.");

    await click(wrapper, "rollback");
    expect(announced(wrapper)).toBe("");

    answerDryRun({ totals: { changed: 0, changedPublished: 0, unchanged: 0, skipped: 1, failed: 0 } });
    await flushPromises();
    expect(announced(wrapper)).toContain("There is nothing to roll back");
  });

  it("shows the run somebody else started in between", async () => {
    const wrapper = await mountBlade();
    platform.on("POST", MIGRATION, () => {
      server.run = { ...queued("Move", "other"), createdBy: "bob" };
      return answer(409, { error: "A run is in progress." });
    });

    await click(wrapper, "check");

    expect(alerts(wrapper)).toEqual(["Your action did not start: another run was already in progress. That run is shown here."]);
    expect(wrapper.find(".git-card__subtitle").text()).toContain("bob");
    expect(isOn(wrapper)).toEqual([]);
    const before = reads();
    await pass(2_000);
    expect(reads()).toBe(before + 1);
  });

  it.each([
    ["the server's reason for a 400", () => answer(400, { error: "Open the designer once." }), "The action did not start: Open the designer once."],
    ["a refusal without a reason", () => answer(403), "The action did not start: PERMISSION_MESSAGES.ACCESS_RESTRICTED"],
    ["a server error", () => answer(500), "The action did not start: 500"],
    ["an unreachable server", () => Promise.reject(new TypeError("Failed to fetch")), "The action did not start: the server couldn't be reached. Check the connection and try again."],
  ])("says %s and stays usable", async (_case, refusal, text) => {
    const wrapper = await mountBlade();
    platform.on("POST", MIGRATION, refusal);

    await click(wrapper, "check");

    expect(alerts(wrapper)).toEqual([text]);
    expect(isOn(wrapper)).toEqual(["check"]);

    platform.on("POST", MIGRATION, () => (server.run = queued("Check")));
    await click(wrapper, "check");
    expect(alerts(wrapper)).toEqual([]);
    expect(wrapper.find("[role=progressbar]").exists()).toBe(true);
  });

  it("shows the run after all when only the answer to its start was lost", async () => {
    server.run = checked();
    const wrapper = await mountBlade();
    platform.on("POST", MIGRATION, () => {
      server.run = queued("Move");
      return Promise.reject(new TypeError("Failed to fetch"));
    });

    await click(wrapper, "move");

    expect(alerts(wrapper)).toEqual([]);
    expect(announced(wrapper)).toBe("Move: Queued, 0%");
  });
});

describe("the documents of a run", () => {
  const document = (given: Partial<MigrationDocument>): MigrationDocument => ({
    kind: "DatabasePage",
    id: "g1",
    name: "About",
    path: "/about",
    language: "en-US",
    version: "Published",
    outcome: "Changed",
    reason: null,
    ...given,
  });
  const rows = (wrapper: VueWrapper) => wrapper.findAll("tr").map((x) => x.findAll("td").map((cell) => cell.text()));

  it("explain each outcome, with a fallback for a reason the screen does not know", async () => {
    server.run = checked();
    platform.on("GET", DOCUMENTS, {
      totalCount: 3,
      results: [
        document({ kind: "FilePage", id: null, name: null, path: "pages/old.page", outcome: "Skipped", reason: "customer-repository" }),
        document({ outcome: "Failed", reason: "brand-new", version: "Draft" }),
        document({ addedHeading: true, reason: "unpublished-draft" }),
      ],
    });

    const shown = rows(await mountBlade());

    expect(shown[0]).toEqual(["pages/old.page", "en-US", "Published", "Skipped", expect.stringContaining("a repository connected by hand")]);
    expect(shown[1]).toEqual(["About/about", "en-US", "Draft", "Failed", "Other reason: brand-new."]);
    expect(shown[2]).toEqual(["About/about", "en-US", "Published", "Will change", expect.stringMatching(/^New section: heading\. An editor has an unpublished draft/)]);
  });

  it("are paged and filtered by the server", async () => {
    server.run = checked();
    platform.on("GET", DOCUMENTS, { totalCount: 45, results: [document({})] });
    const wrapper = await mountBlade();

    wrapper.findComponent({ name: "VcDataTable" }).vm.$emit("pagination-click", 3);
    await flushPromises();
    expect(platform.to(DOCUMENTS).at(-1)!.query).toEqual({ storeId: "s1", runId: "r1", skip: "40", take: "20" });

    const skipped = wrapper.findAll("button[aria-pressed]").find((x) => x.text() === "Skipped")!;
    await skipped.trigger("click");
    await flushPromises();
    expect(platform.to(DOCUMENTS).at(-1)!.query).toEqual({ storeId: "s1", runId: "r1", outcome: "Skipped", skip: "0", take: "20" });
    expect(skipped.attributes("aria-pressed")).toBe("true");
  });

  it("open a database page that still exists in its blade, and nothing else", async () => {
    server.run = checked();
    platform.on("GET", DOCUMENTS, {
      totalCount: 3,
      results: [document({ kind: "FilePage" }), document({ outcome: "Skipped", reason: "document-gone" }), document({ id: "g2" })],
    });
    const wrapper = await mountBlade();

    for (const row of wrapper.findAll("tr")) await row.trigger("click");

    expect(blade.openBlade.mock.calls).toEqual([[{ name: "SiteBuilderPageDetails", param: "g2", options: { storeId: "s1" } }]]);
  });

  it("can be asked for again when they could not be loaded", async () => {
    server.run = checked();
    platform.on("GET", DOCUMENTS, answer(500));
    const wrapper = await mountBlade();
    expect(alerts(wrapper)).toContain("The documents couldn't be loaded.");

    platform.on("GET", DOCUMENTS, { totalCount: 1, results: [document({})] });
    await retry(wrapper)!.trigger("click");
    await flushPromises();

    expect(rows(wrapper)).toHaveLength(1);
  });

  it("say so when there are none", async () => {
    server.run = run();

    expect((await mountBlade()).find("caption").text()).toBe("No documents here.");
  });
});
