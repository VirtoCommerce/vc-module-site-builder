import { beforeEach, describe, expect, it, vi } from "vitest";
import { flushPromises, shallowMount, type VueWrapper } from "@vue/test-utils";
import { createMemoryHistory, createRouter } from "vue-router";
import type { IBladeToolbar } from "@vc-shell/framework";
import { VcBlade } from "@vc-shell/framework/ui";
import SiteBuilderDesigner from "../../src/modules/pages/SiteBuilderDesigner.vue";
import type { Designer } from "../../src/modules/designer/useDesigner";
import { blade, notification, popup, signedIn } from "./support/vcShell";
import { fakePlatform, status, themeFileAnswer, type FakePlatform } from "./support/fakePlatform";

const STORE = "B2B-store";
const GROUP = "/api/site-builder-pages/grouped/g1";
const SAVE = "/api/site-builder/designer/save";
const PAGE = { settings: { type: "settings" }, content: [{ id: "hero-1", type: "hero", title: "Welcome" }] };
const KEPT = `vc-page-designer-unsaved-edits/user-1/${STORE}/page/g1`;
const OFFER = /^You have changes from .+ that weren't saved; this browser tab kept them\. Restore them\? If you don't, they are deleted\.$/;
const CONFLICT = "This page changed while you were editing it. Reopen it to get the latest version; your changes weren't saved.";

let platform: FakePlatform;

beforeEach(() => {
  vi.stubGlobal("defineBlade", () => undefined);
  platform = fakePlatform()
    .on("GET", `/api/stores/${STORE}`, { id: STORE, dynamicProperties: [{ name: "DefaultThemeName", values: [{ value: "default" }] }] })
    .on("GET", GROUP, { id: "g1", storeId: STORE, name: "About", status: "Published" })
    .on("GET", `${GROUP}/content`, { content: JSON.stringify(PAGE), eTag: '"v1"' })
    .on("GET", "/api/site-builder-pages/grouped/publish-status/g1", { published: true, hasChanges: false })
    .on("GET", "/api/site-builder/designer/theme-file", themeFileAnswer({}))
    .on("GET", "/api/site-builder/theme/status", { publication: 3, drafts: [] })
    .on("POST", SAVE, { eTag: '"v2"' })
    .install();
  blade.param.value = "g1";
});

async function openPage() {
  const router = createRouter({ history: createMemoryHistory(), routes: [{ path: "/:any(.*)*", component: { render: () => null } }] });
  await router.push("/");
  const wrapper = shallowMount(SiteBuilderDesigner, { global: { plugins: [router], stubs: { VcBlade: false } } });
  await flushPromises();
  return { wrapper, designer: (wrapper.vm as unknown as { designer: Designer }).designer };
}

const titled = (title: string) => ({ ...PAGE, content: PAGE.content.map((x) => ({ ...x, title })) });
const edit = (designer: Designer, title: string) =>
  (designer.doc.value = { ...designer.doc.value, content: designer.doc.value.content.map((x) => (x.id === "hero-1" ? { ...x, title } : x)) });
const heroTitle = (designer: Designer) => designer.doc.value.content.find((x) => x.id === "hero-1")?.title;
const kept = (key = KEPT) => JSON.parse(sessionStorage.getItem(key) ?? "null") as { savedAt: string; value: { doc: typeof PAGE; eTag?: string } } | null;
const keep = (doc: typeof PAGE, eTag: string, key = KEPT) =>
  sessionStorage.setItem(key, JSON.stringify({ format: 1, savedAt: "2026-12-08T10:15:00.000Z", value: { doc, eTag } }));
const paused = () => new Promise((resolve) => setTimeout(resolve, 350));
const save = async (wrapper: VueWrapper) => {
  await (wrapper.findComponent(VcBlade).props("toolbarItems") as IBladeToolbar[]).find((x) => x.id === "save")!.clickHandler!();
  await flushPromises();
};
const savedPage = () => (platform.to(SAVE, "POST").at(-1)?.body as { page?: { eTag?: string; content?: string } }).page;

describe("unsaved edits kept in the tab", () => {
  it("are kept per user, store and page, with the version they started from, once edits pause", async () => {
    const { designer } = await openPage();

    edit(designer, "Mine");
    await paused();

    expect(kept()?.value).toEqual({ doc: titled("Mine"), eTag: '"v1"' });
    expect(popup.showConfirmation).not.toHaveBeenCalled();
  });

  it("are offered when the page opens again, and once restored save against the version they started from", async () => {
    keep(titled("Mine"), '"v1"');

    const { wrapper, designer } = await openPage();

    expect(popup.showConfirmation).toHaveBeenCalledTimes(1);
    expect(popup.showConfirmation.mock.calls[0][0]).toMatch(OFFER);
    expect(heroTitle(designer)).toBe("Mine");
    expect(designer.dirty.value).toBe(true);

    await save(wrapper);

    expect(savedPage()?.eTag).toBe('"v1"');
    expect(JSON.parse(savedPage()!.content!)).toEqual(titled("Mine"));
    expect(kept()).toBeNull();
  });

  it("are refused as any edit is when the page changed since, and stay kept", async () => {
    keep(titled("Mine"), '"v0"');
    platform.on("POST", SAVE, status(412, "Precondition Failed"));
    const { wrapper, designer } = await openPage();

    await save(wrapper);

    expect(savedPage()?.eTag).toBe('"v0"');
    expect(notification.error).toHaveBeenCalledWith(CONFLICT);
    expect(designer.dirty.value).toBe(true);
    expect(kept()?.value).toEqual({ doc: titled("Mine"), eTag: '"v0"' });
  });

  it("keep what a save that fails sent, at once", async () => {
    platform.on("POST", SAVE, status(500, "Server Error"));
    const { wrapper, designer } = await openPage();
    edit(designer, "Mine");

    await save(wrapper);

    expect(kept()?.value.doc).toEqual(titled("Mine"));
  });

  it("go once a save succeeds", async () => {
    const { wrapper, designer } = await openPage();
    edit(designer, "Mine");
    await paused();

    await save(wrapper);

    expect(kept()).toBeNull();
  });

  it("are deleted when the user declines them, and the page opens as saved", async () => {
    keep(titled("Mine"), '"v1"');
    popup.confirm = false;

    const { designer } = await openPage();

    expect(heroTitle(designer)).toBe("Welcome");
    expect(designer.dirty.value).toBe(false);
    expect(kept()).toBeNull();
  });

  it("are not offered to another user", async () => {
    keep(titled("Mine"), '"v1"', `vc-page-designer-unsaved-edits/user-2/${STORE}/page/g1`);
    signedIn.value = { id: "user-1", userName: "admin" };

    const { designer } = await openPage();

    expect(popup.showConfirmation).not.toHaveBeenCalled();
    expect(heroTitle(designer)).toBe("Welcome");
  });

  it("of the theme look are left alone by a shared component's designer, opened from the page or closed", async () => {
    const look = `vc-page-designer-unsaved-edits/user-1/${STORE}/default/look`;
    const value = { look: { brand: {}, light: { primary: "#112233" }, dark: {} }, eTags: {} };
    sessionStorage.setItem(look, JSON.stringify({ format: 1, savedAt: "2026-12-08T10:15:00.000Z", value }));
    platform
      .on("GET", "/api/site-builder-shared-components/c1", { id: "c1", storeId: STORE, name: "Promo", usageCount: 1 })
      .on("GET", "/api/site-builder-shared-components/c1/content", "[]");
    blade.param.value = undefined;
    const router = createRouter({ history: createMemoryHistory(), routes: [{ path: "/:any(.*)*", component: { render: () => null } }] });
    await router.push(`/site-builder-draft/site-builder-designer?storeId=${STORE}&sharedComponentId=c1`);
    shallowMount(SiteBuilderDesigner, { global: { plugins: [router], stubs: { VcBlade: false } } });
    await flushPromises();

    expect(popup.showConfirmation).not.toHaveBeenCalled();
    expect(await blade.onBeforeClose.mock.calls[0][0]()).toBe(false);
    expect(JSON.parse(sessionStorage.getItem(look)!).value).toEqual(value);
  });

  it("go when the designer closes with them given up, and stay when it is kept open", async () => {
    const { designer } = await openPage();
    edit(designer, "Mine");
    await paused();
    const beforeClose = blade.onBeforeClose.mock.calls[0][0];

    popup.confirm = false;
    expect(await beforeClose()).toBe(true);
    expect(kept()).not.toBeNull();

    popup.confirm = true;
    expect(await beforeClose()).toBe(false);
    expect(kept()).toBeNull();
  });
});
