import { readFileSync } from "node:fs";
import { flushPromises, mount } from "@vue/test-utils";
import { afterEach, describe, expect, it, vi } from "vitest";
import { effectScope } from "vue";
import ThemeDesignChoice from "../../src/modules/designer/components/ThemeDesignChoice.vue";
import { useThemeDesign } from "../../src/modules/designer/useThemeDesign";
import { fakePlatform, status } from "./support/fakePlatform";

async function mountChoice(status = "new") {
  let title = "Acme";
  const platform = fakePlatform()
    .on("GET", "/api/site-builder/theme/designs", () => ({
      designs: [{ name: "sb-acme", title, base: "soft", sourcesHash: "h1", status, deleted: false }],
      choice: { draft: "soft" },
      limit: 20,
    }))
    .on("PATCH", "/api/site-builder/theme/design", ({ body }: { body: { title: string } }) => {
      title = body.title;
      return { theme: "sb-acme", title, files: {}, sourcesHash: "h1", stale: false };
    })
    .install();
  const design = effectScope().run(() =>
    useThemeDesign({
      builds: () => true,
      connected: () => false,
      send: () => {},
      frontendVersion: () => undefined,
      designs: () => ["classic", "soft"],
      catalogHash: () => undefined,
      maySave: true,
    }),
  )!;
  await design.load("B2B-store");
  const wrapper = mount(ThemeDesignChoice, { props: { design }, attachTo: document.body });
  const opener = () => wrapper.find('[data-design-card="sb-acme"] [data-design-action="rename"]');
  if (opener().exists()) await opener().trigger("click");
  await flushPromises();
  return { wrapper, platform, opener, input: wrapper.find<HTMLInputElement>(".pd-design-choice__rename input") };
}

describe("renaming a design", () => {
  it("puts the focus in the name's field with its text selected", async () => {
    const { input } = await mountChoice();

    expect(document.activeElement).toBe(input.element);
    expect([input.element.value, input.element.selectionStart, input.element.selectionEnd]).toEqual(["Acme", 0, 4]);
  });

  it("gives the focus back to the rename button on Cancel", async () => {
    const { wrapper, opener } = await mountChoice();

    await wrapper.findAll(".pd-design-choice__rename button")[1].trigger("click");
    await flushPromises();

    expect(document.activeElement).toBe(opener().element);
  });

  it("gives the focus back to the rename button once the name is saved", async () => {
    const { wrapper, opener, input } = await mountChoice();
    await input.setValue("Acme two");

    await wrapper.find("[data-design-rename-save]").trigger("click");
    await flushPromises();

    expect(wrapper.find("[data-design-open=sb-acme]").text()).toContain("Acme two");
    expect(document.activeElement).toBe(opener().element);
  });
});

describe("Enter in a name's field", () => {
  it("saves the new name, and does nothing while the button is disabled", async () => {
    const { wrapper, input } = await mountChoice();
    await input.setValue(" ");
    await input.trigger("keydown", { key: "Enter" });
    await flushPromises();
    expect(wrapper.find(".pd-design-choice__rename").exists()).toBe(true);

    await input.setValue("Acme two");
    await input.trigger("keydown", { key: "Enter" });
    await flushPromises();

    expect(wrapper.find("[data-design-open=sb-acme]").text()).toContain("Acme two");
  });

  it("creates the design, and does nothing while the button is disabled", async () => {
    const { wrapper, platform } = await mountChoice();
    const field = wrapper.find<HTMLInputElement>("[data-design-name] input");
    await field.trigger("keydown", { key: "Enter" });
    await flushPromises();
    expect(platform.to("/api/site-builder/theme/design", "POST")).toHaveLength(0);

    await field.setValue("Spring");
    await field.trigger("keydown", { key: "Enter" });
    await flushPromises();

    expect(platform.to("/api/site-builder/theme/design", "POST")).toHaveLength(1);
  });
});

describe("a design whose files are cut short", () => {
  it("is shown as damaged and can only be deleted", async () => {
    const { wrapper } = await mountChoice("broken");
    const card = wrapper.find('[data-design-card="sb-acme"]');

    expect(card.findAll("[data-design-marker]").map((x) => x.attributes("data-design-marker"))).toEqual(["broken"]);
    expect(card.findAll("[data-design-action]").map((x) => x.attributes("data-design-action"))).toEqual(["delete"]);
    expect(card.find("[data-design-open]").attributes("disabled")).toBeDefined();
  });
});

interface Gallery {
  /** The own designs deleted before the gallery is shown. */
  deleted?: string[];
  /** The store's choice as the server names it. */
  choice?: { draft?: string; live?: string; deleted?: string };
  opened?: string;
}

async function mountGallery({ deleted = [], choice = { draft: "soft" }, opened }: Gallery = {}) {
  const gone = new Set(deleted);
  let refuses = false;
  const platform = fakePlatform()
    .on("GET", "/api/site-builder/theme/designs", () => ({
      designs: ["acme", "beta"].map((x) => ({
        name: `sb-${x}`,
        title: x.charAt(0).toUpperCase() + x.slice(1),
        base: "soft",
        sourcesHash: "h1",
        status: gone.has(`sb-${x}`) ? "deleted" : "new",
        deleted: gone.has(`sb-${x}`),
      })),
      choice,
      limit: 20,
    }))
    .on("DELETE", "/api/site-builder/theme/design", () => {
      gone.add("sb-acme");
      return { theme: null, files: {}, stale: false };
    })
    .on("POST", "/api/site-builder/theme/design/restore", () => {
      if (refuses) return status(400);
      gone.clear();
      return { theme: "sb-acme", title: "Acme", files: {}, sourcesHash: "h1", stale: false };
    })
    .install();
  const design = effectScope().run(() =>
    useThemeDesign({
      builds: () => true,
      connected: () => false,
      send: () => {},
      frontendVersion: () => undefined,
      designs: () => ["classic", "soft"],
      catalogHash: () => undefined,
      maySave: true,
    }),
  )!;
  await design.load("B2B-store");
  if (opened) design.opened.value = opened;
  const wrapper = mount(ThemeDesignChoice, { props: { design }, attachTo: document.body });
  const toggle = () => wrapper.find("[data-design-deleted]");
  const notice = () => wrapper.find("[data-design-notice]");
  const remove = async () => {
    const button = wrapper.find<HTMLElement>('[data-design-card="sb-acme"] [data-design-action="delete"]');
    button.element.focus();
    await button.trigger("click");
    await flushPromises();
  };
  return { wrapper, platform, toggle, notice, remove, refuse: () => (refuses = true) };
}

describe("the design cards", () => {
  // jsdom lays nothing out, so the rules are read as written
  const styles = readFileSync("src/modules/designer/components/ThemeDesignChoice.vue", "utf8").split("<style")[1];

  it("stand two in a row, the one renamed across both", async () => {
    const { wrapper } = await mountGallery();
    const card = wrapper.find('[data-design-card="sb-acme"]');
    expect(card.classes()).not.toContain("pd-design-choice__card--renaming");

    await card.find('[data-design-action="rename"]').trigger("click");

    expect(card.classes()).toContain("pd-design-choice__card--renaming");
    expect(styles).toMatch(/&__cards \{[^}]*grid-template-columns: repeat\(2, minmax\(0, 1fr\)\);/);
    expect(styles).toMatch(/&--renaming \{\s*grid-column: 1 \/ -1;/);
  });

  it("let the store's button wrap on a line of its own", async () => {
    const { wrapper } = await mountGallery({ opened: "sb-acme" });

    expect(wrapper.find('[data-design-card="sb-acme"] [data-design-use]').classes()).toContain("pd-design-choice__use");
    expect(styles).toMatch(/&__use \{\s*--button-sm-height: auto;\s*flex: 0 0 100%;/);
  });
});

describe("the deleted designs", () => {
  it("leave the cards for a closed list with their names and Restore", async () => {
    const { wrapper, toggle } = await mountGallery({ deleted: ["sb-acme"] });
    const list = wrapper.find<HTMLElement>(`[id="${toggle().attributes("aria-controls")}"]`);

    expect(wrapper.findAll("[data-design-card]").map((x) => x.attributes("data-design-card"))).toEqual(["classic", "soft", "sb-beta"]);
    expect([toggle().text(), toggle().attributes("aria-expanded"), list.element.style.display]).toEqual(["Deleted (1)", "false", "none"]);

    await toggle().trigger("click");
    expect([toggle().attributes("aria-expanded"), list.element.style.display]).toEqual(["true", ""]);
    expect(list.find("[data-design-deleted-item]").text()).toContain("Acme");

    await list.find("[data-design-restore]").trigger("click");
    await flushPromises();

    expect(toggle().exists()).toBe(false);
    expect(document.activeElement).toBe(wrapper.find("[data-design-open=sb-acme]").element);
  });

  it("have no list while there are none", async () => {
    const { toggle } = await mountGallery();

    expect(toggle().exists()).toBe(false);
  });

  it.each([
    ["the store's design", { draft: "soft", deleted: "sb-acme" }, 'The design "Acme" is deleted. After Publish, the site shows Soft.'],
    ["the live design", { live: "sb-acme" }, 'The design "Acme" is deleted. After Publish, the site shows the storefront\'s default design.'],
  ])("warn on the closed line when %s is among them", async (_, choice, text) => {
    const { wrapper, toggle } = await mountGallery({ deleted: ["sb-acme", "sb-beta"], choice });

    expect(toggle().attributes("aria-expanded")).toBe("false");
    expect(toggle().find('[data-icon="lucide-triangle-alert"]').exists()).toBe(true);
    expect(wrapper.find(`[id="${toggle().attributes("aria-describedby")}"]`).text()).toBe(text);
  });

  it("give no warning when the store shows another", async () => {
    const { wrapper, toggle } = await mountGallery({ deleted: ["sb-acme"], choice: { draft: "sb-beta", live: "soft" } });

    expect(toggle().find('[data-icon="lucide-triangle-alert"]').exists()).toBe(false);
    expect(wrapper.find("[data-design-warnings]").exists()).toBe(false);
  });

  it("start closed again after the last one was restored", async () => {
    const { wrapper, toggle, remove } = await mountGallery({ deleted: ["sb-acme"] });
    await toggle().trigger("click");
    await wrapper.find("[data-design-restore]").trigger("click");
    await flushPromises();

    await remove();

    expect(toggle().attributes("aria-expanded")).toBe("false");
  });
});

describe("the line after a deletion", () => {
  afterEach(() => {
    vi.useRealTimers();
  });

  // flushPromises waits on a timer of its own, which the fake clock is to run
  async function removeWithFakeTimers(remove: () => Promise<void>) {
    vi.useFakeTimers({ toFake: ["setTimeout", "clearTimeout"] });
    const done = remove();
    await vi.advanceTimersByTimeAsync(0);
    await done;
  }

  it("says what was deleted, keeps the focus in the gallery and goes in 8 seconds", async () => {
    const { wrapper, toggle, notice, remove } = await mountGallery();
    expect(wrapper.find("[role=status]").text()).toBe("");
    await removeWithFakeTimers(remove);

    expect(wrapper.find("[role=status]").text()).toContain('Design "Acme" deleted');
    expect(document.activeElement).toBe(toggle().element);

    await vi.advanceTimersByTimeAsync(7999);
    expect(notice().exists()).toBe(true);
    await vi.advanceTimersByTimeAsync(1);
    expect(notice().exists()).toBe(false);
  });

  it.each([
    ["the pointer", "mouseenter", "mouseleave"],
    ["the focus", "focusin", "focusout"],
  ])("waits while %s is on it", async (_, enter, leave) => {
    const { wrapper, notice, remove } = await mountGallery();
    await removeWithFakeTimers(remove);

    await wrapper.find("[role=status]").trigger(enter);
    await vi.advanceTimersByTimeAsync(20000);
    expect(notice().exists()).toBe(true);

    await wrapper.find("[role=status]").trigger(leave);
    await vi.advanceTimersByTimeAsync(8000);
    expect(notice().exists()).toBe(false);
  });

  it("brings the design back with Undo and gives its card the focus", async () => {
    const { wrapper, platform, notice, remove } = await mountGallery();
    await remove();

    await notice().find("[data-design-undo]").trigger("click");
    await flushPromises();

    expect(platform.to("/api/site-builder/theme/design/restore", "POST")).toHaveLength(1);
    expect(notice().exists()).toBe(false);
    expect(document.activeElement).toBe(wrapper.find("[data-design-open=sb-acme]").element);
  });

  it("stays for another try when Undo is refused", async () => {
    const { notice, remove, refuse } = await mountGallery();
    await remove();
    refuse();

    await notice().find("[data-design-undo]").trigger("click");
    await flushPromises();

    expect(notice().exists()).toBe(true);
  });
});
