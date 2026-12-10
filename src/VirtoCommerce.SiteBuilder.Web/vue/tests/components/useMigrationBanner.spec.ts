import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { defineComponent, ref } from "vue";
import { flushPromises, mount } from "@vue/test-utils";
import { migrationChanged } from "../../src/modules/site-builder/composables/useMigration";
import { followMigration } from "../../src/modules/site-builder/composables/useMigration/follower";
import { useMigrationBanner } from "../../src/modules/site-builder/composables/useMigrationBanner";
import { pagesChanged } from "../../src/modules/site-builder/composables/useSiteBuilderList";
import { usePagesListToolbar } from "../../src/modules/site-builder/composables/usePagesListToolbar";
import useUrlParams from "../../src/modules/site-builder/composables/useStoreParams";
import type { IBladeToolbar } from "@vc-shell/framework";
import { blade, permissions } from "./support/vcShell";
import { fakePlatform, type FakePlatform } from "./support/fakePlatform";

const MIGRATION = "/api/site-builder/page-settings-migration";
const READY = { canRun: true, storefrontReady: true, run: null };
const lastRun = (action: string, changed: number, state = "Completed", skipped = 0, id = "r1") => ({ ...READY, run: { id, action, state, totals: { changed, skipped, failed: 0 } } });

let platform: FakePlatform;
const storeId = ref<string | null>("s1");

async function mountHost(store: typeof storeId | string = storeId) {
  const wrapper = mount(
    defineComponent({
      setup() {
        useMigrationBanner(store);
        return () => null;
      },
    }),
  );
  await flushPromises();
  return wrapper;
}

beforeEach(() => {
  platform = fakePlatform().install();
  storeId.value = "s1";
});

describe("the banner about pages to move", () => {
  it.each([
    ["nothing was ever run", READY, "Pages may keep their heading and breadcrumbs"],
    ["the last check found pages", lastRun("Check", 2), "The last check found pages"],
    ["the last check broke off", lastRun("Check", 0, "Interrupted"), "The last check or move did not finish"],
    ["the last move failed", lastRun("Move", 2, "Failed"), "The last check or move did not finish"],
    ["the last move left pages out", lastRun("Move", 2, "Completed", 1), "left some pages out"],
  ])("shows when %s, for one request", async (_case, status, text) => {
    platform.on("GET", MIGRATION, status);

    await mountHost();

    expect(blade.banners).toEqual([expect.objectContaining({ variant: "info", message: expect.stringContaining(text) })]);
    expect(platform.requests.map((x) => [x.path, x.query])).toEqual([[MIGRATION, { storeId: "s1" }]]);
  });

  it.each([
    ["the last check found nothing", lastRun("Check", 0)],
    ["the pages were moved", lastRun("Move", 2)],
    ["the move was rolled back", lastRun("Rollback", 2)],
    ["a rollback broke off", lastRun("Rollback", 2, "Interrupted")],
    ["the storefront is not ready", { ...READY, storefrontReady: false }],
    ["the store refuses the user to run it", { ...READY, canRun: false }],
  ])("stays hidden when %s", async (_case, status) => {
    platform.on("GET", MIGRATION, status);

    await mountHost();

    expect(blade.banners).toEqual([]);
  });

  it("stays hidden when the state cannot be read", async () => {
    await mountHost();

    expect(blade.banners).toEqual([]);
  });

  it.each(["builder:update", "builder:publish"])("asks nothing for a user without %s", async (missing) => {
    permissions.has = (permission) => permission !== missing;

    await mountHost();

    expect(platform.requests).toEqual([]);
  });

  it("opens the migration and checks again once that closes", async () => {
    platform.on("GET", MIGRATION, READY);
    await mountHost();

    blade.banners[0].action?.handler();
    const [[opened]] = blade.openBlade.mock.calls as [[{ name: string; param: string; onClose: () => Promise<void> }]];
    expect(opened).toMatchObject({ name: "SiteBuilderMigration", param: "s1" });
    platform.on("GET", MIGRATION, lastRun("Move", 2));
    await opened.onClose();

    expect(blade.banners).toEqual([]);
  });

  it("follows the runs, the store it is moved to, and goes with its blade", async () => {
    platform.on("GET", MIGRATION, READY);
    const wrapper = await mountHost();

    platform.on("GET", MIGRATION, (request) => (request.query.storeId === "s2" ? READY : lastRun("Move", 2)));
    migrationChanged.value++;
    await flushPromises();
    expect(blade.banners).toEqual([]);

    storeId.value = "s2";
    await flushPromises();
    expect(blade.banners).toHaveLength(1);

    wrapper.unmount();
    expect(blade.banners).toEqual([]);
  });
});

describe("a run that no blade shows", () => {
  const reads = (store = "s1") => platform.requests.filter((x) => x.path === MIGRATION && x.query.storeId === store).length;

  async function pass(ms: number) {
    await vi.advanceTimersByTimeAsync(ms);
    await flushPromises();
  }

  beforeEach(() => {
    vi.useFakeTimers({ toFake: ["setTimeout", "clearTimeout"] });
    vi.spyOn(AbortSignal, "timeout").mockImplementation(() => new AbortController().signal);
  });
  afterEach(() => {
    vi.useRealTimers();
    vi.restoreAllMocks();
  });

  it("is followed until it ends, and the page list is told once", async () => {
    platform.on("GET", MIGRATION, lastRun("Move", 0, "Running"));
    await mountHost();
    expect(blade.banners).toEqual([]);

    const listed = pagesChanged.value;
    platform.on("GET", MIGRATION, lastRun("Move", 2, "Failed"));
    await pass(10_000);
    expect(blade.banners).toEqual([expect.objectContaining({ message: expect.stringContaining("did not finish") })]);
    expect(pagesChanged.value).toBe(listed + 1);

    const before = reads();
    await pass(120_000);
    expect(reads()).toBe(before);
  });

  it("is still followed after a read fails, with a growing pause, and keeps the banner it had", async () => {
    platform.on("GET", MIGRATION, lastRun("Move", 0, "Running"));
    await mountHost();
    platform.on("GET", MIGRATION, () => Promise.reject(new TypeError("Failed to fetch")));

    await pass(10_000);
    expect(reads()).toBe(2);
    await pass(10_000);
    expect(reads()).toBe(2);
    await pass(10_000);
    expect(reads()).toBe(3);

    const listed = pagesChanged.value;
    platform.on("GET", MIGRATION, lastRun("Move", 2, "Interrupted"));
    await pass(40_000);
    expect(blade.banners).toEqual([expect.objectContaining({ message: expect.stringContaining("did not finish") })]);
    expect(pagesChanged.value).toBe(listed + 1);

    platform.on("GET", MIGRATION, () => Promise.reject(new TypeError("Failed to fetch")));
    migrationChanged.value++;
    await flushPromises();
    expect(blade.banners).toHaveLength(1);
  });

  it("tells the page list of a move that ended unseen while another run started", async () => {
    platform.on("GET", MIGRATION, lastRun("Move", 0, "Running"));
    await mountHost();
    const listed = pagesChanged.value;

    platform.on("GET", MIGRATION, lastRun("Check", 0, "Queued", 0, "r2"));
    await pass(10_000);

    expect(pagesChanged.value).toBe(listed + 1);
  });

  it("is read once per store however many lists show it, and not while its blade polls it", async () => {
    platform.on("GET", MIGRATION, lastRun("Check", 0, "Running"));
    await mountHost();
    await mountHost("s1");
    await mountHost("s2");
    expect([reads("s1"), reads("s2")]).toEqual([2, 1]);

    await pass(10_000);
    expect([reads("s1"), reads("s2")]).toEqual([3, 2]);

    const opened = followMigration("s1", "blade");
    await pass(60_000);
    expect(reads("s1")).toBe(3);

    opened.leave();
    await pass(10_000);
    expect(reads("s1")).toBe(4);
  });

  it("is forgotten once nothing shows its store, so that a later list does not take the run for new", async () => {
    platform.on("GET", MIGRATION, lastRun("Move", 0, "Running"));
    const first = await mountHost();
    first.unmount();
    expect(vi.getTimerCount()).toBe(0);

    const listed = pagesChanged.value;
    platform.on("GET", MIGRATION, lastRun("Move", 2));
    await mountHost();

    expect(pagesChanged.value).toBe(listed);
  });
});

describe("the page list's toolbar", () => {
  function toolbar() {
    let items: IBladeToolbar[] = [];
    mount(
      defineComponent({
        setup() {
          items = usePagesListToolbar(null, ref(null)).value;
          return () => null;
        },
      }),
    );
    return items;
  }

  it("opens the migration of the list's store", () => {
    useUrlParams().setStoreId("s1");

    toolbar()
      .find((x) => x.id === "migration")!
      .clickHandler!();

    expect(blade.openBlade).toHaveBeenCalledWith({ name: "SiteBuilderMigration", param: "s1" });
  });

  it.each(["builder:update", "builder:publish"])("has no migration for a user without %s", (missing) => {
    permissions.has = (permission) => permission !== missing;

    expect(toolbar().map((x) => x.id)).toEqual(["add", "refresh", "delete"]);
  });
});
