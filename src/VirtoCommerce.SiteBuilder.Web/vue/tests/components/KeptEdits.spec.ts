import { beforeEach, describe, expect, it, vi } from "vitest";
import { flushPromises, shallowMount, type VueWrapper } from "@vue/test-utils";
import { defineComponent, h } from "vue";
import { createMemoryHistory, createRouter } from "vue-router";
import type { IBladeToolbar } from "@vc-shell/framework";
import { VcBlade, VcButton } from "@vc-shell/framework/ui";
import SiteBuilderDesigner from "../../src/modules/pages/SiteBuilderDesigner.vue";
import type { Designer } from "../../src/modules/designer/useDesigner";
import { blade, notification, popup, signedIn } from "./support/vcShell";
import { fakePlatform, status, themeFileAnswer, type FakePlatform } from "./support/fakePlatform";

const STORE = "B2B-store";
const GROUP = "/api/site-builder-pages/grouped/g1";
const SAVE = "/api/site-builder/designer/save";
const PAGE = { settings: { type: "settings" }, content: [{ id: "hero-1", type: "hero", title: "Welcome" }] };
const KEPT = `vc-page-designer-unsaved-edits/user-1/${STORE}/page/g1`;
const OFFER = /^You have changes from .+ that weren't saved; this browser tab kept them\. Restore them, or discard them for good\./;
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
  const wrapper = shallowMount(SiteBuilderDesigner, { global: { plugins: [router], stubs: { VcBlade: false, VcPopup: false, VcButton: false } } });
  await flushPromises();
  return { wrapper, designer: (wrapper.vm as unknown as { designer: Designer }).designer };
}

const offer = (wrapper: VueWrapper) => wrapper.find('[role="dialog"][aria-label="Restore unsaved changes?"]');
async function answerOffer(wrapper: VueWrapper, answer: "Restore" | "Discard" | "Esc" | "Close") {
  const dialog = offer(wrapper);
  if (answer === "Esc") await dialog.trigger("keydown", { key: "Escape" });
  else await dialog.findAll("button").find((x) => (x.attributes("aria-label") ?? x.text()) === answer)!.trigger("click");
  await flushPromises();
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
    const { wrapper, designer } = await openPage();

    edit(designer, "Mine");
    await paused();

    expect(kept()?.value).toEqual({ doc: titled("Mine"), eTag: '"v1"', base: PAGE });
    expect(popup.showConfirmation).not.toHaveBeenCalled();
    expect(offer(wrapper).exists()).toBe(false);
  });

  it("are offered when the page opens again, and once restored save against the version they started from", async () => {
    keep(titled("Mine"), '"v1"');

    const { wrapper, designer } = await openPage();

    expect(offer(wrapper).find(".vc-popup__content").text()).toMatch(OFFER);
    expect(offer(wrapper).findAll(".vc-popup__footer button").map((x) => x.text())).toEqual(["Discard", "Restore"]);
    expect(wrapper.findAllComponents(VcButton).find((x) => x.text() === "Restore")!.props("variant")).toBe("primary");
    await answerOffer(wrapper, "Restore");

    expect(offer(wrapper).exists()).toBe(false);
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
    await answerOffer(wrapper, "Restore");

    await save(wrapper);

    expect(savedPage()?.eTag).toBe('"v0"');
    expect(notification.error).toHaveBeenCalledWith(CONFLICT);
    expect(designer.dirty.value).toBe(true);
    expect(kept()?.value).toEqual({ doc: titled("Mine"), eTag: '"v0"', base: PAGE });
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

  it("are deleted only when the user discards them, and the page opens as saved", async () => {
    keep(titled("Mine"), '"v1"');

    const { wrapper, designer } = await openPage();
    await answerOffer(wrapper, "Discard");

    expect(offer(wrapper).exists()).toBe(false);
    expect(heroTitle(designer)).toBe("Welcome");
    expect(designer.dirty.value).toBe(false);
    expect(kept()).toBeNull();
  });

  it.each(["Esc", "Close"] as const)("stay kept when the offer is closed with %s, and are offered again when the page opens again", async (dismissal) => {
    keep(titled("Mine"), '"v1"');

    const first = await openPage();
    await answerOffer(first.wrapper, dismissal);

    expect(offer(first.wrapper).exists()).toBe(false);
    expect(heroTitle(first.designer)).toBe("Welcome");
    expect(first.designer.dirty.value).toBe(false);
    edit(first.designer, "Typed after closing the offer");
    await paused();
    expect(kept()?.value).toEqual({ doc: titled("Mine"), eTag: '"v1"' });
    first.wrapper.unmount();
    expect(kept()?.value).toEqual({ doc: titled("Mine"), eTag: '"v1"' });

    const again = await openPage();
    expect(offer(again.wrapper).find(".vc-popup__content").text()).toMatch(OFFER);
    await answerOffer(again.wrapper, "Restore");
    expect(heroTitle(again.designer)).toBe("Mine");
  });

  it("are not offered to another user", async () => {
    keep(titled("Mine"), '"v1"', `vc-page-designer-unsaved-edits/user-2/${STORE}/page/g1`);
    signedIn.value = { id: "user-1", userName: "admin" };

    const { wrapper, designer } = await openPage();

    expect(offer(wrapper).exists()).toBe(false);
    expect(heroTitle(designer)).toBe("Welcome");
  });

  async function openSharedComponent(info: unknown) {
    platform.on("GET", "/api/site-builder-shared-components/c1", info).on("GET", "/api/site-builder-shared-components/c1/content", "[]");
    blade.param.value = undefined;
    const router = createRouter({ history: createMemoryHistory(), routes: [{ path: "/:any(.*)*", component: { render: () => null } }] });
    await router.push(`/site-builder-draft/site-builder-designer?storeId=${STORE}&sharedComponentId=c1`);
    const wrapper = shallowMount(SiteBuilderDesigner, { global: { plugins: [router], stubs: { VcBlade: false, VcPopup: false, VcButton: false } } });
    await flushPromises();
    return wrapper;
  }

  it.each([
    ["opened", { id: "c1", storeId: STORE, name: "Promo", usageCount: 1 }],
    ["failing to open", status(404, "Not Found")],
  ])("of the theme look are left alone by a shared component's designer %s from the page, and closed", async (_, info) => {
    const look = `vc-page-designer-unsaved-edits/user-1/${STORE}/default/look`;
    const value = { look: { brand: {}, light: { primary: "#112233" }, dark: {} }, eTags: {} };
    sessionStorage.setItem(look, JSON.stringify({ format: 1, savedAt: "2026-12-08T10:15:00.000Z", value }));

    const wrapper = await openSharedComponent(info);

    expect(offer(wrapper).exists()).toBe(false);
    await blade.onBeforeClose.mock.calls[0][0]();
    expect(JSON.parse(sessionStorage.getItem(look)!).value).toEqual(value);
  });

  it("go when the designer closes with them given up, and stay when it is kept open", async () => {
    const { wrapper, designer } = await openPage();
    edit(designer, "Mine");
    await paused();
    const beforeClose = blade.onBeforeClose.mock.calls[0][0];

    popup.confirm = false;
    expect(await beforeClose()).toBe(true);
    expect(kept()).not.toBeNull();

    popup.confirm = true;
    expect(await beforeClose()).toBe(false);
    wrapper.unmount();
    expect(kept()).toBeNull();
  });

  it("are kept again from the next edit when another blade refuses the close they were given up for", async () => {
    const { designer } = await openPage();
    edit(designer, "Mine");
    await paused();

    expect(await blade.onBeforeClose.mock.calls[0][0]()).toBe(false);
    edit(designer, "Mine, still open");
    await paused();

    expect(kept()?.value.doc).toEqual(titled("Mine, still open"));
  });

  it("go when they are discarded, even when the page then fails to load", async () => {
    const { wrapper, designer } = await openPage();
    edit(designer, "Mine");
    await paused();
    platform.on("GET", `${GROUP}/content`, status(500, "Internal Server Error"));

    await (wrapper.findComponent(VcBlade).props("toolbarItems") as IBladeToolbar[]).find((x) => x.id === "discard")!.clickHandler!();
    await flushPromises();
    await paused();

    expect(designer.loadError.value).toBeTruthy();
    expect(kept()).toBeNull();
  });
});

describe("unsaved edits kept in the tab, when another template opens in the designer", () => {
  const SWITCH = "You have unsaved changes. Switch anyway? They'll be lost.";
  const templateKept = (key: string) => `vc-page-designer-unsaved-edits/user-1/${STORE}/themes/default/templates/${key}.json`;
  // Renders the menu as well as the trigger, as an open VcDropdown does.
  const VcDropdown = defineComponent({
    name: "VcDropdown",
    setup: (_, { slots }) => () => h("div", [slots.trigger?.({ isActive: true, toggle: () => undefined }), slots["items-container"]?.({ close: () => undefined })]),
  });

  async function openPageWithTemplates() {
    platform
      .on("GET", `/api/content/themes/${STORE}/search`, [])
      // a template answers once the designer has saved it
      .on("GET", "/api/site-builder/template", (request: { query: Record<string, string> }) => {
        const saved = (platform.to(SAVE, "POST").at(-1)?.body as { themeFiles?: { path: string; content: string }[] } | undefined)?.themeFiles?.find(
          (x) => x.path === request.query.path,
        );
        return saved ? JSON.parse(saved.content) : status(404, "Not Found");
      });
    const router = createRouter({ history: createMemoryHistory(), routes: [{ path: "/:any(.*)*", component: { render: () => null } }] });
    await router.push("/");
    const wrapper = shallowMount(SiteBuilderDesigner, {
      global: { plugins: [router], stubs: { VcBlade: false, TemplateSwitcher: false, VcDropdown, VcPopup: false, VcInput: false, VcButton: false } },
    });
    await flushPromises();
    const designer = (wrapper.vm as unknown as { designer: Designer }).designer;
    // a template is saved against the catalog the storefront preview names
    designer.handshake.value = { hash: "catalog-hash-1", capabilities: [], conditions: [], builtInTemplates: [], paletteTokens: { light: [], dark: [] } };
    edit(designer, "Mine");
    await paused();
    return { wrapper, designer };
  }

  async function createTemplate(wrapper: VueWrapper, name: string) {
    wrapper.findComponent({ name: "TemplateSwitcher" }).vm.$emit("create", "page");
    await flushPromises();
    const dialog = wrapper.find('[role="dialog"][aria-label="New template"]');
    await dialog.find("input").setValue(name);
    await dialog.findAll("button").find((x) => x.text() === "Create")!.trigger("click");
    await flushPromises();
  }

  const confirmations = () => popup.showConfirmation.mock.calls.map(([message]) => message);

  it("go for the page left once the template opens, and those of the template are offered", async () => {
    keep(titled("From before"), '"t0"', templateKept("product"));
    const { wrapper, designer } = await openPageWithTemplates();
    expect(kept()).not.toBeNull();

    wrapper.findComponent({ name: "TemplateSwitcher" }).vm.$emit("open", "product");
    await flushPromises();
    expect(confirmations()).toEqual([SWITCH]);
    expect(offer(wrapper).find(".vc-popup__content").text()).toMatch(OFFER);
    await answerOffer(wrapper, "Restore");

    expect(designer.templateKey.value).toBe("product");
    expect(heroTitle(designer)).toBe("From before");
    expect(kept()).toBeNull();
  });

  it("stay for the page when the new template could not be created", async () => {
    platform.on("POST", SAVE, status(500, "Server Error"));
    const { wrapper } = await openPageWithTemplates();

    await createTemplate(wrapper, "Printers");

    expect(platform.to(SAVE, "POST")).toHaveLength(1);
    expect(confirmations()).toEqual([SWITCH]);
    expect(kept()?.value.doc).toEqual(titled("Mine"));
  });

  it("go for the page once the new template opens, and are kept for the new template from its first edit", async () => {
    const { wrapper, designer } = await openPageWithTemplates();

    await createTemplate(wrapper, "Printers");
    expect(designer.templateKey.value).toBe("page.printers");
    designer.doc.value = { ...designer.doc.value, settings: { ...designer.doc.value.settings, name: "Office printers" } };
    await paused();

    expect(kept()).toBeNull();
    expect(kept(templateKept("page.printers"))?.value.doc.settings).toMatchObject({ name: "Office printers" });
  });
});
