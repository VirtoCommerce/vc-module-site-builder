import { beforeEach, describe, expect, it, vi } from "vitest";
import { defineComponent, ref } from "vue";
import { flushPromises, mount } from "@vue/test-utils";
import { migrationChanged } from "../../src/modules/site-builder/composables/useMigration";
import { useMigrationBanner } from "../../src/modules/site-builder/composables/useMigrationBanner";
import { pagesChanged } from "../../src/modules/site-builder/composables/useSiteBuilderList";
import { usePagesListToolbar } from "../../src/modules/site-builder/composables/usePagesListToolbar";
import useUrlParams from "../../src/modules/site-builder/composables/useStoreParams";
import type { IBladeToolbar } from "@vc-shell/framework";
import { blade, permissions } from "./support/vcShell";
import { fakePlatform, type FakePlatform } from "./support/fakePlatform";

const MIGRATION = "/api/site-builder/migration";
const READY = { canRun: true, storefrontReady: true, run: null };
const lastRun = (action: string, changed: number, state = "Completed", skipped = 0) => ({ ...READY, run: { id: "r1", action, state, totals: { changed, skipped, failed: 0 } } });

let platform: FakePlatform;
const storeId = ref<string | null>("s1");

async function mountHost() {
  const wrapper = mount(
    defineComponent({
      setup() {
        useMigrationBanner(storeId);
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
    ["nothing was ever run", READY, "Pages made in Page Builder may keep"],
    ["the last check found pages", lastRun("Check", 2), "The last check found pages"],
    ["the last check broke off", lastRun("Check", 0, "Interrupted"), "The last check or move did not finish"],
    ["the last move failed", lastRun("Move", 2, "Failed"), "The last check or move did not finish"],
  ])("shows when %s, for one request", async (_case, status, text) => {
    platform.on("GET", MIGRATION, status);

    await mountHost();

    expect(blade.banners).toEqual([expect.objectContaining({ variant: "info", message: expect.stringContaining(text) })]);
    expect(platform.requests.map((x) => [x.path, x.query])).toEqual([[MIGRATION, { storeId: "s1" }]]);
  });

  it.each([
    ["the last check found nothing", lastRun("Check", 0)],
    ["the pages were moved", lastRun("Move", 2)],
    ["the pages were moved except those that stay as they are", lastRun("Move", 2, "Completed", 1)],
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

  it("follows a run that no blade shows, and tells the page list once it ends", async () => {
    vi.useFakeTimers({ toFake: ["setTimeout", "clearTimeout"] });
    const deadline = vi.spyOn(AbortSignal, "timeout").mockImplementation(() => new AbortController().signal);
    try {
      platform.on("GET", MIGRATION, lastRun("Move", 0, "Running"));
      await mountHost();
      expect(blade.banners).toEqual([]);

      const listed = pagesChanged.value;
      platform.on("GET", MIGRATION, lastRun("Move", 2, "Failed"));
      await vi.advanceTimersByTimeAsync(10_000);
      await flushPromises();
      expect(blade.banners).toEqual([expect.objectContaining({ message: expect.stringContaining("did not finish") })]);
      expect(pagesChanged.value).toBe(listed + 1);

      const before = platform.requests.length;
      await vi.advanceTimersByTimeAsync(60_000);
      expect(platform.requests).toHaveLength(before);
    } finally {
      deadline.mockRestore();
      vi.useRealTimers();
    }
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
