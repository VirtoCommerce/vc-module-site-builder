import { createHash } from "node:crypto";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { defineComponent, h, nextTick, ref, toValue } from "vue";
import { flushPromises, mount, shallowMount, type VueWrapper } from "@vue/test-utils";
import { createMemoryHistory, createRouter } from "vue-router";
import type { IBladeToolbar } from "@vc-shell/framework";
import { VcBlade } from "@vc-shell/framework/ui";
import SiteBuilderDesigner from "../../src/modules/pages/SiteBuilderDesigner.vue";
import AssetsLibraryContent from "../../src/modules/asset-library/components/AssetsLibraryContent.vue";
import DiscardDialog from "../../src/modules/designer/components/DiscardDialog.vue";
import SaveConflictDialog from "../../src/modules/designer/components/SaveConflictDialog.vue";
import SectionTree from "../../src/modules/designer/components/SectionTree.vue";
import ThemePanel from "../../src/modules/designer/components/ThemePanel.vue";
import VersionHistory from "../../src/modules/designer/components/VersionHistory.vue";
import { pagesChanged, useUrlParams } from "../../src/modules/site-builder/composables";
import { PickAssetKey } from "../../src/modules/designer/types";
import { toClipboard } from "../../src/modules/designer/clipboard";
import type { Designer } from "../../src/modules/designer/useDesigner";
import type { DesignScenes } from "../../src/modules/designer/useDesignScenes";
import type { useTemplateRules } from "../../src/modules/designer/templateRules";
import type { ThemeDesignState } from "../../src/modules/designer/useThemeDesign";
import type { ThemeLookState } from "../../src/modules/designer/useThemeLook";
import { AiAgentServiceKey, BladeStackKey, blade, notification, permissions, popup } from "./support/vcShell";
import { fakePlatform, status, themeETag, themeFileAnswer, type FakePlatform } from "./support/fakePlatform";
import { i18n } from "./support/i18n";

const STORE = "B2B-store";
const GROUP = "/api/site-builder-pages/grouped/g1";
const PAGE = { settings: { type: "settings" }, content: [{ id: "hero-1", type: "hero", title: "Welcome" }] };

beforeEach(() => {
  vi.stubGlobal("defineBlade", () => undefined);
  fakePlatform().install();
});

async function routerAt(address: string) {
  const router = createRouter({ history: createMemoryHistory(), routes: [{ path: "/:any(.*)*", component: { render: () => null } }] });
  await router.push(address);
  return router;
}

// As vc-shell's AI agent service: the panel's state, and the assistant's messages passed on to each listener.
function fakeAgent() {
  const listeners = new Set<(message: { type: string }) => void>();
  return {
    isOpen: ref(true),
    onMessage: (listener: (message: { type: string }) => void) => {
      listeners.add(listener);
      return () => listeners.delete(listener);
    },
    send: (type: string) => listeners.forEach((listener) => listener({ type })),
  };
}

const toolbarItem = (wrapper: VueWrapper, id: string) =>
  (wrapper.findComponent(VcBlade).props("toolbarItems") as IBladeToolbar[]).find((x) => x.id === id)!;

describe("opening the designer", () => {
  it("says the page could not be loaded when its group cannot be read, and stops loading", async () => {
    blade.param.value = "g1";
    fakePlatform().on("GET", GROUP, status(403)).install();

    const wrapper = shallowMount(SiteBuilderDesigner, { global: { stubs: { VcBlade: false } } });
    await flushPromises();

    expect(wrapper.find(".pd-message").text()).toContain("couldn't be loaded");
    expect(wrapper.findComponent(VcBlade).props("loading")).toBe(false);
  });

  it("has nothing to save or discard when the page is gone", async () => {
    blade.param.value = "g1";
    fakePlatform().on("GET", GROUP, status(404)).install();

    const wrapper = shallowMount(SiteBuilderDesigner, { global: { stubs: { VcBlade: false } } });
    await flushPromises();

    expect(wrapper.find(".pd-message").exists()).toBe(true);
    expect(wrapper.findComponent(VcBlade).props("modified")).toBe(false);
    expect(toolbarItem(wrapper, "save").disabled).toBe(true);
    expect(toolbarItem(wrapper, "discard").isVisible).toBe(false);
  });
});

describe("reloading a designer opened by query", () => {
  it("opens the shared component the address names, and keeps it in the blade's query for the next reload", async () => {
    const platform = fakePlatform()
      .on("GET", "/api/site-builder-shared-components/c1", { id: "c1", storeId: STORE, name: "Promo", usageCount: 1 })
      .on("GET", "/api/site-builder-shared-components/c1/content", "[]")
      .install();
    const stack = { updateBladeQuery: vi.fn() };
    const router = await routerAt(`/site-builder-draft/site-builder-designer?storeId=${STORE}&sharedComponentId=c1&sort=name`);

    const wrapper = shallowMount(SiteBuilderDesigner, {
      global: { plugins: [router], provide: { [BladeStackKey]: stack }, stubs: { VcBlade: false } },
    });
    await flushPromises();

    expect(platform.to("/api/site-builder-shared-components/c1")).toHaveLength(1);
    expect(stack.updateBladeQuery).toHaveBeenCalledWith("blade", { storeId: STORE, sharedComponentId: "c1" });
    expect(wrapper.find(".pd").exists()).toBe(true);
  });

  it("reads a file page from the address the shell is still navigating to, as on Back", async () => {
    const stack = { updateBladeQuery: vi.fn() };
    const router = await routerAt("/site-builder-draft");
    // The browser's address has moved on, and the router has not finished its navigation there yet.
    router.options.history.push(`/site-builder-draft/site-builder-designer?storeId=${STORE}&path=about.page&type=pages&cultureName=de-DE&sort=name`);

    shallowMount(SiteBuilderDesigner, { global: { plugins: [router], provide: { [BladeStackKey]: stack }, stubs: { VcBlade: false } } });
    await flushPromises();

    expect(stack.updateBladeQuery).toHaveBeenCalledWith("blade", { storeId: STORE, path: "about.page", type: "pages", cultureName: "de-DE" });
  });

  it("says the page could not be loaded when the address names nothing to open", async () => {
    const router = await routerAt("/site-builder-draft/site-builder-designer");

    const wrapper = shallowMount(SiteBuilderDesigner, { global: { plugins: [router], stubs: { VcBlade: false } } });
    await flushPromises();

    expect(wrapper.find(".pd-message").text()).toContain("couldn't be loaded");
  });
});

describe("full view", () => {
  it("lets go of the window and gives the blade its header back when the page turns out not to be designable", async () => {
    localStorage.setItem("vc-page-designer-full-view", "true");
    blade.param.value = "g1";
    let readGroup!: (group: unknown) => void;
    fakePlatform()
      .on("GET", GROUP, () => new Promise((resolve) => (readGroup = resolve)))
      .install();

    const wrapper = shallowMount(SiteBuilderDesigner, { global: { stubs: { VcBlade: false } } });
    await flushPromises();
    const bladeElement = wrapper.find(".vc-blade");
    expect(bladeElement.classes()).toContain("pd-full-view");
    expect((bladeElement.element as HTMLElement).style.position).toBe("fixed");

    readGroup({ id: "g1", storeId: STORE, name: "Old", status: "Archived" });
    await flushPromises();

    expect(wrapper.find(".pd-message").exists()).toBe(true);
    expect(bladeElement.classes()).not.toContain("pd-full-view");
    expect((bladeElement.element as HTMLElement).style.position).toBe("");
    expect(toolbarItem(wrapper, "full-view").isVisible).toBe(false);
    expect(localStorage.getItem("vc-page-designer-full-view")).toBe("true");
  });
});

describe("the preview", () => {
  const NO_STOREFRONT = "the site has no storefront URL";

  function openPageOn(storefrontUrl: string | null) {
    fakePlatform()
      .on("GET", `/api/stores/${STORE}`, { id: STORE, dynamicProperties: [{ name: "DefaultThemeName", values: [{ value: "default" }] }] })
      .on("GET", GROUP, { id: "g1", storeId: STORE, name: "About", status: "Published" })
      .on("GET", `${GROUP}/content`, { content: JSON.stringify(PAGE), eTag: '"v1"' })
      .on("GET", "/api/site-builder-pages/grouped/publish-status/g1", { published: true, hasChanges: true })
      .on("GET", "/api/site-builder/designer/theme-file", themeFileAnswer({}))
      .on("GET", "/api/site-builder/theme/status", { publication: 3, drafts: [] })
      .on("GET", "/api/site-builder/designer/storefront", { url: storefrontUrl, previewPath: "/designer-preview" })
      .install();
    blade.param.value = "g1";
  }

  it("says the site has no storefront URL when it has none", async () => {
    openPageOn(null);
    const wrapper = shallowMount(SiteBuilderDesigner, { global: { plugins: [await routerAt("/")], stubs: { VcBlade: false } } });
    await flushPromises();

    expect(wrapper.find("iframe").exists()).toBe(false);
    expect(wrapper.text()).toContain(NO_STOREFRONT);
  });

  it("leaves the no-storefront message out once the storefront's preview has connected", async () => {
    openPageOn("https://shop.test");
    const wrapper = shallowMount(SiteBuilderDesigner, {
      attachTo: document.body,
      global: { plugins: [await routerAt("/")], stubs: { VcBlade: false } },
    });
    try {
      await flushPromises();
      const frame = wrapper.find("iframe").element as HTMLIFrameElement;
      const loaded = {
        protocol: 2,
        hash: "0badc0de",
        sections: {},
        blocks: {},
        shared: {},
        objects: {},
        paletteTokens: { light: [], dark: [] },
        capabilities: [],
        conditions: [],
      };

      const data = { source: "preview", type: "loaded", data: loaded };
      window.dispatchEvent(new MessageEvent("message", { source: frame.contentWindow, origin: "https://shop.test", data }));
      await flushPromises();

      await vi.waitFor(() => expect(wrapper.find(".pd__frame-wait").exists()).toBe(false));
      expect(wrapper.text()).not.toContain(NO_STOREFRONT);
    } finally {
      wrapper.unmount();
    }
  });
});

describe("telling open lists the page changed", () => {
  let platform: FakePlatform;

  async function openPage() {
    platform = fakePlatform()
      .on("GET", `/api/stores/${STORE}`, { id: STORE, dynamicProperties: [{ name: "DefaultThemeName", values: [{ value: "default" }] }] })
      .on("GET", GROUP, { id: "g1", storeId: STORE, name: "About", status: "Published" })
      .on("GET", `${GROUP}/content`, { content: JSON.stringify(PAGE), eTag: '"v1"' })
      .on("GET", "/api/site-builder-pages/grouped/publish-status/g1", { published: true, hasChanges: true })
      .on("GET", "/api/site-builder/designer/theme-file", themeFileAnswer({}))
      .on("GET", "/api/site-builder/theme/status", { publication: 3, drafts: [] })
      .on("POST", "/api/site-builder/designer/discard", {})
      .on("GET", "/api/site-builder/history/status", { status: "enabled" })
      .on("POST", "/api/site-builder/history/v7/restore", "")
      .install();
    blade.param.value = "g1";
    const wrapper = shallowMount(SiteBuilderDesigner, { global: { plugins: [await routerAt("/")], stubs: { VcBlade: false } } });
    await flushPromises();
    return wrapper;
  }

  it("does so when the page's draft is discarded", async () => {
    const wrapper = await openPage();
    const before = pagesChanged.value;

    await wrapper.find('[role="toolbar"] [data-test-id="discard"]').trigger("click");
    await flushPromises();
    wrapper.findComponent(DiscardDialog).vm.$emit("discard", { page: true, theme: [] });
    await flushPromises();

    expect(platform.to("/api/site-builder/designer/discard", "POST")).toHaveLength(1);
    expect(pagesChanged.value).toBe(before + 1);
  });

  it("does so when a site version that holds the page is restored", async () => {
    const wrapper = await openPage();
    const before = pagesChanged.value;

    await wrapper.find('[role="toolbar"] [data-test-id="history"]').trigger("click");
    await flushPromises();
    wrapper.findComponent(VersionHistory).vm.$emit("restore", { id: "v7", label: "7", items: ["page:g1"] });
    await flushPromises();

    expect(platform.to("/api/site-builder/history/v7/restore", "POST")).toHaveLength(1);
    expect(pagesChanged.value).toBe(before + 1);
  });
});

describe("Version history while the page has unsaved changes", () => {
  it("tells the panel, saves the changes when the panel's banner asks to, and reloads the panel's versions", async () => {
    const reload = vi.fn(async () => undefined);
    const Panel = defineComponent({
      name: "VersionHistory",
      props: { dirty: Boolean },
      emits: ["save"],
      setup: (_, { expose }) => {
        expose({ reload });
        return () => null;
      },
    });
    const platform = fakePlatform()
      .on("GET", `/api/stores/${STORE}`, { id: STORE, dynamicProperties: [{ name: "DefaultThemeName", values: [{ value: "default" }] }] })
      .on("GET", GROUP, { id: "g1", storeId: STORE, name: "About", status: "Published" })
      .on("GET", `${GROUP}/content`, { content: JSON.stringify(PAGE), eTag: '"v1"' })
      .on("GET", "/api/site-builder-pages/grouped/publish-status/g1", { published: true, hasChanges: true })
      .on("GET", "/api/site-builder/designer/theme-file", themeFileAnswer({}))
      .on("GET", "/api/site-builder/theme/status", { publication: 3, drafts: [] })
      .on("GET", "/api/site-builder/history/status", { status: "enabled" })
      .on("POST", "/api/site-builder/designer/save", { eTag: '"v2"' })
      .install();
    blade.param.value = "g1";
    const wrapper = shallowMount(SiteBuilderDesigner, { global: { plugins: [await routerAt("/")], stubs: { VcBlade: false, VersionHistory: Panel } } });
    await flushPromises();
    const { designer } = wrapper.vm as unknown as { designer: Designer };
    await wrapper.find('[role="toolbar"] [data-test-id="history"]').trigger("click");

    designer.doc.value = { ...designer.doc.value, content: designer.doc.value.content.map((x) => ({ ...x, title: "Mine" })) };
    await flushPromises();
    const panel = wrapper.findComponent(Panel);
    expect(panel.props("dirty")).toBe(true);
    reload.mockClear();

    panel.vm.$emit("save");
    await flushPromises();

    expect(platform.to("/api/site-builder/designer/save", "POST")).toHaveLength(1);
    expect(panel.props("dirty")).toBe(false);
    expect(reload).toHaveBeenCalledTimes(1);
  });

  it("keeps a previewed version's Restore disabled, saying why as the panel's banner does, after the panel closes", async () => {
    fakePlatform()
      .on("GET", `/api/stores/${STORE}`, { id: STORE, dynamicProperties: [{ name: "DefaultThemeName", values: [{ value: "default" }] }] })
      .on("GET", GROUP, { id: "g1", storeId: STORE, name: "About", status: "Published" })
      .on("GET", `${GROUP}/content`, { content: JSON.stringify(PAGE), eTag: '"v1"' })
      .on("GET", "/api/site-builder-pages/grouped/publish-status/g1", { published: true, hasChanges: true })
      .on("GET", "/api/site-builder/designer/theme-file", themeFileAnswer({}))
      .on("GET", "/api/site-builder/theme/status", { publication: 3, drafts: [] })
      .on("GET", "/api/site-builder/history/status", { status: "enabled" })
      .on("GET", "/api/site-builder/history/v7", PAGE)
      .install();
    blade.param.value = "g1";
    const wrapper = shallowMount(SiteBuilderDesigner, { global: { plugins: [await routerAt("/")], stubs: { VcBlade: false } } });
    await flushPromises();
    const { designer } = wrapper.vm as unknown as { designer: Designer };
    designer.doc.value = { ...designer.doc.value, content: designer.doc.value.content.map((x) => ({ ...x, title: "Mine" })) };
    await wrapper.find('[role="toolbar"] [data-test-id="history"]').trigger("click");
    await flushPromises();

    wrapper.findComponent(VersionHistory).vm.$emit("preview", { id: "v7", label: "7", items: ["page:g1"] });
    await flushPromises();
    wrapper.findComponent(VersionHistory).vm.$emit("close");
    await flushPromises();

    expect(wrapper.findComponent(VersionHistory).exists()).toBe(false);
    const restore = wrapper.find('vc-button-stub[icon="lucide-rotate-ccw"]');
    expect(restore.attributes("disabled")).toBe("true");
    expect(restore.attributes("title")).toBe("You have unsaved changes. Save or discard them to restore an earlier version.");
  });

  it("drops only the unsaved changes when the panel's banner discards them, keeping the saved draft", async () => {
    const reload = vi.fn(async () => undefined);
    const Panel = defineComponent({
      name: "VersionHistory",
      props: { dirty: Boolean },
      emits: ["discard-unsaved"],
      setup: (_, { expose }) => {
        expose({ reload });
        return () => null;
      },
    });
    const platform = fakePlatform()
      .on("GET", `/api/stores/${STORE}`, { id: STORE, dynamicProperties: [{ name: "DefaultThemeName", values: [{ value: "default" }] }] })
      .on("GET", GROUP, { id: "g1", storeId: STORE, name: "About", status: "Published" })
      .on("GET", `${GROUP}/content`, { content: JSON.stringify(PAGE), eTag: '"v1"' })
      .on("GET", "/api/site-builder-pages/grouped/publish-status/g1", { published: true, hasChanges: true })
      .on("GET", "/api/site-builder/designer/theme-file", themeFileAnswer({}))
      .on("GET", "/api/site-builder/theme/status", { publication: 3, drafts: [] })
      .on("GET", "/api/site-builder/history/status", { status: "enabled" })
      .on("POST", "/api/site-builder/designer/discard", {})
      .install();
    blade.param.value = "g1";
    const wrapper = shallowMount(SiteBuilderDesigner, { global: { plugins: [await routerAt("/")], stubs: { VcBlade: false, VersionHistory: Panel } } });
    await flushPromises();
    const { designer } = wrapper.vm as unknown as { designer: Designer };
    await wrapper.find('[role="toolbar"] [data-test-id="history"]').trigger("click");
    designer.doc.value = { ...designer.doc.value, content: designer.doc.value.content.map((x) => ({ ...x, title: "Mine" })) };
    await flushPromises();
    popup.showConfirmation.mockClear();

    wrapper.findComponent(Panel).vm.$emit("discard-unsaved");
    await flushPromises();

    expect(popup.showConfirmation.mock.calls.map(([message]) => message)).toEqual([
      "Discard your unsaved changes? The page goes back to how it was last saved.",
    ]);
    expect(wrapper.findComponent(DiscardDialog).exists()).toBe(false);
    expect(platform.to("/api/site-builder/designer/discard", "POST")).toHaveLength(0);
    expect(wrapper.findComponent(Panel).props("dirty")).toBe(false);
    expect(reload).toHaveBeenCalledTimes(1);
  });
});

describe("saving while a style field shows a value out of range", () => {
  const SAVE = "/api/site-builder/designer/save";

  it("saves nothing and names the field, as Ctrl+S leaves the field where it is; once the field is left, Save stores what it shows", async () => {
    const platform = fakePlatform()
      .on("GET", `/api/stores/${STORE}`, { id: STORE, dynamicProperties: [{ name: "DefaultThemeName", values: [{ value: "default" }] }] })
      .on("GET", GROUP, { id: "g1", storeId: STORE, name: "About", status: "Published" })
      .on("GET", `${GROUP}/content`, { content: JSON.stringify(PAGE), eTag: '"v1"' })
      .on("GET", "/api/site-builder-pages/grouped/publish-status/g1", { published: true, hasChanges: true })
      .on("GET", "/api/site-builder/designer/theme-file", themeFileAnswer({}))
      .on("GET", "/api/site-builder/theme/status", { publication: 3, drafts: [] })
      .on("POST", SAVE, { eTag: '"v2"' })
      .install();
    blade.param.value = "g1";
    const wrapper = shallowMount(SiteBuilderDesigner, { global: { plugins: [await routerAt("/")], stubs: { VcBlade: false } } });
    await flushPromises();
    const { designer, look } = wrapper.vm as unknown as { designer: Designer; look: ThemeLookState };
    designer.doc.value = { ...designer.doc.value, content: designer.doc.value.content.map((x) => ({ ...x, title: "Mine" })) };
    // The styles panel's mark while Button radius shows "200px" and its token keeps "20px".
    look.styles.markOutOfRange("Button radius");
    await flushPromises();

    await toolbarItem(wrapper, "save").clickHandler!();
    await flushPromises();

    expect(platform.to(SAVE, "POST")).toHaveLength(0);
    expect(notification.error).toHaveBeenCalledWith("Nothing was saved: Button radius is out of range. Correct or clear it, then save.");

    look.styles.markOutOfRange(undefined);
    await toolbarItem(wrapper, "save").clickHandler!();
    await flushPromises();

    expect(platform.to(SAVE, "POST")).toHaveLength(1);
  });
});

describe("a page the AI assistant saves", () => {
  const CONTENT = `${GROUP}/content`;
  const STATUS = "/api/site-builder-pages/grouped/publish-status/g1";
  const SAVE = "/api/site-builder/designer/save";
  const ASSISTANT_PAGE = { settings: { type: "settings" }, content: [{ id: "hero-1", type: "hero", title: "Spring sale" }] };
  const NOTICE = "The AI assistant changed this page. Your unsaved edits are kept: save to merge them with its changes.";
  let platform: FakePlatform;
  let served: { content: string; eTag: string };
  let agent: ReturnType<typeof fakeAgent>;

  async function openPage() {
    served = { content: JSON.stringify(PAGE), eTag: '"v1"' };
    platform = fakePlatform()
      .on("GET", `/api/stores/${STORE}`, { id: STORE, dynamicProperties: [{ name: "DefaultThemeName", values: [{ value: "default" }] }] })
      .on("GET", GROUP, { id: "g1", storeId: STORE, name: "About", status: "Published" })
      .on("GET", CONTENT, () => served)
      .on("GET", STATUS, { published: true, hasChanges: true })
      .on("GET", "/api/site-builder/designer/theme-file", themeFileAnswer({}))
      .on("GET", "/api/site-builder/theme/status", { publication: 3, drafts: [] })
      .on("POST", SAVE, { eTag: '"v3"' })
      .install();
    blade.param.value = "g1";
    agent = fakeAgent();
    const wrapper = shallowMount(SiteBuilderDesigner, {
      global: { plugins: [await routerAt("/")], provide: { [AiAgentServiceKey]: agent }, stubs: { VcBlade: false } },
    });
    await flushPromises();
    return (wrapper.vm as unknown as { designer: Designer }).designer;
  }

  const assistantSaves = () => (served = { content: JSON.stringify(ASSISTANT_PAGE), eTag: '"v2"' });
  const heroTitle = (designer: Designer) => designer.doc.value.content.find((x) => x.id === "hero-1")?.title;
  const edit = (designer: Designer) =>
    (designer.doc.value = { ...designer.doc.value, content: designer.doc.value.content.map((x) => (x.id === "hero-1" ? { ...x, title: "Mine" } : x)) });
  const savedVersion = () => (platform.to(SAVE, "POST").at(-1)?.body as { page?: { eTag?: string } }).page?.eTag;

  it("reloads a page with no unsaved edits, with its version and publish status, once the assistant says it saved it", async () => {
    const designer = await openPage();
    const before = pagesChanged.value;
    assistantSaves();

    agent.send("RELOAD_BLADE");
    await flushPromises();

    expect(heroTitle(designer)).toBe("Spring sale");
    expect(designer.dirty.value).toBe(false);
    expect(platform.to(STATUS)).toHaveLength(2);
    expect(pagesChanged.value).toBe(before + 1);
    expect(notification.warning).not.toHaveBeenCalled();
    edit(designer);
    await designer.save();
    expect(savedVersion()).toBe('"v2"');
  });

  it("keeps unsaved edits and the version they started from, and says the assistant changed the page", async () => {
    const designer = await openPage();
    edit(designer);
    assistantSaves();

    agent.send("RELOAD_BLADE");
    await flushPromises();

    expect(heroTitle(designer)).toBe("Mine");
    expect(notification.warning).toHaveBeenCalledWith(NOTICE);
    expect(platform.to(STATUS)).toHaveLength(1);
    await designer.save();
    expect(savedVersion()).toBe('"v1"');
  });

  it("does nothing when the page is as it was", async () => {
    const designer = await openPage();

    agent.send("RELOAD_BLADE");
    await flushPromises();

    expect(platform.to(CONTENT)).toHaveLength(2);
    expect(platform.to(STATUS)).toHaveLength(1);
    expect(heroTitle(designer)).toBe("Welcome");
    expect(notification.warning).not.toHaveBeenCalled();
  });

  it("leaves a page alone while it is being saved", async () => {
    const designer = await openPage();
    assistantSaves();
    designer.busy.value = "saving";

    agent.send("RELOAD_BLADE");
    await flushPromises();

    expect(platform.to(CONTENT)).toHaveLength(1);
    expect(heroTitle(designer)).toBe("Welcome");
    expect(notification.warning).not.toHaveBeenCalled();
  });

  it("checks the page when the assistant's panel closes, for an assistant that does not say when it saved", async () => {
    const designer = await openPage();
    assistantSaves();

    agent.isOpen.value = false;
    await flushPromises();

    expect(heroTitle(designer)).toBe("Spring sale");
    expect(platform.to(STATUS)).toHaveLength(2);
  });
});

describe("a Save over a version someone else saved meanwhile", () => {
  const SAVE = "/api/site-builder/designer/save";
  let platform: FakePlatform;

  async function saveMine(refusals: unknown[], onSave?: (wrapper: VueWrapper) => Promise<void>) {
    let mounted: VueWrapper | undefined;
    platform = fakePlatform()
      .on("GET", `/api/stores/${STORE}`, { id: STORE, dynamicProperties: [{ name: "DefaultThemeName", values: [{ value: "default" }] }] })
      .on("GET", GROUP, { id: "g1", storeId: STORE, name: "About", status: "Published" })
      .on("GET", `${GROUP}/content`, { content: JSON.stringify(PAGE), eTag: '"v1"' })
      .on("GET", "/api/site-builder-pages/grouped/publish-status/g1", { published: true, hasChanges: true })
      .on("GET", "/api/site-builder/designer/theme-file", themeFileAnswer({}))
      .on("GET", "/api/site-builder/theme/status", { publication: 3, drafts: [] })
      .on("POST", SAVE, async () => {
        if (mounted) await onSave?.(mounted);
        const conflict = refusals.shift();
        return conflict ? status(412, conflict) : { eTag: '"v3"', merged: true };
      })
      .install();
    blade.param.value = "g1";
    const wrapper = shallowMount(SiteBuilderDesigner, { global: { plugins: [await routerAt("/")], stubs: { VcBlade: false } } });
    mounted = wrapper;
    await flushPromises();
    const designer = (wrapper.vm as unknown as { designer: Designer }).designer;
    designer.doc.value = { ...designer.doc.value, content: designer.doc.value.content.map((x) => (x.id === "hero-1" ? { ...x, title: "Mine" } : x)) };
    await flushPromises();
    await wrapper.find('[role="toolbar"] [data-test-id="save"]').trigger("click");
    await flushPromises();
    return wrapper;
  }

  const told = (changes: unknown[]) => ({ error: "Saved meanwhile", page: { id: "g1", eTag: '"v2"', content: JSON.stringify(PAGE), changes }, themeFiles: [] });
  const saves = () => platform.to(SAVE, "POST").map((x) => x.body as { merge?: boolean; page: { eTag: string } });

  it("merges at once when nothing was changed by both, at the version told, and says what the other side changed", async () => {
    const wrapper = await saveMine([told([{ key: "setting:layout", kind: "setting", id: "layout", theirs: "changed", conflict: false }])]);

    expect(saves().map((x) => [x.merge, x.page.eTag])).toEqual([
      [undefined, '"v1"'],
      [true, '"v2"'],
    ]);
    expect(notification.success).toHaveBeenCalledWith(
      "Someone else saved this meanwhile. Your changes were merged with theirs and saved. They changed: Page setting: Layout",
    );
    expect(wrapper.findComponent(SaveConflictDialog).exists()).toBe(false);
  });

  it("keeps the designer out of reach of the keyboard while the merge is on its way", async () => {
    const inert: (string | undefined)[] = [];
    const wrapper = await saveMine([told([{ key: "setting:layout", kind: "setting", id: "layout", theirs: "changed", conflict: false }])], async (at) => {
      await nextTick();
      inert.push(at.find(".pd").attributes("inert"));
    });

    expect(inert.map((x) => x === "true")).toEqual([false, true]);
    expect(wrapper.find(".pd").attributes("inert")).not.toBe("true");
  });

  it("asks when both changed the same section", async () => {
    const wrapper = await saveMine([told([{ key: "section:hero-1", kind: "section", id: "hero-1", type: "hero", mine: "changed", theirs: "changed", conflict: true }])]);

    expect(saves()).toHaveLength(1);
    expect(wrapper.findComponent(SaveConflictDialog).exists()).toBe(true);
  });
});

describe("the store the lists work on", () => {
  afterEach(() => history.replaceState(null, "", "/"));

  it("goes back to the store in the address, and the lists read again, once the designer of another store's page closes", async () => {
    history.replaceState(null, "", "/?storeId=Other-store");
    const storeContext = useUrlParams();
    storeContext.initUrlParams();
    fakePlatform()
      .on("GET", `/api/stores/${STORE}`, { id: STORE, dynamicProperties: [{ name: "DefaultThemeName", values: [{ value: "default" }] }] })
      .on("GET", GROUP, { id: "g1", storeId: STORE, name: "About", status: "Published" })
      .on("GET", `${GROUP}/content`, { content: JSON.stringify(PAGE), eTag: '"v1"' })
      .on("GET", "/api/site-builder-pages/grouped/publish-status/g1", { published: true, hasChanges: true })
      .on("GET", "/api/site-builder/designer/theme-file", themeFileAnswer({}))
      .on("GET", "/api/site-builder/theme/status", { publication: 3, drafts: [] })
      .install();
    blade.param.value = "g1";
    const wrapper = shallowMount(SiteBuilderDesigner, { global: { plugins: [await routerAt("/")], stubs: { VcBlade: false } } });
    await flushPromises();
    expect(storeContext.storeId.value).toBe(STORE);
    const before = pagesChanged.value;

    wrapper.unmount();

    expect(storeContext.storeId.value).toBe("Other-store");
    expect(pagesChanged.value).toBe(before + 1);
  });
});

describe("saving sections as a shared component", () => {
  it("creates one component when Save is clicked again while the first is on its way", async () => {
    let created!: (component: unknown) => void;
    const platform = fakePlatform()
      .on("GET", `/api/stores/${STORE}`, { id: STORE, dynamicProperties: [{ name: "DefaultThemeName", values: [{ value: "default" }] }] })
      .on("GET", GROUP, { id: "g1", storeId: STORE, name: "About", status: "Published" })
      .on("GET", `${GROUP}/content`, { content: JSON.stringify(PAGE), eTag: '"v1"' })
      .on("GET", "/api/site-builder-pages/grouped/publish-status/g1", { published: true, hasChanges: true })
      .on("GET", "/api/site-builder/designer/theme-file", themeFileAnswer({}))
      .on("GET", "/api/site-builder/theme/status", { publication: 3, drafts: [] })
      .on("POST", "/api/site-builder-shared-components", () => new Promise((resolve) => (created = resolve)))
      .install();
    blade.param.value = "g1";
    const wrapper = shallowMount(SiteBuilderDesigner, {
      global: { plugins: [await routerAt("/")], stubs: { VcBlade: false, VcPopup: false, VcInput: false, VcButton: false } },
    });
    await flushPromises();
    (wrapper.vm as unknown as { designer: { checked: { value: string[] } } }).designer.checked.value = ["hero-1"];
    wrapper.findComponent(SectionTree).vm.$emit("save-shared");
    await flushPromises();
    const dialog = wrapper.find('[role="dialog"]');
    await dialog.find("input").setValue("Promo");
    const save = dialog.findAll("button").find((x) => x.text() === "Save")!;

    await save.trigger("click");
    await save.trigger("click");
    created({ id: "c1", storeId: STORE, name: "Promo" });
    await flushPromises();

    expect(platform.to("/api/site-builder-shared-components", "POST")).toHaveLength(1);
  });
});

describe("picking an asset", () => {
  it("opens the asset library on the types the field asked for", async () => {
    blade.param.value = "g1";
    fakePlatform().on("GET", GROUP, status(403)).install();
    const wrapper = shallowMount(SiteBuilderDesigner, { global: { stubs: { VcBlade: false, VcPopup: false } } });
    await flushPromises();
    // Fields reach the picker only through this injection.
    const pickAsset = (wrapper.vm.$ as unknown as { provides: Record<symbol, (types?: string[]) => Promise<string | undefined>> }).provides[PickAssetKey as symbol];

    void pickAsset([".svg", "image/png"]);
    await flushPromises();

    expect(wrapper.findComponent(AssetsLibraryContent).props()).toMatchObject({ pickable: true, accept: [".svg", "image/png"] });
  });
});

describe("pasting from the clipboard", () => {
  afterEach(() => {
    delete (navigator as { clipboard?: unknown }).clipboard;
  });

  async function pasteWith(readText: () => Promise<string>) {
    Object.defineProperty(navigator, "clipboard", { value: { readText }, configurable: true });
    fakePlatform()
      .on("GET", `/api/stores/${STORE}`, { id: STORE, dynamicProperties: [{ name: "DefaultThemeName", values: [{ value: "default" }] }] })
      .on("GET", GROUP, { id: "g1", storeId: STORE, name: "About", status: "Published" })
      .on("GET", `${GROUP}/content`, { content: JSON.stringify(PAGE), eTag: '"v1"' })
      .on("GET", "/api/site-builder-pages/grouped/publish-status/g1", { published: true, hasChanges: true })
      .on("GET", "/api/site-builder/designer/theme-file", themeFileAnswer({}))
      .on("GET", "/api/site-builder/theme/status", { publication: 3, drafts: [] })
      .install();
    blade.param.value = "g1";
    const wrapper = shallowMount(SiteBuilderDesigner, {
      global: { plugins: [await routerAt("/")], stubs: { VcBlade: false, VcPopup: false, VcTextarea: false } },
    });
    await flushPromises();
    wrapper.findComponent(SectionTree).vm.$emit("paste");
    await flushPromises();
    return wrapper;
  }

  const pasteDialog = (wrapper: VueWrapper) => wrapper.find('[role="dialog"][aria-label="Paste a section or block"]');

  it("asks for the copied content when the browser does not let the page read the clipboard", async () => {
    const wrapper = await pasteWith(() => Promise.reject(new DOMException("denied", "NotAllowedError")));

    expect(pasteDialog(wrapper).exists()).toBe(true);
    expect(notification.error).not.toHaveBeenCalled();
  });

  it("takes a copied section far longer than 1024 characters in the paste dialog", async () => {
    const wrapper = await pasteWith(() => Promise.reject(new DOMException("denied", "NotAllowedError")));

    expect(Number(pasteDialog(wrapper).find("textarea").attributes("maxlength") ?? Infinity)).toBeGreaterThanOrEqual(100_000);
  });

  it.each([
    ["text that is not a copied item", "hello", "The clipboard doesn't hold a copied section or block."],
    ["a copied block with no section selected", toClipboard("block", { id: "b1", type: "button" }), "Select a section to paste a block into."],
  ])("says why it refuses %s, without asking for the clipboard again", async (_, text, message) => {
    const wrapper = await pasteWith(() => Promise.resolve(text));

    expect(notification.error).toHaveBeenCalledWith(message);
    expect(pasteDialog(wrapper).exists()).toBe(false);
  });
});

describe("the template switcher", () => {
const TEMPLATES = "/api/site-builder/theme/templates";
  let platform: FakePlatform;
  // Renders the menu as well as the trigger, as an open VcDropdown does.
  const VcDropdown = defineComponent({
    name: "VcDropdown",
    setup: (_, { slots }) => () => h("div", [slots.trigger?.({ isActive: true, toggle: () => undefined }), slots["items-container"]?.({ close: () => undefined })]),
  });

  async function openWithTemplates(
    answer: unknown,
    stubs: Record<string, boolean> = {},
    templates: Record<string, unknown> = {},
    themeStatus: unknown = { publication: 3, drafts: [] },
    drafts: Record<string, unknown> = templates,
  ) {
    platform = fakePlatform()
      .on("GET", `/api/stores/${STORE}`, { id: STORE, dynamicProperties: [{ name: "DefaultThemeName", values: [{ value: "default" }] }] })
      .on("GET", GROUP, { id: "g1", storeId: STORE, name: "About", status: "Published" })
      .on("GET", `${GROUP}/content`, { content: JSON.stringify(PAGE), eTag: '"v1"' })
      .on("GET", "/api/site-builder-pages/grouped/publish-status/g1", { published: true, hasChanges: true })
      .on("GET", "/api/site-builder/designer/theme-file", themeFileAnswer(drafts))
      .on("GET", "/api/site-builder/theme/status", themeStatus)
      .on("GET", TEMPLATES, answer)
      .on("GET", "/api/site-builder/template", (request: { query: Record<string, string> }) => templates[request.query.path] ?? status(404))
      .install();
    blade.param.value = "g1";
    const wrapper = shallowMount(SiteBuilderDesigner, {
      global: { plugins: [await routerAt("/")], stubs: { VcBlade: false, TemplateSwitcher: false, VcDropdown, ...stubs } },
    });
    await flushPromises();
    return wrapper;
  }

  const items = (wrapper: VueWrapper) => wrapper.findAll('.pd-switch [role="menuitemradio"]').map((x) => x.text());

  it("lists the theme's alternate templates next to the default ones, with no notice", async () => {
    const wrapper = await openWithTemplates([{ key: "product.printers" }]);

    expect(items(wrapper)).toContain("Printers");
    expect(wrapper.find(".pd-switch__notice").exists()).toBe(false);
  });

  it("names an alternate template as its file names it, and by its key when the file names none", async () => {
    const wrapper = await openWithTemplates([{ key: "product.printers" }, { key: "product.big-scanners" }], {}, {
      "default/templates/product.printers.json": { ...PAGE, settings: { type: "settings", name: "Принтеры и МФУ" } },
      "default/templates/product.big-scanners.json": PAGE,
    });

    expect(items(wrapper)).toContain("Принтеры и МФУ");
    expect(items(wrapper)).toContain("Big scanners");
    expect(items(wrapper)).not.toContain("Printers");
  });

  it("names a template the draft deletes as its published file names it", async () => {
    const path = "templates/product.printers.json";
    const wrapper = await openWithTemplates(
      [{ key: "product.printers" }],
      {},
      { [`default/${path}`]: { ...PAGE, settings: { type: "settings", name: "Принтеры и МФУ" } } },
      { publication: 3, drafts: [path], deletedDrafts: [path] },
      {},
    );

    expect(items(wrapper)).not.toContain("Принтеры и МФУ");
    expect(wrapper.find(".pd-switch__item--deleted").text()).toContain("Принтеры и МФУ");
    expect(wrapper.find(".pd-switch__row--deleted button").attributes("aria-label")).toContain("Принтеры и МФУ");
  });

  it("says the unsaved edits of the open template go with it when it is deleted", async () => {
    popup.confirm = false;
    const wrapper = await openWithTemplates([{ key: "product.printers" }], {}, { "default/templates/product.printers.json": PAGE });
    const switcher = wrapper.findComponent({ name: "TemplateSwitcher" });
    switcher.vm.$emit("open", "product.printers");
    await flushPromises();
    const { designer } = wrapper.vm as unknown as { designer: Designer };
    designer.doc.value = { ...designer.doc.value, content: designer.doc.value.content.map((x) => ({ ...x, title: "Mine" })) };
    await flushPromises();

    switcher.vm.$emit("delete", "product.printers");
    await flushPromises();

    expect(popup.showConfirmation).toHaveBeenLastCalledWith(
      "Delete the Printers template? The site keeps using it until you publish the theme, and you can bring it back until then. Your unsaved changes will be discarded too.",
    );
    expect(platform.to("/api/site-builder/theme/template", "DELETE")).toHaveLength(0);
  });

  describe("deleting a template", () => {
    const PATH = "templates/product.printers.json";
    const FILE = `default/${PATH}`;
    const TEMPLATE = "/api/site-builder/theme/template";

    const openPrinters = () => openWithTemplates([{ key: "product.printers" }], {}, { [FILE]: PAGE });
    const switcher = (wrapper: VueWrapper) => wrapper.findComponent({ name: "TemplateSwitcher" });
    const designerOf = (wrapper: VueWrapper) => (wrapper.vm as unknown as { designer: Designer }).designer;
    async function emit(wrapper: VueWrapper, event: string, key: string) {
      switcher(wrapper).vm.$emit(event, key);
      await flushPromises();
    }

    it("deletes a published template with the version read before asking, and lists it as deleted until the theme is published", async () => {
      const wrapper = await openPrinters();
      let deleted = false;
      platform
        .on("DELETE", TEMPLATE, () => {
          deleted = true;
          return { key: "product.printers", path: FILE, published: true };
        })
        .on("GET", "/api/site-builder/theme/status", () => (deleted ? { publication: 3, drafts: [PATH], deletedDrafts: [PATH] } : { publication: 3, drafts: [] }));

      await emit(wrapper, "delete", "product.printers");

      expect(platform.to(TEMPLATE, "DELETE").map((x) => x.query)).toEqual([{ storeId: STORE, key: "product.printers", eTag: themeETag(FILE) }]);
      expect(notification.success).toHaveBeenCalledWith("The Printers template is deleted. It leaves the site when you publish the theme.");
      expect(items(wrapper)).not.toContain("Printers");
      expect(wrapper.find(".pd-switch__item--deleted").text()).toContain("Printers");
    });

    it("drops a template never published from the list at once", async () => {
      const wrapper = await openPrinters();
      platform.on("DELETE", TEMPLATE, { key: "product.printers", path: FILE, published: false });

      await emit(wrapper, "delete", "product.printers");

      expect(notification.success).toHaveBeenCalledWith("The Printers template is deleted.");
      expect(items(wrapper)).not.toContain("Printers");
      expect(wrapper.find(".pd-switch__item--deleted").exists()).toBe(false);
    });

    it("deletes the open template with the version the editor shows, and opens the default one", async () => {
      const wrapper = await openPrinters();
      await emit(wrapper, "open", "product.printers");
      // Saved elsewhere since it was opened.
      platform
        .on("GET", "/api/site-builder/designer/theme-file", (request: { query: Record<string, string> }) => ({
          ...themeFileAnswer({ [FILE]: PAGE })(request as never),
          eTag: '"theirs"',
        }))
        .on("DELETE", TEMPLATE, { key: "product.printers", path: FILE, published: true });

      await emit(wrapper, "delete", "product.printers");

      expect(platform.to(TEMPLATE, "DELETE").map((x) => x.query.eTag)).toEqual([themeETag(FILE)]);
      expect(designerOf(wrapper).templateKey.value).toBe("product");
    });

    it("lists the rules and pages that keep a template in use, and keeps it", async () => {
      const wrapper = await openPrinters();
      platform.on(
        "DELETE",
        TEMPLATE,
        status(409, {
          error: "The template is in use",
          references: [
            { kind: "page", id: "g2", name: "Spring sale", permalink: "/spring", cultureName: "en-US", published: true },
            { kind: "rule", id: "r1", pageType: "product", position: 2 },
          ],
        }),
      );

      await emit(wrapper, "delete", "product.printers");

      const [message, options] = notification.error.mock.lastCall!;
      const shown = mount({ render: () => message });
      expect(shown.find("p").text()).toBe("The Printers template can't be deleted while these use it:");
      expect(shown.findAll("li").map((x) => x.text())).toEqual(["Template rule 2", "Page Spring sale (/spring, en-US)"]);
      expect(options).toEqual({ timeout: false });
      expect(items(wrapper)).toContain("Printers");
    });

    it("reads the open template again when it changed in the meantime, keeping the rule edits, and deletes the new version next", async () => {
      const wrapper = await openPrinters();
      await emit(wrapper, "open", "product.printers");
      const designer = designerOf(wrapper);
      const { rules } = wrapper.vm as unknown as { rules: ReturnType<typeof useTemplateRules> };
      designer.doc.value = { ...designer.doc.value, content: designer.doc.value.content.map((x) => ({ ...x, title: "Mine" })) };
      rules.rules.value = { ...rules.rules.value, product: [{ id: "printers", template: "product.printers" }] };
      await flushPromises();
      platform
        .on("GET", "/api/site-builder/designer/theme-file", (request: { query: Record<string, string> }) => ({
          ...themeFileAnswer({ [FILE]: { ...PAGE, content: [{ id: "hero-1", type: "hero", title: "Theirs" }] } })(request as never),
          ...(request.query.path === FILE && { eTag: '"theirs"' }),
        }))
        .on("DELETE", TEMPLATE, status(412));

      await emit(wrapper, "delete", "product.printers");

      expect(notification.error).toHaveBeenCalledWith(
        "The Printers template changed in the meantime, so it wasn't deleted, and your unsaved changes to it were discarded. Delete it again to delete the new version.",
      );
      expect(designer.templateKey.value).toBe("product.printers");
      expect(designer.doc.value.content[0]).toMatchObject({ title: "Theirs" });
      expect(rules.dirty.value).toBe(true);

      await emit(wrapper, "delete", "product.printers");

      expect(platform.to(TEMPLATE, "DELETE").map((x) => x.query.eTag)).toEqual([themeETag(FILE), '"theirs"']);
    });

    it("says a template that is not open changed in the meantime, and keeps the open one", async () => {
      const wrapper = await openPrinters();
      platform.on("DELETE", TEMPLATE, status(412));

      await emit(wrapper, "delete", "product.printers");

      expect(notification.error).toHaveBeenCalledWith(
        "The Printers template changed in the meantime, so it wasn't deleted. Delete it again to delete the new version.",
      );
      expect(designerOf(wrapper).templateKey.value).toBeUndefined();
      expect(items(wrapper)).toContain("Printers");
    });

    it("brings a deleted template back by discarding its draft", async () => {
      const wrapper = await openWithTemplates([{ key: "product.printers" }], {}, { [FILE]: PAGE }, { publication: 3, drafts: [PATH], deletedDrafts: [PATH] });
      platform.on("POST", "/api/site-builder/designer/discard", "").on("GET", "/api/site-builder/theme/status", { publication: 3, drafts: [] });

      await emit(wrapper, "restore", "product.printers");

      expect(platform.to("/api/site-builder/designer/discard", "POST").map((x) => x.body)).toEqual([{ themeFiles: [FILE] }]);
      expect(notification.success).toHaveBeenCalledWith("The Printers template is back.");
      expect(items(wrapper)).toContain("Printers");
      expect(wrapper.find(".pd-switch__item--deleted").exists()).toBe(false);
    });

    it("opens the page, not a template the draft deletes, that the address names", async () => {
      blade.query.value = { template: "product.printers" };

      const wrapper = await openWithTemplates([{ key: "product.printers" }], {}, { [FILE]: PAGE }, { publication: 3, drafts: [PATH], deletedDrafts: [PATH] });

      expect(designerOf(wrapper).templateKey.value).toBeUndefined();
    });
  });

  it("drops a template the theme's publication removes, published from here or elsewhere", async () => {
    const path = "templates/product.printers.json";
    const wrapper = await openWithTemplates([{ key: "product.printers" }], {}, {}, { publication: 3, drafts: [path], deletedDrafts: [path] });
    const { designer } = wrapper.vm as unknown as { designer: Designer };
    expect(wrapper.find(".pd-switch__item--deleted").exists()).toBe(true);
    platform.on("GET", TEMPLATES, []).on("GET", "/api/site-builder/theme/status", { publication: 4, drafts: [] });

    await designer.refreshThemeStatus();
    await flushPromises();

    expect(wrapper.find(".pd-switch__item--deleted").exists()).toBe(false);
    expect(items(wrapper)).not.toContain("Printers");
  });

  it.each([403, 500])("says why it lists only the default templates when the theme's templates answer %i", async (code) => {
    const wrapper = await openWithTemplates(status(code));

    expect(wrapper.find(".pd-switch__notice").text()).toBe("The theme's templates couldn't be listed.");
    expect(items(wrapper).filter((x) => x === "Default")).toHaveLength(3);
  });

  it("says why a new template's name gives it no file name, and names the file of a long one between words", async () => {
    const wrapper = await openWithTemplates([], { VcPopup: false, VcInput: false });
    wrapper.findComponent({ name: "TemplateSwitcher" }).vm.$emit("create", "page");
    await flushPromises();
    const dialog = wrapper.find('[role="dialog"][aria-label="New template"]');
    const name = dialog.find("input");

    await name.setValue("Принтеры");
    expect(dialog.find('[role="alert"]').text()).toBe("Use Latin letters or digits in the name: the template's file is named after them.");

    await name.setValue("Printers scanners and every other office machine a small business might need to buy");
    expect(dialog.find('[role="alert"]').exists()).toBe(false);
    expect(dialog.find("small").text()).toBe("Saved as default/templates/page.printers-scanners-and-every-other-office-machine-a-small.json");
    expect(Number(name.attributes("maxlength"))).toBeGreaterThan(64);
  });
});

describe("publishing a page at a permalink other pages have", () => {
  const PUBLISHING = "/api/site-builder-pages/grouped/publishing/g1";
  const USAGES = "/api/site-builder-pages/grouped/permalink-usages";
  const OLD = { groupId: "g2", name: "Old about", cultureName: "en-US", conflict: "Certain", canUnpublish: true };
  const ANY_LANGUAGE = { groupId: "g3", name: "About for all", conflict: "Certain", canUnpublish: true };
  let platform: FakePlatform;

  async function openPage(usages: unknown[], refusals: unknown[] = []) {
    platform = fakePlatform()
      .on("GET", `/api/stores/${STORE}`, { id: STORE, dynamicProperties: [{ name: "DefaultThemeName", values: [{ value: "default" }] }] })
      .on("GET", GROUP, { id: "g1", storeId: STORE, name: "About", permalink: "about", cultureName: "en-US", status: "Draft" })
      .on("GET", `${GROUP}/content`, { content: JSON.stringify(PAGE), eTag: '"v1"' })
      .on("GET", "/api/site-builder-pages/grouped/publish-status/g1", { published: false, hasChanges: true })
      .on("GET", "/api/site-builder/designer/theme-file", themeFileAnswer({}))
      .on("GET", "/api/site-builder/theme/status", { publication: 3, drafts: [] })
      .on("POST", USAGES, usages)
      .on("POST", PUBLISHING, () => {
        const conflicts = refusals.shift();
        return conflicts ? status(409, { error: "Pages are published with the same permalink", conflicts }) : "";
      })
      .install();
    blade.param.value = "g1";
    const wrapper = shallowMount(SiteBuilderDesigner, { global: { plugins: [await routerAt("/")], stubs: { VcBlade: false } } });
    await flushPromises();
    return wrapper;
  }

  async function publish(wrapper: VueWrapper) {
    await wrapper.find('[role="toolbar"] [data-test-id="publish"]').trigger("click");
    await flushPromises();
  }

  const publishes = () => platform.to(PUBLISHING, "POST").map((x) => x.query);
  const confirmations = () => popup.showConfirmation.mock.calls.map(([message]) => message);

  it("publishes at once when no other published page has the permalink", async () => {
    const wrapper = await openPage([{ groupId: "g4", name: "About draft", conflict: "None", canUnpublish: true }]);
    const before = pagesChanged.value;

    await publish(wrapper);

    expect(platform.to(USAGES, "POST")[0].body).toMatchObject({ id: "g1", permalink: "about", cultureName: "en-US" });
    expect(confirmations()).toEqual([]);
    expect(publishes()).toEqual([{ publish: "true" }]);
    expect(pagesChanged.value).toBe(before + 1);
  });

  it("asks to unpublish the pages it would replace, naming each with its language, and unpublishes them in the same publish", async () => {
    const wrapper = await openPage([OLD, ANY_LANGUAGE]);

    await publish(wrapper);

    expect(confirmations()).toEqual([
      'Already published at this permalink for the same visitors: "Old about" (en-US), "About for all". Unpublish them and publish this page?',
    ]);
    expect(publishes()).toEqual([{ publish: "true", unpublishConflicting: "true" }]);
  });

  it("asks before publishing over a page it meets for some visitors or dates only, and publishes nothing when declined", async () => {
    popup.confirm = false;
    const wrapper = await openPage([{ ...OLD, conflict: "Possible" }]);

    await publish(wrapper);

    expect(confirmations()).toEqual([
      'Also published at this permalink for some of the same visitors or dates: "Old about" (en-US). Where both pages apply, the one published last is shown. Publish anyway?',
    ]);
    expect(publishes()).toEqual([]);
  });

  it("offers to unpublish a page published after the check, and publishes again unpublishing it", async () => {
    const wrapper = await openPage([], [[OLD]]);
    const before = pagesChanged.value;

    await publish(wrapper);

    expect(confirmations()).toEqual([
      'Already published at this permalink for the same visitors: "Old about" (en-US). Unpublish them and publish this page?',
    ]);
    expect(publishes()).toEqual([{ publish: "true" }, { publish: "true", unpublishConflicting: "true" }]);
    expect(notification.error).not.toHaveBeenCalled();
    expect(pagesChanged.value).toBe(before + 1);
  });

  it("publishes nothing more and keeps Publish when the editor keeps the other page", async () => {
    popup.confirm = false;
    const wrapper = await openPage([], [[OLD]]);

    await publish(wrapper);

    expect(confirmations()).toHaveLength(1);
    expect(publishes()).toEqual([{ publish: "true" }]);
    expect(notification.error).not.toHaveBeenCalled();
    expect(toolbarItem(wrapper, "publish").disabled).toBe(false);
  });

  it("says the other page has changes to resolve first, and offers no unpublishing", async () => {
    const wrapper = await openPage([], [[{ ...OLD, canUnpublish: false }]]);

    await publish(wrapper);

    expect(confirmations()).toEqual([]);
    expect(publishes()).toEqual([{ publish: "true" }]);
    expect(notification.error).toHaveBeenCalledWith(
      'Already published at this permalink for the same visitors: "Old about" (en-US). They have unpublished changes, so publish or discard those changes first.',
    );
  });
});

describe("the theme's custom section types", () => {
  const TEMPLATES = "/api/site-builder/theme/templates";
  const CUSTOM_SECTIONS = "/api/site-builder/theme/custom-sections";
  const HERO = { format: 1, name: { "en-US": "Hero", "de-DE": "Held" }, schema: { settings: [{ id: "title", type: "string" }] }, template: "<section></section>", css: "" };
  const PROMO = { ...HERO, name: "Promo" };
  const FILES: Record<string, unknown> = { "default/custom-sections/custom-hero.json": HERO, "default/custom-sections/custom-promo.json": PROMO };
  const LISTED = ["custom-hero", "custom-promo"];
  let platform: FakePlatform;
  // The designer also reads the store's current catalog when it opens, which names no hash.
  const catalogChecks = () => platform.to("/api/site-builder/catalog").filter((x) => x.query.hash);
  // A change of the draft goes to the preview once changes pause for 120 ms.
  const draftSent = async () => {
    await flushPromises();
    await vi.advanceTimersByTimeAsync(150);
    await flushPromises();
  };

  beforeEach(() => vi.useFakeTimers({ toFake: ["setTimeout", "clearTimeout", "Date"] }));
  afterEach(() => vi.useRealTimers());

  async function openPage(
    drafts: string[],
    {
      agent,
      listed = () => LISTED,
      publication = 3,
      shared = false,
      stored = () => status(404),
      files = {},
    }: {
      agent?: ReturnType<typeof fakeAgent>;
      listed?: () => unknown;
      publication?: number | null;
      shared?: boolean;
      stored?: () => unknown;
      files?: Record<string, unknown>;
    } = {},
  ) {
    const live: Record<string, unknown> = { ...FILES, ...files };
    const templates = Object.keys(files).filter((path) => path.startsWith("default/templates/"));
    platform = fakePlatform()
      .on("GET", `/api/stores/${STORE}`, { id: STORE, dynamicProperties: [{ name: "DefaultThemeName", values: [{ value: "default" }] }] })
      .on("GET", GROUP, { id: "g1", storeId: STORE, name: "About", status: "Published" })
      .on("GET", `${GROUP}/content`, { content: JSON.stringify(PAGE), eTag: '"v1"' })
      .on("GET", "/api/site-builder-shared-components/c1", { id: "c1", storeId: STORE, name: "Promo", usageCount: 1 })
      .on("GET", "/api/site-builder-shared-components/c1/content", "[]")
      .on("GET", "/api/site-builder-pages/grouped/publish-status/g1", { published: true, hasChanges: true })
      .on("GET", "/api/site-builder/designer/theme-file", themeFileAnswer(FILES))
      .on("GET", "/api/site-builder/template", (request: { query: Record<string, string> }) => (request.query.path in live ? live[request.query.path] : status(404)))
      .on("GET", "/api/site-builder/theme/status", { publication, drafts })
      .on("GET", "/api/site-builder/designer/storefront", { url: "https://shop.test", previewPath: "/designer-preview", assetsBaseUrl: "https://cdn.test/assets/" })
      .on("GET", "/api/site-builder/catalog", (request: { query: Record<string, string> }) => (request.query.hash ? {} : stored()))
      .on("GET", CUSTOM_SECTIONS, () => listed())
      .on("GET", TEMPLATES, templates.map((path) => ({ key: path.split("/").at(-1)?.replace(/\.json$/, "") })))
      .install();
    if (!shared) blade.param.value = "g1";
    const router = await routerAt(shared ? `/site-builder-draft/site-builder-designer?storeId=${STORE}&sharedComponentId=c1` : "/");
    const provide = agent ? { [AiAgentServiceKey]: agent } : {};
    const wrapper = shallowMount(SiteBuilderDesigner, { attachTo: document.body, global: { plugins: [router], provide, stubs: { VcBlade: false } } });
    await flushPromises();
    const frame = wrapper.find("iframe").element as HTMLIFrameElement;
    const posted = vi.spyOn(frame.contentWindow!, "postMessage");
    const fromPreview = async (type: string, data: unknown) => {
      window.dispatchEvent(new MessageEvent("message", { source: frame.contentWindow, origin: "https://shop.test", data: { source: "preview", type, data } }));
      await flushPromises();
    };
    const sendLoaded = (hash: string, sections: Record<string, unknown> = {}, extra: Record<string, unknown> = {}) =>
      fromPreview("loaded", { protocol: 2, hash, sections, blocks: {}, shared: {}, objects: {}, paletteTokens: { light: [], dark: [] }, capabilities: [], conditions: [], ...extra });
    const renders = () => posted.mock.calls.filter(([message]) => (message as { type: string }).type === "render").length;
    // crypto.subtle answers the catalog's SHA-256 after the promises flushPromises waits for, so the handshake may go out later.
    const load = async (hash: string, sections: Record<string, unknown> = {}, extra: Record<string, unknown> = {}) => {
      const sent = renders();
      await sendLoaded(hash, sections, extra);
      await vi.waitFor(() => expect(renders()).toBeGreaterThan(sent));
    };
    const lastDraft = () =>
      posted.mock.calls
        .map(([message]) => message as { type: string; theme?: Record<string, unknown> })
        .filter((x) => x.type === "draft")
        .at(-1);
    const lastRender = () =>
      posted.mock.calls
        .map(([message]) => message as { type: string; selection?: unknown })
        .filter((x) => x.type === "render")
        .at(-1);
    const notice = () => wrapper.findComponent(SectionTree).props("customSectionsNotice");
    return {
      load,
      sendLoaded,
      resolved: (data: unknown) => fromPreview("resolved", data),
      themeBuilt: (data: unknown) => fromPreview("themeBuilt", data),
      frameLoaded: () => frame.dispatchEvent(new Event("load")),
      lastDraft,
      lastRender,
      notice,
      wrapper,
      posted,
      designer: (wrapper.vm as unknown as { designer: Designer }).designer,
    };
  }

  it("go to the preview in the draft, each as last saved, once one of them has a draft", async () => {
    const page = await openPage(["custom-sections/custom-hero.json"]);

    await page.load("0badc0de");

    expect(page.lastDraft()?.theme?.customSections).toEqual({ "custom-hero": HERO, "custom-promo": PROMO });
  });

  it("replace the picker's types when the storefront sends loaded again with a new set, each named in the admin's language and listed once", async () => {
    const page = await openPage([]);
    platform.on("PUT", "/api/site-builder/catalog", "");
    // Hashes no other test loads: the designer remembers the catalogs the server has for as long as it runs.
    await page.load("c0ffee01", { text: { name: "Text" }, "custom-old": { name: "Old", custom: true, settings: [] } });
    const sections = { text: { name: "Text" }, "custom-hero": { name: { "de-DE": "Held", "en-US": "Hero" }, custom: true, settings: [] } };

    await page.load("c0ffee02", sections);
    await page.load("c0ffee02", sections);

    expect(page.designer.sectionTypes.value.map((x) => [x.type, x.schema.name])).toEqual([
      ["custom-hero", "Hero"],
      ["text", "Text"],
    ]);
    // the second set replaces the current catalog, so it goes up once without asking whether the server has it
    expect(catalogChecks()).toHaveLength(1);
    expect(platform.to("/api/site-builder/catalog", "PUT").map((x) => (x.body as { hash: string }).hash)).toEqual(["c0ffee02"]);
  });

  it("leave the preview where the user scrolled it, and the template it reported, when a type change sends loaded again", async () => {
    const page = await openPage([]);
    page.designer.selection.value = { kind: "section", id: "hero-1" };
    await page.load("c0ffee04");
    await page.resolved({ url: "/about", pageType: "page", template: "page", ruleId: null, rules: { template: "page", ruleId: null }, overriddenByWhiteLabeling: [] });
    const templateNote = () => page.designer.extraPageFields.value.find((x) => x.id === "template")?.info;
    const reported = templateNote();
    expect(page.lastRender()?.selection).toEqual({ sectionId: "hero-1", scroll: true });

    await page.load("c0ffee05", { "custom-hero": { name: "Hero", custom: true, settings: [] } });

    expect(page.lastRender()?.selection).toEqual({ sectionId: "hero-1", scroll: false });
    expect(templateNote()).toBe(reported);

    page.frameLoaded();
    await page.load("c0ffee05", { "custom-hero": { name: "Hero", custom: true, settings: [] } });

    expect(page.lastRender()?.selection).toEqual({ sectionId: "hero-1", scroll: true });
    expect(templateNote()).not.toBe(reported);
  });

  it("upload the storefront's catalog as it sent it, its built-in texts per language and its kit included, but without the custom types, which the server reads from the theme", async () => {
    const page = await openPage([]);
    platform.on("GET", "/api/site-builder/catalog", status(404)).on("PUT", "/api/site-builder/catalog", "");
    const sections = {
      banner: { name: { "en-US": "Banner", "de-DE": "Banner-Bereich" }, settings: [] },
      "custom-hero": { name: { "en-US": "Hero", "de-DE": "Held" }, custom: true, settings: [] },
    };
    const kit = { tags: { "vc-button": { attributes: { label: { type: "string" } } } }, behaviors: { inview: { options: {} } } };

    await page.load("c0ffee03", sections, { kit });

    const [upload] = platform.to("/api/site-builder/catalog", "PUT");
    expect(upload.body).toMatchObject({ hash: "c0ffee03", kit });
    expect(upload.body.sections).toEqual({ banner: sections.banner });
    expect(page.designer.schemas.value.sections.banner.name).toBe("Banner");
    expect(page.designer.schemas.value.sections["custom-hero"].name).toBe("Hero");
    const sha = createHash("sha256").update(JSON.stringify(upload.body), "utf8").digest("hex");
    expect(platform.to("/api/site-builder/catalog", "GET").at(-1)?.query.hash).toBe(sha);
    expect(page.designer.handshake.value?.hash).toBe(sha);
  });

  it("show the built-in names in the admin's language, and again when it changes", async () => {
    const page = await openPage([]);
    await page.load("c0ffee08", { banner: { name: { "en-US": "Banner", "de-DE": "Banner-Bereich" }, settings: [] } });
    expect(page.designer.schemas.value.sections.banner.name).toBe("Banner");

    i18n.global.locale.value = "de";
    await flushPromises();

    expect(page.designer.schemas.value.sections.banner.name).toBe("Banner-Bereich");
  });

  it("have no catalog hash until the catalog is checked, and take the one loaded last, sent once an earlier check answers", async () => {
    const page = await openPage([]);
    let answerEarlier = () => {};
    platform.on("GET", "/api/site-builder/catalog", () => new Promise((resolve) => (answerEarlier = () => resolve({}))));
    await page.sendLoaded("c0ffee06", { text: { name: "Text" } });
    await vi.waitFor(() => expect(catalogChecks()).toHaveLength(1));
    expect(page.designer.handshake.value?.hash).toBeUndefined();
    platform.on("GET", "/api/site-builder/catalog", {}).on("PUT", "/api/site-builder/catalog", "");
    await page.sendLoaded("c0ffee07", { hero: { name: "Hero" } });
    expect(catalogChecks()).toHaveLength(1);

    answerEarlier();

    // the server has the earlier one, so the later one replaces it as the current one
    await vi.waitFor(() => expect(platform.to("/api/site-builder/catalog", "PUT").map((x) => (x.body as { hash: string }).hash)).toEqual(["c0ffee07"]));
    const [earlier] = catalogChecks().map((x) => x.query.hash);
    await vi.waitFor(() => expect(page.designer.handshake.value?.hash).toBeDefined());
    expect(page.designer.handshake.value?.hash).not.toBe(earlier);
  });

  it("are told apart from the other types the storefront lacks by the preview's catalog, not by the one stored, which replaces it", async () => {
    const stored = { hash: "0ld", sections: { text: { name: "Text" } }, blocks: {}, shared: {}, objects: {}, paletteTokens: { light: [], dark: [] } };
    const page = await openPage([], { stored: () => stored });
    platform.on("PUT", "/api/site-builder/catalog", "");

    expect(page.designer.schemas.value.sections.text).toEqual({ name: "Text" });
    expect(page.designer.sectionGap("sample-plugin-promo")).toBe("notInStorefront");
    expect(page.designer.sectionGap("custom-promo")).toBeUndefined();

    await page.load("c0ffee08", { hero: { name: "Hero" } });

    expect(page.designer.schemas.value.sections).not.toHaveProperty("text");
    expect(page.designer.sectionGap("text")).toBe("notInStorefront");
    expect(page.designer.sectionGap("custom-promo")).toBe("missing");
  });

  it("leave nothing known to be missing until the preview loads when the store has no catalog stored", async () => {
    const page = await openPage([]);

    expect(Object.keys(page.designer.schemas.value.sections)).toEqual([]);
    expect(page.designer.sectionGap("sample-plugin-promo")).toBeUndefined();
  });

  it("make the preview's catalog the store's current one again when it is not the one stored, though the server has it", async () => {
    const stored = { hash: "0ld", sections: { text: { name: "Text" } }, blocks: {}, shared: {}, objects: {}, paletteTokens: { light: [], dark: [] } };
    const page = await openPage([], { stored: () => stored });
    platform.on("PUT", "/api/site-builder/catalog", "");

    await page.load("c0ffee0a", { hero: { name: "Hero" } });
    await page.load("c0ffee0a", { hero: { name: "Hero" } });

    expect(platform.to("/api/site-builder/catalog", "PUT").map((x) => (x.body as { hash: string }).hash)).toEqual(["c0ffee0a"]);
    expect(catalogChecks()).toEqual([]);
  });

  it("try again on the next load to make the preview's catalog the store's current one when the upload fails", async () => {
    const warn = vi.spyOn(console, "warn").mockImplementation(() => undefined);
    const stored = { hash: "0ld", sections: { text: { name: "Text" } }, blocks: {}, shared: {}, objects: {}, paletteTokens: { light: [], dark: [] } };
    const page = await openPage([], { stored: () => stored });
    let failures = 1;
    platform.on("PUT", "/api/site-builder/catalog", () => (failures-- > 0 ? status(500) : ""));

    await page.load("c0ffee0f", { hero: { name: "Hero" } });
    await page.load("c0ffee0f", { hero: { name: "Hero" } });
    await page.load("c0ffee0f", { hero: { name: "Hero" } });

    expect(platform.to("/api/site-builder/catalog", "PUT").map((x) => (x.body as { hash: string }).hash)).toEqual(["c0ffee0f", "c0ffee0f"]);
    expect(catalogChecks()).toEqual([]);
    warn.mockRestore();
  });

  it("send up no catalog the server has when the preview's is the one stored", async () => {
    const stored = { hash: "c0ffee0b", sections: { hero: { name: "Hero" } }, blocks: {}, shared: {}, objects: {}, paletteTokens: { light: [], dark: [] } };
    const page = await openPage([], { stored: () => stored });

    await page.load("c0ffee0b", { hero: { name: "Hero" } });

    expect(platform.to("/api/site-builder/catalog", "PUT")).toEqual([]);
    expect(catalogChecks()).toHaveLength(1);
  });

  it("make the preview's catalog the store's current one again when the stored catalog answers after the preview loaded", async () => {
    let answerStored = (_: unknown) => {};
    const page = await openPage([], { stored: () => new Promise((resolve) => (answerStored = resolve)) });
    platform.on("PUT", "/api/site-builder/catalog", "");
    const uploaded = () => platform.to("/api/site-builder/catalog", "PUT").map((x) => (x.body as { hash: string }).hash);

    await page.load("c0ffee0d", { hero: { name: "Hero" } });
    expect(uploaded()).toEqual([]);
    answerStored({ hash: "0ld", sections: { text: { name: "Text" } }, blocks: {}, shared: {}, objects: {} });
    await vi.waitFor(() => expect(uploaded()).toEqual(["c0ffee0d"]));
    await page.load("c0ffee0d", { hero: { name: "Hero" } });

    expect(uploaded()).toEqual(["c0ffee0d"]);
    expect(page.designer.schemas.value.sections).not.toHaveProperty("text");
  });

  it("make the preview's catalog the store's current one when the stored catalog answers while the server is asked for it", async () => {
    let answerStored = (_: unknown) => {};
    const page = await openPage([], { stored: () => new Promise((resolve) => (answerStored = resolve)) });
    let answerCheck = () => {};
    platform.on("GET", "/api/site-builder/catalog", () => new Promise((resolve) => (answerCheck = () => resolve({})))).on("PUT", "/api/site-builder/catalog", "");
    const uploaded = () => platform.to("/api/site-builder/catalog", "PUT").map((x) => (x.body as { hash: string }).hash);

    await page.sendLoaded("c0ffee15", { hero: { name: "Hero" } });
    await vi.waitFor(() => expect(catalogChecks()).toHaveLength(1));
    answerStored({ hash: "0ld", sections: { text: { name: "Text" } }, blocks: {}, shared: {}, objects: {} });
    await flushPromises();
    answerCheck();

    await vi.waitFor(() => expect(uploaded()).toEqual(["c0ffee15"]));
  });

  it("make the last loaded catalog the store's current one when it comes while an earlier one is going up", async () => {
    const stored = { hash: "c0ffee13", sections: { text: { name: "Text" } }, blocks: {}, shared: {}, objects: {}, paletteTokens: { light: [], dark: [] } };
    const page = await openPage([], { stored: () => stored });
    let release = () => {};
    let held = true;
    platform.on("PUT", "/api/site-builder/catalog", () => (held ? new Promise((resolve) => (release = () => resolve(""))) : ""));
    const uploaded = () => platform.to("/api/site-builder/catalog", "PUT").map((x) => (x.body as { hash: string }).hash);

    await page.sendLoaded("c0ffee12", { text: { name: "Text" } });
    await vi.waitFor(() => expect(uploaded()).toEqual(["c0ffee12"]));
    await page.sendLoaded("c0ffee13", { text: { name: "Text" }, "sample-plugin-promo": { name: "Promo" } });
    held = false;
    release();

    await vi.waitFor(() => expect(uploaded()).toEqual(["c0ffee12", "c0ffee13"]));
  });

  it("start a template with no theme file from the preview's catalog, not from the one stored", async () => {
    const product = (id: string, type: string) => ({ product: { name: "Product", default: { settings: {}, content: [{ id, type }] } } });
    const stored = { hash: "0ld", sections: { text: { name: "Text" } }, blocks: {}, shared: {}, objects: {}, templates: product("text-1", "text"), paletteTokens: { light: [], dark: [] } };
    const page = await openPage([], { stored: () => stored });
    platform.on("PUT", "/api/site-builder/catalog", "");

    await page.designer.open({ storeId: STORE, theme: "default", type: "themes", path: "default/templates/product.json" });
    await flushPromises();
    await page.load("c0ffee14", { "product-info": { name: "Product info" } }, { templates: product("info-1", "product-info") });

    expect(page.designer.templateIsNew.value).toBe(true);
    expect(page.designer.doc.value.content.map((x) => x.id)).toEqual(["info-1"]);
  });

  it("leave out of a new template the sections and blocks it copies from the base one whose type the storefront lacks", async () => {
    const page = await openPage([]);
    const BASE = {
      settings: {},
      content: [
        { id: "plugin-1", type: "sample-plugin-promo" },
        { id: "hero-t", type: "hero", blocks: [{ id: "link-1", type: "link" }, { id: "badge-1", type: "sample-plugin-badge" }] },
        { id: "info-1", type: "product-info" },
      ],
    };
    platform
      .on("GET", "/api/site-builder/template", (request: { query: Record<string, string> }) =>
        request.query.path === "default/templates/product.json" ? BASE : request.query.path in FILES ? FILES[request.query.path] : status(404),
      )
      .on("POST", "/api/site-builder/designer/save", {});
    await page.load("c0ffee0e", { hero: { name: "Hero" }, "product-info": { name: "Product info" } }, { blocks: { link: { name: "Link" } } });
    const vm = page.wrapper.vm as unknown as { creating?: { type: string; name: string }; createTemplate: () => Promise<void> };

    vm.creating = { type: "product", name: "Printers" };
    await vm.createTemplate();

    const saved = platform.to("/api/site-builder/designer/save", "POST").map((x) => (x.body as { themeFiles: { path: string; content: string }[] }).themeFiles[0]);
    expect(saved.map((x) => x.path)).toEqual(["default/templates/product.printers.json"]);
    const content = JSON.parse(saved[0].content).content as { id: string; blocks?: { id: string }[] }[];
    expect(content.map((x) => [x.id, x.blocks?.map((b) => b.id)])).toEqual([
      ["hero-t", ["link-1"]],
      ["info-1", undefined],
    ]);
  });

  it("leave nothing known to be missing while the stored catalog is still loading, and keep the preview's over one stored late", async () => {
    let answerStored = (_: unknown) => {};
    const late = await openPage([], { stored: () => new Promise((resolve) => (answerStored = resolve)) });
    platform.on("PUT", "/api/site-builder/catalog", "");

    expect(Object.keys(late.designer.schemas.value.sections)).toEqual([]);
    expect(late.designer.sectionGap("sample-plugin-promo")).toBeUndefined();

    await late.load("c0ffee09", { hero: { name: "Hero" } });
    answerStored({ hash: "0ld", sections: { text: { name: "Text" } }, blocks: {}, shared: {}, objects: {} });
    await flushPromises();

    expect(late.designer.schemas.value.sections).toHaveProperty("hero");
    expect(late.designer.schemas.value.sections).not.toHaveProperty("text");
  });

  it("are read again when the AI assistant creates one without placing it", async () => {
    const agent = fakeAgent();
    const page = await openPage([], { agent });
    await page.load("0badc0de");
    const NEW = { ...HERO, name: "New" };
    platform
      .on("GET", "/api/site-builder/theme/status", { publication: 3, drafts: ["custom-sections/custom-new.json"] })
      .on("GET", "/api/site-builder/designer/theme-file", themeFileAnswer({ ...FILES, "default/custom-sections/custom-new.json": NEW }));

    agent.send("RELOAD_BLADE");
    await draftSent();

    expect(page.lastDraft()?.theme?.customSections).toEqual({ "custom-hero": HERO, "custom-promo": PROMO, "custom-new": NEW });
  });

  it("keep the later read when an earlier one answers last", async () => {
    const HERO_PATH = "default/custom-sections/custom-hero.json";
    const page = await openPage(["custom-sections/custom-hero.json"]);
    await page.load("0badc0de");
    let answerEarlier = () => {};
    const earlier = new Promise<void>((resolve) => (answerEarlier = resolve));
    const files = themeFileAnswer(FILES);
    let heroReads = 0;
    platform.on("GET", "/api/site-builder/designer/theme-file", async (request: { query: Record<string, string> }) => {
      if (request.query.path !== HERO_PATH) return files(request as never);
      if (++heroReads > 1) return themeFileAnswer({ [HERO_PATH]: { ...HERO, name: "Later" } })(request as never);
      await earlier;
      return themeFileAnswer({ [HERO_PATH]: { ...HERO, name: "Earlier" } })(request as never);
    });

    // each status read is a new status, so each reads the drafted types again
    for (let i = 0; i < 2; i++) {
      await page.designer.refreshThemeStatus();
      await flushPromises();
    }
    answerEarlier();
    await draftSent();

    expect(heroReads).toBe(2);
    expect((page.lastDraft()?.theme?.customSections as Record<string, { name: string }>)["custom-hero"].name).toBe("Later");
  });

  it.each([
    ["can't be read", () => status(500)],
    ["is not JSON", (request: { query: Record<string, string> }) => ({ path: request.query.path, content: '{ "format": 1,', eTag: '"v2"' })],
  ])("go without a type whose file %s, and with the others", async (_, answer) => {
    const page = await openPage(["custom-sections/custom-hero.json"]);
    await page.load("0badc0de");
    platform.on("GET", "/api/site-builder/designer/theme-file", answer);

    await page.designer.refreshThemeStatus();
    await draftSent();

    expect(page.lastDraft()?.theme?.customSections).toEqual({ "custom-promo": PROMO });
    expect(page.notice()).toBeUndefined();
  });

  it("mark a section of a type the theme lacks as soon as they are read, before the preview names its catalog", async () => {
    const page = await openPage([]);

    expect(page.designer.sectionGap("custom-gone")).toBe("missing");
    expect(page.designer.sectionGap("custom-hero")).toBeUndefined();
  });

  it("do not mark a listed type as missing when its file could not be read", async () => {
    const page = await openPage([], { listed: () => [...LISTED, "custom-broken"], files: { "default/custom-sections/custom-broken.json": status(500) } });

    expect(page.designer.sectionGap("custom-broken")).toBeUndefined();
    expect(page.designer.sectionGap("custom-gone")).toBe("missing");
  });

  it("say in the picker why they show as published while the theme's types may not be listed, until a listing succeeds", async () => {
    const page = await openPage([], { listed: () => status(500) });
    await page.load("0badc0de");

    expect(page.notice()).toBe("Custom sections are shown as published: the theme's custom sections couldn't be listed.");
    expect(page.lastDraft()?.theme).not.toHaveProperty("customSections");

    platform.on("GET", CUSTOM_SECTIONS, ["custom-hero"]);
    await page.designer.refreshThemeStatus();
    await draftSent();

    expect(page.notice()).toBeUndefined();
    expect(page.lastDraft()?.theme?.customSections).toEqual({ "custom-hero": HERO });
  });

  it("reload the preview once a publication makes them live, as its snapshot is the one it started with", async () => {
    const page = await openPage(["custom-sections/custom-hero.json"]);
    await page.load("0badc0de");
    const reloads = vi.spyOn(HTMLIFrameElement.prototype, "src", "set");
    platform.on("GET", "/api/site-builder/theme/status", { publication: 4, drafts: [] });

    await page.designer.refreshThemeStatus();
    await flushPromises();
    await page.designer.refreshThemeStatus();
    await flushPromises();

    expect(reloads).toHaveBeenCalledTimes(1);
    reloads.mockRestore();
  });

  it("reload the preview after the theme's first publication too", async () => {
    const page = await openPage(["custom-sections/custom-hero.json"], { publication: null });
    await page.load("0badc0de");
    const reloads = vi.spyOn(HTMLIFrameElement.prototype, "src", "set");
    platform.on("GET", "/api/site-builder/theme/status", { publication: 1, drafts: [] });

    await page.designer.refreshThemeStatus();
    await flushPromises();

    expect(reloads).toHaveBeenCalledTimes(1);
    reloads.mockRestore();
  });

  it("go to the preview of a shared component too, which may place them, with no template", async () => {
    const page = await openPage(["custom-sections/custom-hero.json", "templates/product.json"], { shared: true });

    await page.load("0badc0de");

    expect(page.lastDraft()?.theme?.customSections).toEqual({ "custom-hero": HERO, "custom-promo": PROMO });
    expect(page.lastDraft()?.theme).not.toHaveProperty("templates");
    expect(platform.to(TEMPLATES)).toEqual([]);
  });

  it("go with the asset library's base, which a store never published has in no snapshot", async () => {
    const page = await openPage([]);

    await page.load("0badc0de");

    expect(page.lastDraft()?.theme?.assetsBaseUrl).toBe("https://cdn.test/assets/");
  });

  it("go to the preview though none has a draft, listed and read once per publication", async () => {
    const page = await openPage(["templates/product.json"], { listed: () => ["custom-hero", "custom-promo"] });
    await page.load("0badc0de");

    await page.designer.refreshThemeStatus();
    await draftSent();

    expect(page.lastDraft()?.theme?.customSections).toEqual({ "custom-hero": HERO, "custom-promo": PROMO });
    expect(platform.to(CUSTOM_SECTIONS)).toHaveLength(1);
    expect(platform.to("/api/site-builder/template").filter((x) => x.query.path.startsWith("default/custom-sections/"))).toHaveLength(2);
  });

  it("go without a type never published once Discard deletes it, which is not read again", async () => {
    const NEW_PATH = "default/custom-sections/custom-new.json";
    const page = await openPage(["custom-sections/custom-new.json"], { listed: () => [...LISTED, "custom-new"] });
    platform
      .on("GET", "/api/site-builder/theme/status", { publication: 3, drafts: ["custom-sections/custom-new.json"], newDrafts: ["custom-sections/custom-new.json"] })
      .on("GET", "/api/site-builder/designer/theme-file", themeFileAnswer({ ...FILES, [NEW_PATH]: { ...HERO, name: "New" } }))
      .on("POST", "/api/site-builder/designer/discard", {});
    await page.designer.refreshThemeStatus();
    await page.load("0badc0de");
    await draftSent();
    expect(Object.keys(page.lastDraft()?.theme?.customSections ?? {})).toContain("custom-new");

    platform.on("GET", "/api/site-builder/theme/status", { publication: 3, drafts: [] }).on("GET", "/api/site-builder/designer/theme-file", themeFileAnswer(FILES));
    await page.wrapper.find('[role="toolbar"] [data-test-id="discard"]').trigger("click");
    await flushPromises();
    page.wrapper.findComponent(DiscardDialog).vm.$emit("discard", { page: false, theme: ["custom-new"] });
    await draftSent();

    expect(platform.to("/api/site-builder/designer/discard", "POST")[0].body).toEqual({ themeFiles: [NEW_PATH] });
    expect(page.lastDraft()?.theme?.customSections).toEqual({ "custom-hero": HERO, "custom-promo": PROMO });
    expect(platform.to("/api/site-builder/template").filter((x) => x.query.path === NEW_PATH)).toEqual([]);
  });

  it("go to the preview without the templates while none has a draft, though each is read for its name", async () => {
    const PRINTERS = "default/templates/product.printers.json";
    const page = await openPage(["custom-sections/custom-hero.json"], { files: { [PRINTERS]: { ...PAGE, settings: { type: "settings", name: "Printers" } } } });

    await page.load("0badc0de", {}, { capabilities: ["templates"] });

    expect(platform.to("/api/site-builder/template").filter((x) => x.query.path === PRINTERS)).toHaveLength(1);
    expect(page.lastDraft()?.theme?.customSections).toBeDefined();
    expect(page.lastDraft()?.theme).not.toHaveProperty("templates");
  });

  it("list the templates again once Discard deletes a template never published, which stays open as a new one, not published", async () => {
    const PATH = "default/templates/page.printers.json";
    const page = await openPage([]);
    platform
      .on("GET", "/api/site-builder/theme/status", { publication: 3, drafts: ["templates/page.printers.json"], newDrafts: ["templates/page.printers.json"] })
      .on("GET", "/api/site-builder/designer/theme-file", themeFileAnswer({ ...FILES, [PATH]: PAGE }))
      .on("POST", "/api/site-builder/designer/discard", {});
    await page.designer.open({ storeId: STORE, theme: "default", type: "themes", path: PATH });
    await flushPromises();
    const listings = () => platform.to(TEMPLATES).length;
    const listed = listings();

    platform.on("GET", "/api/site-builder/theme/status", { publication: 3, drafts: [] }).on("GET", "/api/site-builder/designer/theme-file", themeFileAnswer(FILES));
    await page.wrapper.find('[role="toolbar"] [data-test-id="discard"]').trigger("click");
    await flushPromises();
    page.wrapper.findComponent(DiscardDialog).vm.$emit("discard", { page: true, theme: [] });
    await flushPromises();

    expect(platform.to("/api/site-builder/designer/discard", "POST")[0].body).toEqual({ themeFiles: [PATH] });
    expect(listings()).toBe(listed + 1);
    expect(page.designer.file.value?.path).toBe(PATH);
    expect(page.designer.templateIsNew.value).toBe(true);
    expect(page.designer.status.value.published).toBe(false);
  });

  it("are not taken from the publication before when the theme's custom sections cannot be listed after another one", async () => {
    let failing = false;
    const page = await openPage(["custom-sections/custom-hero.json"], { listed: () => (failing ? status(500) : LISTED) });
    await page.load("0badc0de");
    expect(page.designer.customSectionTypes.value).toEqual(["custom-hero", "custom-promo"]);
    expect(page.lastDraft()?.theme?.customSections).toBeDefined();

    failing = true;
    const reloads = vi.spyOn(HTMLIFrameElement.prototype, "src", "set").mockImplementation(() => undefined);
    page.designer.themeStatus.value = { publication: 4, drafts: ["custom-sections/custom-hero.json"], newDrafts: [] };
    await flushPromises();
    page.frameLoaded();
    await page.load("0badc0de");
    reloads.mockRestore();

    expect(page.designer.customSectionTypes.value).toBeUndefined();
    expect(page.lastDraft()?.theme).not.toHaveProperty("customSections");
  });

  it("are left to the published snapshot while the theme has none", async () => {
    const page = await openPage(["templates/product.json"], { listed: () => [] });

    await page.load("0badc0de");

    expect(page.lastDraft()?.theme).not.toHaveProperty("customSections");
  });

  describe("with a design of the theme", () => {
    const DESIGN = { name: "sb-acme", files: { "designs/sb-acme/index.scss": "a{}" }, sourcesHash: "h1", stale: true };
    const THEME = { theme: { frontendVersion: "2.60.0" } };
    const sent = (page: Awaited<ReturnType<typeof openPage>>) => page.posted.mock.calls.map(([message]) => (message as { type: string }).type);

    async function openWithDesign() {
      const page = await openPage([]);
      platform
        .on("GET", "/api/site-builder/theme/designs", { designs: [{ name: "sb-acme", sourcesHash: "h1", deleted: false }], choice: { draft: "sb-acme" }, limit: 20 })
        .on("GET", "/api/site-builder/theme/design/sources", DESIGN)
        .on("GET", "/api/site-builder/history/v7", PAGE);
      await page.designer.refreshThemeStatus();
      await flushPromises();
      await page.load("c0ffee21", {}, THEME);
      expect(sent(page)).toContain("themeSources");
      return page;
    }

    describe("opened in a new tab", () => {
      const PAGE_LINK = "/api/site-builder/preview-auth/page-link";
      const THEME_LINK = "/api/site-builder/preview-auth/theme-link";
      const DESIGNS = "/api/site-builder/theme/designs";

      async function clickPreview(page: Awaited<ReturnType<typeof openPage>>) {
        const tab = { opener: window as unknown, location: { replace: vi.fn() }, close: vi.fn() };
        const open = vi.spyOn(window, "open").mockReturnValue(tab as unknown as Window);
        notification.warning.mockClear();
        notification.error.mockClear();
        await toolbarItem(page.wrapper, "preview").clickHandler!();
        await flushPromises();
        open.mockRestore();
        return tab;
      }

      it("shows the design open here, in the designer's light or dark, by a link the server signs", async () => {
        const page = await openWithDesign();
        platform
          .on("POST", PAGE_LINK, { pageId: "preview.page", expiresInSeconds: 3600 })
          .on("POST", THEME_LINK, { link: "signed+look", expiresInSeconds: 3600 })
          .on("GET", "/api/site-builder/theme/design/sources", { ...DESIGN, stale: false });
        await page.designer.refreshThemeStatus();
        await flushPromises();
        (page.wrapper.vm as unknown as { colorScheme: string }).colorScheme = "dark";

        const tab = await clickPreview(page);

        expect(tab.location.replace.mock.calls).toEqual([["https://shop.test/designer-preview?pageId=preview.page&themePreview=signed%2Blook&colorScheme=dark"]]);
        expect(platform.to(THEME_LINK, "POST").map((x) => x.body)).toEqual([{ storeId: STORE, name: "sb-acme" }]);
        expect(notification.warning).not.toHaveBeenCalled();
      });

      it("says that the tab shows the published design while the one open here is not built", async () => {
        const page = await openWithDesign();
        platform.on("POST", PAGE_LINK, { pageId: "preview.page" }).on("POST", THEME_LINK, { link: "look" });

        const tab = await clickPreview(page);

        expect(tab.location.replace).toHaveBeenCalledTimes(1);
        expect(notification.warning).toHaveBeenCalledWith(
          "The design open here is not built yet, so the preview shows the published one. Reload the preview once it is built.",
        );
      });

      it("closes with an error rather than show another design when the server signs no link to the look", async () => {
        const page = await openWithDesign();
        platform.on("POST", PAGE_LINK, { pageId: "preview.page" }).on("POST", THEME_LINK, status(500));

        const tab = await clickPreview(page);

        expect(tab.location.replace).not.toHaveBeenCalled();
        expect(tab.close).toHaveBeenCalled();
        expect(notification.error).toHaveBeenCalledWith("The preview could not be opened.");
      });

      it.each([
        ["the design list could not be read", status(500)],
        ["the store shows an own design to customers", { designs: [], choice: { draft: "soft", live: "sb-acme" }, limit: 20 }],
      ])("closes with an error too when %s", async (_, designs) => {
        const page = await openPage([]);
        platform.on("GET", DESIGNS, designs).on("POST", PAGE_LINK, { pageId: "preview.page" }).on("POST", THEME_LINK, status(500));
        await page.designer.refreshThemeStatus();
        await flushPromises();

        const tab = await clickPreview(page);

        expect(tab.location.replace).not.toHaveBeenCalled();
        expect(tab.close).toHaveBeenCalled();
        expect(notification.error).toHaveBeenCalledWith("The preview could not be opened.");
      });

      it.each([
        ["without a word when all of its look is published", [], { draft: "soft", live: "soft" }, false],
        ["without a word when the store never chose a design", ["config/brand.json"], {}, false],
        ["with a warning when its colors have a draft", ["config/palette.json"], {}, true],
        ["with a warning when its styles have a draft", ["config/styles.json"], {}, true],
        ["with a warning when the built-in design open is not the published one", [], { draft: "soft", live: "classic" }, true],
      ])("opens by the ordinary link when the look's cannot be signed in a store with no own design, %s", async (_, drafts, choice, warns) => {
        const page = await openPage(drafts);
        platform.on("GET", DESIGNS, { designs: [], choice, limit: 20 }).on("POST", PAGE_LINK, { pageId: "preview.page" }).on("POST", THEME_LINK, status(500));
        await page.designer.refreshThemeStatus();
        await flushPromises();

        const tab = await clickPreview(page);

        expect(tab.location.replace.mock.calls).toEqual([["https://shop.test/designer-preview?pageId=preview.page"]]);
        expect(tab.close).not.toHaveBeenCalled();
        expect(notification.error).not.toHaveBeenCalled();
        expect(notification.warning.mock.calls.map(([text]) => text)).toEqual(
          warns ? ["The saved design, colors and styles could not be passed to the preview, so it shows the published ones."] : [],
        );
      });

      it("takes the look to the page a template is shown on, which has no page id to sign", async () => {
        localStorage.setItem("vc-page-designer-preview-with", JSON.stringify({ [`${STORE}:product`]: { id: "p1", name: "Printer" } }));
        const page = await openWithDesign();
        platform.on("POST", THEME_LINK, { link: "look" });
        await page.designer.open({ storeId: STORE, theme: "default", type: "themes", path: "default/templates/product.json" });
        await flushPromises();

        const tab = await clickPreview(page);
        localStorage.removeItem("vc-page-designer-preview-with");

        const [[href]] = tab.location.replace.mock.calls;
        expect(new URL(href).pathname).toContain("p1");
        expect(new URL(href).searchParams.get("themePreview")).toBe("look");
        expect(platform.to(PAGE_LINK, "POST")).toEqual([]);
      });

      describe("of a page kept in Git", () => {
        async function openGitPage() {
          const page = await openWithDesign();
          platform.on("GET", "/api/site-builder/settings", { history: {} }).on("GET", "/api/site-builder/template", PAGE);
          await page.designer.open({ storeId: STORE, theme: "default", type: "pages", path: "about.page" });
          await flushPromises();
          expect(page.designer.gitFlow.value).toBe(true);
          return page;
        }

        it("takes the look to the platform's preview, which passes it on to the storefront", async () => {
          const page = await openGitPage();
          platform.on("POST", THEME_LINK, { link: "signed+look" });

          const tab = await clickPreview(page);

          const [[href]] = tab.location.replace.mock.calls;
          const url = new URL(href);
          expect(url.origin + url.pathname).toBe(`${window.location.origin}/api/site-builder/git/preview`);
          expect(Object.fromEntries(url.searchParams)).toMatchObject({ storeId: STORE, path: "about.page", themePreview: "signed+look", colorScheme: "light" });
          expect(platform.to(PAGE_LINK, "POST")).toEqual([]);
        });

        it("closes with an error when the server signs no link to the look", async () => {
          const page = await openGitPage();
          platform.on("POST", THEME_LINK, status(500));

          const tab = await clickPreview(page);

          expect(tab.location.replace).not.toHaveBeenCalled();
          expect(tab.close).toHaveBeenCalled();
          expect(notification.error).toHaveBeenCalledWith("The preview could not be opened.");
        });
      });

      it("is the page alone for a user who may not read the theme", async () => {
        permissions.has = (permission) => permission !== "builder:theme";
        const page = await openPage([]);
        platform.on("POST", PAGE_LINK, { pageId: "preview.page" });

        const tab = await clickPreview(page);

        expect(tab.location.replace.mock.calls).toEqual([["https://shop.test/designer-preview?pageId=preview.page"]]);
        expect(platform.to(THEME_LINK, "POST")).toEqual([]);
      });
    });

    it("draws the scene of the design open again when another storefront version builds the same sources", async () => {
      const page = await openWithDesign();
      const { scenes } = page.wrapper.vm as unknown as { scenes: DesignScenes };
      const revision = async (builtWith: string) => {
        platform.on("GET", "/api/site-builder/theme/design/sources", { ...DESIGN, stale: false, build: { sourcesHash: "h1", builtWith } });
        await page.designer.refreshThemeStatus();
        await flushPromises();
        return scenes.revision("sb-acme");
      };

      const before = await revision("2.60.0");
      expect(await revision("2.60.0")).toBe(before);
      expect(await revision("2.61.0")).not.toBe(before);
    });

    it("save the CSS the preview answers with", async () => {
      const page = await openWithDesign();
      const CSS = "/api/site-builder/theme/design/css";
      platform.on("PUT", CSS, () => {
        platform.on("GET", "/api/site-builder/theme/design/sources", { ...DESIGN, stale: false });
        return {};
      });
      (page.wrapper.vm as unknown as { mode: string }).mode = "theme";
      await flushPromises();
      const { design } = page.wrapper.findComponent(ThemePanel).props() as { design: ThemeDesignState };
      expect(design.status.value).toBe("building");

      await page.themeBuilt({ theme: "sb-acme", sourcesHash: "h1", builtWith: "2.60.0", css: "a{}", violations: [], hints: [] });

      expect(platform.to(CSS, "PUT").map((x) => x.body)).toEqual([expect.objectContaining({ name: "sb-acme", sourcesHash: "h1", css: "a{}" })]);
      expect(design.status.value).toBe("built");
    });

    it.each([
      ["a built-in one by its name", { draft: "soft" }, { name: "soft", fonts: [] }],
      ["the storefront's default as none", {}, null],
      ["an own one by its sources only", { draft: "sb-acme" }, undefined],
    ])("name the design open in the draft: %s", async (_, choice, named) => {
      const page = await openWithDesign();
      platform.on("GET", "/api/site-builder/theme/designs", { designs: [{ name: "sb-acme", sourcesHash: "h1", deleted: false }], choice, limit: 20 });
      await (page.wrapper.vm as unknown as { openDesign: (name?: string) => Promise<void> }).openDesign(choice.draft);
      await page.designer.refreshThemeStatus();
      await flushPromises();
      await page.load("c0ffee24", {}, { theme: { ...THEME.theme, designs: ["classic", "soft"] } });

      expect(page.lastDraft()?.theme?.design).toEqual(named);
    });

    it("give way to the storefront's default in the draft, also of one that offers no designs", async () => {
      const page = await openWithDesign();
      expect(page.lastDraft()?.theme).not.toHaveProperty("design");
      platform
        .on("PUT", "/api/site-builder/theme/design/choice", { files: {}, stale: false })
        .on("GET", "/api/site-builder/theme/designs", { designs: [{ name: "sb-acme", sourcesHash: "h1", deleted: false }], choice: {}, limit: 20 });

      await (page.wrapper.vm as unknown as { themeDesign: ThemeDesignState }).themeDesign.chooseDefault();
      await vi.waitFor(() => expect(page.lastDraft()?.theme?.design).toBeNull());
    });

    it("keep their gallery while the preview reloads, and lose it when the storefront offers none", async () => {
      const page = await openWithDesign();
      (page.wrapper.vm as unknown as { mode: string }).mode = "theme";
      await page.load("c0ffee22", {}, { theme: { ...THEME.theme, designs: ["classic", "soft"] } });
      const offered = () => (page.wrapper.findComponent(ThemePanel).props("design") as ThemeDesignState).designs.value;
      expect(offered()).toEqual(["classic", "soft"]);

      page.frameLoaded();
      await flushPromises();
      expect(offered()).toEqual(["classic", "soft"]);

      await page.load("c0ffee23", {}, THEME);
      expect(offered()).toEqual([]);
    });

    it("send its sources again, after the page, when the view of a history version ends", async () => {
      const page = await openWithDesign();
      const { previewVersion } = page.wrapper.vm as unknown as { previewVersion: (version: unknown) => Promise<void> };
      page.posted.mockClear();

      await previewVersion({ id: "v7", label: "7", items: ["page:g1"] });
      expect(sent(page)).toEqual(["draft", "render", "inspector"]);
      expect(page.lastDraft()?.theme).toMatchObject({ isVersion: true });
      page.posted.mockClear();
      await previewVersion(null);
      await flushPromises();

      expect(sent(page)).toEqual(["draft", "render", "inspector", "themeSources"]);
      expect(page.lastDraft()?.theme).not.toHaveProperty("isVersion");
    });

    it("stay locked while a history version is shown when their sources could not be loaded", async () => {
      const page = await openWithDesign();
      platform.on("GET", "/api/site-builder/theme/design/sources", status(500));
      const { themeDesign, previewVersion } = page.wrapper.vm as unknown as {
        themeDesign: ThemeDesignState;
        previewVersion: (version: unknown) => Promise<void>;
      };
      await themeDesign.open(undefined);
      await themeDesign.open("sb-acme");
      (page.wrapper.vm as unknown as { mode: string }).mode = "theme";
      await flushPromises();
      const panel = () => page.wrapper.findComponent(ThemePanel).props();
      expect(panel()).toMatchObject({ design: expect.anything(), designLocked: true });

      await previewVersion({ id: "v7", label: "7", items: ["page:g1"] });
      await flushPromises();

      expect(panel()).toMatchObject({ design: undefined, designLocked: true });
    });

    it("send the sources an agent saved while a history version was shown once its view ends", async () => {
      const page = await openWithDesign();
      const { previewVersion } = page.wrapper.vm as unknown as { previewVersion: (version: unknown) => Promise<void> };
      await previewVersion({ id: "v7", label: "7", items: ["page:g1"] });
      page.posted.mockClear();

      const files = { "designs/sb-acme/index.scss": "b{}" };
      platform.on("GET", "/api/site-builder/theme/design/sources", { ...DESIGN, files, sourcesHash: "h2" });
      await page.designer.refreshThemeStatus();
      await flushPromises();
      expect(sent(page)).not.toContain("themeSources");
      await previewVersion(null);
      await flushPromises();

      expect(page.posted.mock.calls.at(-1)?.[0]).toMatchObject({ type: "themeSources", files });
    });

    it("whose sources changed meanwhile (412) keeps the look's edits over those sources, which the next save sends", async () => {
      const page = await openWithDesign();
      platform
        .on("PUT", "/api/site-builder/theme/design/sources", status(412))
        .on("GET", "/api/site-builder/theme/design/sources", { ...DESIGN, files: { "designs/sb-acme/index.scss": "b{}" }, sourcesHash: "h2" });
      const { look } = page.wrapper.vm as unknown as { look: ThemeLookState };
      look.setColor("light", "color_primary_500", "#ff0000");
      await flushPromises();

      await toolbarItem(page.wrapper, "save").clickHandler!();
      await flushPromises();

      expect(look.pendingDesign()).toMatchObject({ baseHash: "h2", files: { "designs/sb-acme/index.scss": "b{}" } });
    });

    it.each([
      ["merges by itself", false],
      ["is merged from its dialog", true],
      ["is saved over from its dialog", true],
    ])("whose sources changed meanwhile (412) is not saved over them when the page's own conflict %s", async (how, conflict) => {
      const page = await openWithDesign();
      const change = { key: "section:hero-1", kind: "section", id: "hero-1", type: "hero", theirs: "changed", conflict, ...(conflict && { mine: "changed" }) };
      const refusals = [{ error: "Saved meanwhile", page: { id: "g1", eTag: '"v2"', content: JSON.stringify(PAGE), changes: [change] }, themeFiles: [] }];
      platform
        .on("PUT", "/api/site-builder/theme/design/sources", status(412))
        .on("GET", "/api/site-builder/theme/design/sources", { ...DESIGN, files: { "designs/sb-acme/index.scss": "b{}" }, sourcesHash: "h2" })
        .on("POST", "/api/site-builder/designer/save", () => {
          const refusal = refusals.shift();
          return refusal ? status(412, refusal) : { eTag: '"v3"', merged: true };
        });
      const { look } = page.wrapper.vm as unknown as { look: ThemeLookState };
      look.setColor("light", "color_primary_500", "#ff0000");
      page.designer.doc.value = { ...page.designer.doc.value, content: page.designer.doc.value.content.map((x) => ({ ...x, title: "Mine" })) };
      await flushPromises();

      await toolbarItem(page.wrapper, "save").clickHandler!();
      await flushPromises();
      const dialog = page.wrapper.findComponent(SaveConflictDialog);
      expect(dialog.exists()).toBe(conflict);
      if (conflict) dialog.vm.$emit(...((how.includes("merged") ? ["merge", {}] : ["overwrite"]) as ["merge", object]));
      await flushPromises();

      expect(platform.to("/api/site-builder/designer/save", "POST")).toHaveLength(2);
      expect(platform.to("/api/site-builder/theme/design/sources", "PUT")).toHaveLength(1);
      expect(look.pendingDesign()).toMatchObject({ baseHash: "h2" });
    });

    it("leaves the store's own colors in the conflict over them", async () => {
      const page = await openWithDesign();
      const { look } = page.wrapper.vm as unknown as { look: ThemeLookState };
      const PALETTE = "default/config/palette.json";
      look.storeLook.value = { ...look.storeLook.value, light: { color_primary_500: "#00ff00" } };
      look.setColor("light", "color_primary_500", "#ff0000");
      const change = { key: "property:color_primary_500", kind: "property", id: "color_primary_500", theirs: "changed", mine: "changed", conflict: true };
      const theirs = { id: PALETTE, eTag: '"v2"', content: JSON.stringify({ color_primary_500: "#0000ff" }), changes: [change] };
      platform
        .on("PUT", "/api/site-builder/theme/design/sources", { ...DESIGN, sourcesHash: "h2" })
        .on("POST", "/api/site-builder/designer/save", status(412, { error: "Saved meanwhile", themeFiles: [theirs] }));
      await flushPromises();

      await toolbarItem(page.wrapper, "save").clickHandler!();
      await flushPromises();

      const dialog = page.wrapper.findComponent(SaveConflictDialog);
      expect(dialog.exists()).toBe(true);
      expect(dialog.props("changesOf")!({ object: PALETTE, change } as never)).toMatchObject([{ mine: "#00ff00", theirs: "#0000ff" }]);
    });

    it.each([
      ["may not be edited without the permission to save it", "builder:update", true],
      ["may be edited with it", undefined, false],
    ])("%s", async (_, missing, readOnly) => {
      const has = permissions.has;
      permissions.has = (permission) => permission !== missing;
      try {
        const page = await openWithDesign();
        (page.wrapper.vm as unknown as { mode: string }).mode = "theme";
        await flushPromises();

        expect(page.wrapper.findComponent(ThemePanel).props("designReadOnly")).toBe(readOnly);
      } finally {
        permissions.has = has;
      }
    });

    it("deleted with unsaved edits asks before the designer closes, as they would come back with it", async () => {
      const page = await openWithDesign();
      const { look } = page.wrapper.vm as unknown as { look: ThemeLookState };
      look.setColor("light", "color_primary_500", "#ff0000");
      platform.on("GET", "/api/site-builder/theme/designs", { designs: [{ name: "sb-acme", sourcesHash: "h1", deleted: true }], choice: {}, limit: 20 });
      await page.designer.refreshThemeStatus();
      await flushPromises();
      expect(look.dirty.value).toBe(false);
      expect(toolbarItem(page.wrapper, "save").disabled).toBe(true);
      popup.confirm = false;
      popup.showConfirmation.mockClear();

      expect(await blade.onBeforeClose.mock.lastCall![0]()).toBe(true);
      expect(popup.showConfirmation).toHaveBeenCalledTimes(1);
    });

    it("whose look the server refuses leaves the page's own changes to be saved", async () => {
      const page = await openWithDesign();
      platform.on("PUT", "/api/site-builder/theme/design/sources", status(500)).on("POST", "/api/site-builder/designer/save", { eTag: '"v2"' });
      const { look } = page.wrapper.vm as unknown as { look: ThemeLookState };
      look.setColor("light", "color_primary_500", "#ff0000");
      expect(look.pendingDesign()).toBeDefined();
      page.designer.doc.value = { ...page.designer.doc.value, content: page.designer.doc.value.content.map((x) => ({ ...x, title: "Mine" })) };
      await flushPromises();

      await toolbarItem(page.wrapper, "save").clickHandler!();
      await flushPromises();

      expect(platform.to("/api/site-builder/theme/design/sources", "PUT")).toHaveLength(1);
      expect(platform.to("/api/site-builder/designer/save", "POST")).toHaveLength(1);
      expect(look.pendingDesign()).toBeDefined();
    });
  });
});

describe("confirming a publication of the theme", () => {
  const design = (name: string, title: string, deleted = false) => ({ name, title, base: "soft", sourcesHash: `${name}-hash`, status: "changed", deleted });

  let platform: FakePlatform;

  async function mountDesigner(drafts: string[] = [], designs?: unknown) {
    popup.confirm = false;
    let draft = "sb-aurora";
    platform = fakePlatform()
      .on("GET", `/api/stores/${STORE}`, { id: STORE, dynamicProperties: [{ name: "DefaultThemeName", values: [{ value: "default" }] }] })
      .on("GET", GROUP, { id: "g1", storeId: STORE, name: "About", status: "Published" })
      .on("GET", `${GROUP}/content`, { content: JSON.stringify(PAGE), eTag: '"v1"' })
      .on("GET", "/api/site-builder-pages/grouped/publish-status/g1", { published: true, hasChanges: true })
      .on("GET", "/api/site-builder/designer/theme-file", themeFileAnswer({}))
      .on("GET", "/api/site-builder/theme/status", { publication: 3, drafts, draftVersions: Object.fromEntries(drafts.map((x) => [`default/${x}`, "v1"])) })
      .on("GET", "/api/site-builder/theme/designs", () => ({
        designs: [design("sb-aurora", "Aurora"), design("sb-walk", "Walk test"), design("sb-old", "Old one", true)],
        choice: { draft, live: "soft" },
        limit: 20,
      }))
      .on("PUT", "/api/site-builder/theme/design/choice", ({ body }) => {
        draft = (body as { name: string }).name;
        return { theme: draft, files: {}, sourcesHash: `${draft}-hash`, stale: false };
      })
      .on("GET", "/api/site-builder/theme/design/sources", { name: "sb-aurora", files: {}, sourcesHash: "sb-aurora-hash", stale: false })
      .install();
    if (designs !== undefined) platform.on("GET", "/api/site-builder/theme/designs", designs);
    blade.param.value = "g1";
    const wrapper = shallowMount(SiteBuilderDesigner, {
      attachTo: document.body,
      global: { plugins: [await routerAt("/")], stubs: { VcBlade: false, ThemeDesignViewing: false } },
    });
    await flushPromises();
    return wrapper;
  }

  async function publish(drafts: string[]) {
    const wrapper = await mountDesigner(drafts);
    await toolbarItem(wrapper, "publish-theme").clickHandler!();
    return popup.showConfirmation.mock.lastCall;
  }

  it("keeps the line over the preview with the focus once the store takes the design open", async () => {
    const wrapper = await mountDesigner();
    await (wrapper.vm as unknown as { openDesign: (name: string) => Promise<void> }).openDesign("sb-walk");
    await flushPromises();
    const line = wrapper.find("[data-design-viewing]");
    expect(line.text()).toContain("Walk test");

    await line.find("vc-button-stub").trigger("click");
    await flushPromises();

    expect(line.text()).toBe("Store's design: Walk test");
    expect(document.activeElement).toBe(line.element);
    await line.trigger("blur");
    expect(wrapper.find("[data-design-viewing]").exists()).toBe(false);
  });

  it("asks again about the drafts as they are now when one changed since the question, and publishes those", async () => {
    const wrapper = await mountDesigner();
    popup.confirm = true;
    const PUBLISH = "/api/site-builder/theme/publish";
    const sent = (body: unknown) => Object.keys((body as { expectedVersions: object }).expectedVersions).length;
    let drafts = ["design/sb-walk/meta.json"];
    platform
      .on("GET", "/api/site-builder/theme/status", () => ({
        publication: 3,
        drafts,
        draftVersions: Object.fromEntries(drafts.map((x) => [`default/${x}`, "v1"])),
      }))
      .on("POST", PUBLISH, ({ body }) => (sent(body) === drafts.length ? { publication: 4 } : status(412)));
    await (wrapper.vm as unknown as { designer: Designer }).designer.refreshThemeStatus();
    drafts = [...drafts, "config/palette.json"];
    popup.showConfirmation.mockClear();

    await toolbarItem(wrapper, "publish-theme").clickHandler!();

    const asked = popup.showConfirmation.mock.calls.map((x) => String((x as unknown[])[0]));
    expect(asked).toHaveLength(2);
    expect(asked[0]).not.toContain("Light colors");
    expect(asked[1]).toContain("The theme changed in the meantime, so nothing was published. Publish the store theme?");
    expect(asked[1]).toContain("Light colors");
    expect(platform.to(PUBLISH, "POST").map((x) => sent(x.body))).toEqual([1, 2]);
  });

  it("publishes nothing when the server does not say the drafts' versions, asked again for them", async () => {
    const wrapper = await mountDesigner();
    popup.confirm = true;
    platform.on("GET", "/api/site-builder/theme/status", { publication: 3, drafts: ["config/palette.json"] });
    const { designer } = wrapper.vm as unknown as { designer: Designer };
    await designer.refreshThemeStatus();
    popup.showConfirmation.mockClear();
    const reads = platform.to("/api/site-builder/theme/status").length;

    await toolbarItem(wrapper, "publish-theme").clickHandler!();

    expect(platform.to("/api/site-builder/theme/status").length).toBeGreaterThan(reads);
    expect(popup.showConfirmation).not.toHaveBeenCalled();
    expect(platform.to("/api/site-builder/theme/publish", "POST")).toHaveLength(0);
    expect(notification.error).toHaveBeenCalledTimes(1);
  });

  it("names the designs as they are now, not as they were read before", async () => {
    const wrapper = await mountDesigner(["design/sb-walk/meta.json"]);
    platform.on("GET", "/api/site-builder/theme/designs", {
      designs: [design("sb-aurora", "Aurora"), design("sb-walk", "Walk test", true)],
      choice: { draft: "sb-aurora", live: "soft" },
      limit: 20,
    });

    await toolbarItem(wrapper, "publish-theme").clickHandler!();

    expect(popup.showConfirmation.mock.lastCall?.[0]).toContain("Deleted designs: Walk test.");
  });

  it("asks nothing and publishes nothing when the designs cannot be read now, though they were before", async () => {
    const wrapper = await mountDesigner(["design/sb-walk/meta.json"]);
    popup.confirm = true;
    platform.on("GET", "/api/site-builder/theme/designs", status(500));
    notification.error.mockClear();

    await toolbarItem(wrapper, "publish-theme").clickHandler!();

    expect(popup.showConfirmation).not.toHaveBeenCalled();
    expect(platform.to("/api/site-builder/theme/publish", "POST")).toHaveLength(0);
    expect(notification.error).toHaveBeenCalledWith("The theme wasn't published, because its designs couldn't be loaded. Try publishing it again.");
  });

  it("names the design the site will show once, then the designs changed and deleted, and the theme's other changes", async () => {
    const asked = await publish([
      "design/choice.json",
      "design/sb-aurora/sources.json",
      "design/sb-walk/meta.json",
      "design/sb-old/meta.json",
      "config/palette.json",
      "templates/product.json",
    ]);

    expect(asked).toEqual([
      "Publish the store theme? It goes live on every page of the store. The site will show: Aurora. Changed designs: Aurora, Walk test. Deleted designs: Old one. Theme changes: Light colors, Templates: 1.",
    ]);
  });

  it.each([
    ["the choice", "design/choice.json"],
    ["a design", "design/sb-old/meta.json"],
  ])("does not say how the designs change to a user who may not read them when %s does", async (_, file) => {
    permissions.has = (permission) => permission !== "builder:theme";
    const wrapper = await mountDesigner([file, "config/palette.json"], status(403));
    await toolbarItem(wrapper, "publish-theme").clickHandler!();

    expect(popup.showConfirmation.mock.lastCall).toEqual([
      "Publish the store theme? It goes live on every page of the store. The theme's designs or the choice between them change as well, but they couldn't be loaded to name them here. Theme changes: Light colors.",
    ]);
  });

  it("says nothing of designs the user may not read when none of them changes", async () => {
    permissions.has = (permission) => permission !== "builder:theme";
    const wrapper = await mountDesigner(["config/palette.json"], status(403));
    await toolbarItem(wrapper, "publish-theme").clickHandler!();

    expect(popup.showConfirmation.mock.lastCall).toEqual([
      "Publish the store theme? It goes live on every page of the store. Theme changes: Light colors.",
    ]);
  });
});
