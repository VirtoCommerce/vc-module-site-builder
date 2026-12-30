import { flushPromises, mount, type VueWrapper } from "@vue/test-utils";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { effectScope } from "vue";
import ThemeDesignChoice from "../../src/modules/designer/components/ThemeDesignChoice.vue";
import { useThemeDesign } from "../../src/modules/designer/useThemeDesign";
import { VcDropdown } from "./support/dropdown";
import { fakePlatform, status } from "./support/fakePlatform";
import { popup } from "./support/vcShell";
import { VcSelect } from "./support/vcShellUi";

const more = (wrapper: VueWrapper) => wrapper.find<HTMLElement>('[data-design-card="sb-acme"] [data-design-more]');

async function pick(wrapper: VueWrapper, action: string) {
  more(wrapper).element.focus();
  await more(wrapper).trigger("click");
  await wrapper.find(`[data-design-card="sb-acme"] [data-design-action="${action}"]`).trigger("click");
}

async function mountChoice(status = "new", { canUndoDelete, isLive, renames = status !== "broken" }: { canUndoDelete?: boolean; isLive?: boolean; renames?: boolean } = {}) {
  let title = "Acme";
  const platform = fakePlatform()
    .on("GET", "/api/site-builder/theme/designs", () => ({
      designs: [{ name: "sb-acme", title, base: "soft", sourcesHash: "h1", status, deleted: false, isLive, canUndoDelete }],
      choice: { draft: "soft" },
      limit: 20,
    }))
    .on("PATCH", "/api/site-builder/theme/design", ({ body }: { body: { title: string } }) => {
      title = body.title;
      return { name: "sb-acme", title, files: {}, sourcesHash: "h1", stale: false };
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
  const wrapper = mount(ThemeDesignChoice, { props: { design }, attachTo: document.body, global: { stubs: { VcDropdown } } });
  if (renames) await pick(wrapper, "rename");
  await flushPromises();
  return { wrapper, platform, input: wrapper.find<HTMLInputElement>(".pd-design-card__rename input") };
}

describe("renaming a design", () => {
  it("puts the focus in the name's field with its text selected", async () => {
    const { input } = await mountChoice();

    expect(document.activeElement).toBe(input.element);
    expect([input.element.value, input.element.selectionStart, input.element.selectionEnd]).toEqual(["Acme", 0, 4]);
  });

  it("names its icon buttons", async () => {
    const { wrapper } = await mountChoice();

    expect(wrapper.findAll(".pd-design-card__rename button").map((x) => [x.text(), x.attributes("aria-label")])).toEqual([
      ["", "Save name"],
      ["", "Cancel"],
    ]);
  });

  it("gives the focus back to the menu's button on Cancel", async () => {
    const { wrapper } = await mountChoice();

    await wrapper.find("[data-design-rename-cancel]").trigger("click");
    await flushPromises();

    expect(document.activeElement).toBe(more(wrapper).element);
  });

  it("gives the focus back to the menu's button once the name is saved", async () => {
    const { wrapper, input } = await mountChoice();
    await input.setValue("Acme two");

    await wrapper.find("[data-design-rename-save]").trigger("click");
    await flushPromises();

    expect(wrapper.find("[data-design-open=sb-acme]").text()).toContain("Acme two");
    expect(document.activeElement).toBe(more(wrapper).element);
  });

  it("shows the name the design has now, and says it wasn't changed, when it changed elsewhere (412)", async () => {
    const { wrapper, platform, input } = await mountChoice();
    platform
      .on("PATCH", "/api/site-builder/theme/design", status(412))
      .on("GET", "/api/site-builder/theme/designs", { designs: [{ name: "sb-acme", title: "Theirs", sourcesHash: "h2", status: "new" }], choice: { draft: "soft" }, limit: 20 });
    await input.setValue("Acme two");

    await wrapper.find("[data-design-rename-save]").trigger("click");
    await flushPromises();

    expect(wrapper.find("[role=alert]").text()).toBe("The design wasn't changed. Try again.");
    expect(platform.to("/api/site-builder/theme/design", "PATCH")[0].body).toMatchObject({ baseHash: "h1" });
    await wrapper.find("[data-design-rename-cancel]").trigger("click");
    expect(wrapper.find("[data-design-open=sb-acme]").text()).toContain("Theirs");
  });
});

describe("Enter in a name's field", () => {
  it("saves the new name, and does nothing while the button is disabled", async () => {
    const { wrapper, input } = await mountChoice();
    await input.setValue(" ");
    await input.trigger("keydown", { key: "Enter" });
    await flushPromises();
    expect(wrapper.find(".pd-design-card__rename").exists()).toBe(true);

    await input.setValue("Acme two");
    await input.trigger("keydown", { key: "Enter", isComposing: true });
    await flushPromises();
    expect(wrapper.find(".pd-design-card__rename").exists()).toBe(true);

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
    await field.trigger("keydown", { key: "Enter", isComposing: true });
    await flushPromises();
    expect(platform.to("/api/site-builder/theme/design", "POST")).toHaveLength(0);

    await field.trigger("keydown", { key: "Enter" });
    await flushPromises();

    // the store keeps the design it shows
    expect(platform.to("/api/site-builder/theme/design", "POST").map((x) => x.body)).toEqual([{ base: "soft", title: "Spring", keepChoice: true }]);
  });
});

describe("Escape in the gallery's fields", () => {
  // the shell closes its panels on an Escape that reaches it
  const reached = vi.fn();
  beforeEach(() => {
    reached.mockClear();
    document.addEventListener("keydown", reached);
  });
  afterEach(() => document.removeEventListener("keydown", reached));

  it("cancels the rename only, and not while a character is composed", async () => {
    const { wrapper, platform, input } = await mountChoice();
    await input.setValue("Acme two");
    await input.trigger("keydown", { key: "Escape", isComposing: true });
    expect(wrapper.find(".pd-design-card__rename").exists()).toBe(true);

    await input.trigger("keydown", { key: "Escape" });
    await flushPromises();

    expect(wrapper.find(".pd-design-card__rename").exists()).toBe(false);
    expect(wrapper.find("[data-design-open=sb-acme]").text()).toContain("Acme");
    expect(platform.to("/api/site-builder/theme/design", "PATCH")).toEqual([]);
    expect(document.activeElement).toBe(more(wrapper).element);
    expect(reached).not.toHaveBeenCalled();
  });

  it("stays in the form of a new design", async () => {
    const { wrapper } = await mountChoice();
    await wrapper.find("[data-design-name] input").trigger("keydown", { key: "Escape" });
    await wrapper.find("[data-design-create] select").trigger("keydown", { key: "Escape" });

    expect(reached).not.toHaveBeenCalled();
  });
});

describe("the built-in design a new one starts from", () => {
  it("follows the one open, else the store's, until the owner picks one", async () => {
    const { wrapper, design } = await mountGallery({ choice: { draft: "soft" }, opened: "classic" });
    const select = wrapper.findComponent(VcSelect);
    const base = () => select.props("modelValue");
    expect(base()).toBe("classic");

    await design.open("soft");
    expect(base()).toBe("soft");
    await design.open("classic");
    await design.open("sb-acme");
    expect(base()).toBe("soft");

    select.vm.$emit("update:modelValue", "classic");
    await design.open("soft");
    expect(base()).toBe("classic");
  });
});

describe("a design whose files are cut short", () => {
  it("is shown as damaged and can only be deleted", async () => {
    const { wrapper } = await mountChoice("broken");
    const card = wrapper.find('[data-design-card="sb-acme"]');

    await more(wrapper).trigger("click");

    expect(card.find("[data-design-broken]").text()).toBe("Damaged");
    expect(card.findAll("[data-design-action]").map((x) => x.attributes("data-design-action"))).toEqual(["delete"]);
    expect(card.find("[data-design-open]").attributes("disabled")).toBeDefined();
  });

  describe("and that customers have a published version of", () => {
    const RESET = "/api/site-builder/theme/design/reset";
    const actions = (wrapper: VueWrapper) => wrapper.findAll('[data-design-card="sb-acme"] [data-design-action]').map((x) => x.text());

    it("goes back to it once confirmed", async () => {
      const { wrapper, platform } = await mountChoice("broken", { isLive: true });
      platform.on("POST", RESET, () => {
        platform.on("GET", "/api/site-builder/theme/designs", {
          designs: [{ name: "sb-acme", title: "Acme", sourcesHash: "h1", status: "published", deleted: false, isLive: true }],
          choice: { draft: "soft" },
          limit: 20,
        });
        return { name: "sb-acme", files: {}, sourcesHash: "h1", stale: false };
      });
      await more(wrapper).trigger("click");
      expect(actions(wrapper)).toEqual(["Back to the published design", "Delete design"]);
      await more(wrapper).trigger("click");

      await pick(wrapper, "reset");
      await flushPromises();

      expect(popup.showConfirmation.mock.calls).toEqual([[expect.stringContaining('Take the design "Acme" back to how it was published?')]]);
      expect(platform.to(RESET, "POST").map((x) => [x.query.name, x.query.baseHash])).toEqual([["sb-acme", ""]]);
      expect(wrapper.find("[data-design-broken]").exists()).toBe(false);
    });

    it("says why when that version is damaged as well", async () => {
      const { wrapper, platform } = await mountChoice("broken", { isLive: true });
      platform.on("POST", RESET, status(400, { errors: ["The published design is damaged."] }));

      await pick(wrapper, "reset");
      await flushPromises();

      expect(wrapper.find("[role=alert]").text()).toBe("The published design is damaged.");
      expect(wrapper.find("[data-design-broken]").exists()).toBe(true);
    });
  });

  it("leaves the gallery once deleted, and leaves the focus in the gallery", async () => {
    const { wrapper, platform } = await mountChoice("broken");
    platform
      .on("GET", "/api/site-builder/theme/designs", { designs: [], choice: { draft: "soft" }, limit: 20 })
      .on("DELETE", "/api/site-builder/theme/design", { name: null, files: {}, stale: false });

    await pick(wrapper, "delete");
    await flushPromises();

    expect(wrapper.find('[data-design-card="sb-acme"]').exists()).toBe(false);
    expect(wrapper.find("[data-design-notice]").exists()).toBe(false);
    expect(document.activeElement).toBe(wrapper.find("[data-design-open]").element);
  });
});

describe("the question before a design is deleted", () => {
  const RESTORABLE = 'Delete the design "Acme"? You can bring it back until you publish the theme.';
  const PERMANENT = 'Delete the design "Acme"? You can\'t bring it back.';

  it.each([
    ["new", true, RESTORABLE],
    ["new", false, PERMANENT],
    ["broken", true, RESTORABLE],
    ["broken", false, PERMANENT],
  ])("goes by what the server says of undoing it (%s, %s)", async (status, canUndoDelete, question) => {
    const { wrapper } = await mountChoice(status, { canUndoDelete, renames: false });

    await pick(wrapper, "delete");

    expect(popup.showConfirmation.mock.calls).toEqual([[question]]);
  });
});

interface Gallery {
  /** The own designs deleted before the gallery is shown. */
  deleted?: string[];
  /** The store's choice as the server names it. */
  choice?: { draft?: string; live?: string; deleted?: string };
  opened?: string;
  limit?: number;
  /** The name of sb-acme. */
  title?: string;
  maySave?: boolean;
}

async function mountGallery({ deleted = [], choice = { draft: "soft" }, opened, limit = 20, title = "Acme", maySave = true }: Gallery = {}) {
  const gone = new Set(deleted);
  let refuses = false;
  const platform = fakePlatform()
    .on("GET", "/api/site-builder/theme/designs", () => ({
      designs: ["acme", "beta"].map((x) => ({
        name: `sb-${x}`,
        title: x === "acme" ? title : "Beta",
        base: "soft",
        sourcesHash: "h1",
        status: gone.has(`sb-${x}`) ? "deleted" : "new",
        deleted: gone.has(`sb-${x}`),
      })),
      choice,
      limit,
    }))
    .on("GET", "/api/site-builder/theme/design/sources", ({ query }) => ({ name: query.name, files: {}, sourcesHash: "h1", stale: false }))
    .on("PUT", "/api/site-builder/theme/design/choice", ({ body }) => {
      choice = { draft: (body as { name: string }).name || undefined };
      return { name: "sb-acme", files: {}, stale: false };
    })
    .on("DELETE", "/api/site-builder/theme/design", () => {
      gone.add("sb-acme");
      return { name: null, files: {}, stale: false };
    })
    .on("POST", "/api/site-builder/theme/design/restore", () => {
      if (refuses) return status(400);
      gone.clear();
      return { name: "sb-acme", title: "Acme", files: {}, sourcesHash: "h1", stale: false };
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
      maySave,
    }),
  )!;
  await design.load("B2B-store");
  if (opened) await design.open(opened);
  const wrapper = mount(ThemeDesignChoice, { props: { design }, attachTo: document.body, global: { stubs: { VcDropdown } } });
  const toggle = () => wrapper.find("[data-design-deleted]");
  const notice = () => wrapper.find("[data-design-notice]");
  const remove = async () => {
    await pick(wrapper, "delete");
    await flushPromises();
  };
  return { wrapper, platform, design, toggle, notice, remove, refuse: () => (refuses = true) };
}

describe("the design cards", () => {
  it("say in full what they shorten: the name, its kind and the marks", async () => {
    const { wrapper } = await mountGallery({ choice: { draft: "sb-acme", live: "sb-acme" } });
    const button = (name: string) => wrapper.find(`[data-design-open="${name}"]`);
    const description = (name: string) =>
      button(name)
        .attributes("aria-describedby")!
        .split(" ")
        .map((x) => wrapper.find(`[id="${x}"]`));
    const marks = wrapper.findAll('[data-design-card="sb-acme"] [data-design-marker]');

    expect([button("sb-acme").attributes("title"), button("soft").attributes("title")]).toEqual(["Acme", "Soft (Built-in)"]);
    expect(description("soft").map((x) => x.text())).toEqual(["Built-in"]);
    expect(marks.map((x) => x.text())).toEqual(["Store's design", "Live", "Unpublished changes"]);
    expect(marks.map((x) => x.attributes("title"))).toEqual(["Store's design", "Live", "Unpublished changes"]);
    expect(description("sb-acme")[0].findAll("[data-design-marker]")).toHaveLength(3);
  });
});

describe("the menu of an own design", () => {
  it("is on own designs only and names its design", async () => {
    const { wrapper } = await mountGallery();

    expect(wrapper.findAll("[data-design-more]").map((x) => x.attributes("aria-label"))).toEqual(["More actions: Acme", "More actions: Beta"]);
  });

  it("copies the design, closes and leaves the focus on its button", async () => {
    const { wrapper, platform } = await mountGallery();
    await pick(wrapper, "copy");
    await flushPromises();

    expect(platform.to("/api/site-builder/theme/design", "POST")).toHaveLength(1);
    expect(wrapper.find("[role=menu]").exists()).toBe(false);
    expect(document.activeElement).toBe(more(wrapper).element);
  });

  it("copies a long name cut short of an emoji it would halve", async () => {
    const { wrapper, platform } = await mountGallery({ title: `${"a".repeat(52)}\u{1F600}${"b".repeat(6)}` });
    await pick(wrapper, "copy");
    await flushPromises();

    const { title } = platform.to("/api/site-builder/theme/design", "POST")[0].body as { title: string };
    expect(title).toContain("a".repeat(52));
    expect(title).not.toMatch(/[\uD800-\uDFFF]/);
  });

  it("does not copy once the store has as many designs as it may", async () => {
    const { wrapper, platform } = await mountGallery({ limit: 2 });
    await pick(wrapper, "copy");
    await flushPromises();

    expect(platform.to("/api/site-builder/theme/design", "POST")).toHaveLength(0);
  });

  it("closes on Escape and gives the focus back to its button", async () => {
    const { wrapper } = await mountGallery();
    await more(wrapper).trigger("click");
    await wrapper.find("[role=menu]").trigger("keydown", { key: "Escape" });

    expect(wrapper.find("[role=menu]").exists()).toBe(false);
    expect(document.activeElement).toBe(more(wrapper).element);
  });
});

describe("the bar on the store's design", () => {
  it.each([
    ["the store's", { draft: "soft" }, "soft", "Store's design: Soft", undefined],
    ["another", { draft: "soft" }, "sb-beta", "Store's design: Soft", "Use for the store: Beta"],
    ["another and the store has none", {}, "sb-beta", undefined, "Use for the store: Beta"],
    ["none", { draft: "soft" }, undefined, "Store's design: Soft", undefined],
  ])("when the design open is %s", async (_, choice, opened, store, use) => {
    const { wrapper } = await mountGallery({ choice, opened });
    const line = wrapper.find("[data-design-bar] [data-design-store]");
    const button = wrapper.find("[data-design-bar] [data-design-use]");

    expect(line.exists() ? line.text() : undefined).toBe(store);
    expect(button.exists() ? button.attributes("aria-label") : undefined).toBe(use);
    expect(wrapper.find("[data-design-bar]").text().includes("Previewing")).toBe(!!use);
    expect(wrapper.find("[data-design-card] [data-design-use]").exists()).toBe(false);
  });

  it("chooses the open design for the store", async () => {
    const { wrapper, platform } = await mountGallery({ opened: "sb-beta" });
    await wrapper.find("[data-design-use]").trigger("click");
    await flushPromises();

    expect(platform.to("/api/site-builder/theme/design/choice", "PUT").map((x) => x.body)).toEqual([expect.objectContaining({ name: "sb-beta" })]);
    const bar = wrapper.find("[data-design-bar]");
    expect(bar.find("[data-design-use]").exists()).toBe(false);
    expect(document.activeElement).toBe(bar.element);
    expect(bar.find("[role=status]").text()).toBe("Store's design: Beta");
  });
});

describe("the way back to the storefront's default design", () => {
  const button = (wrapper: VueWrapper) => wrapper.find("[data-design-bar] [data-design-use-default]");

  it.each(["soft", "sb-acme"])("takes the store back from %s and shows the default", async (draft) => {
    const { wrapper, platform, design } = await mountGallery({ choice: { draft } });
    expect([design.opened.value, button(wrapper).text()]).toEqual([draft, "Use the storefront's default design"]);

    await button(wrapper).trigger("click");
    await flushPromises();

    expect(platform.to("/api/site-builder/theme/design/choice", "PUT").map((x) => x.body)).toEqual([{ name: "" }]);
    expect(design.opened.value).toBeUndefined();
    expect(button(wrapper).exists()).toBe(false);
    expect(wrapper.find("[data-design-bar] [role=status]").text()).toBe("The storefront's default design shows until you choose one.");
    expect(document.activeElement).toBe(wrapper.find("[data-design-bar]").element);
  });

  it.each([
    ["the store shows it already", { choice: {} }],
    ["the user may not change the store's design", { maySave: false }],
  ])("is not there when %s", async (_, gallery) => {
    const { wrapper } = await mountGallery(gallery);

    expect(button(wrapper).exists()).toBe(false);
  });
});

describe("the line on the storefront's default design", () => {
  it.each([
    ["shows while the store has no design", {}, [], true],
    ["gives way to the warning, which says the same", { live: "sb-acme" }, ["sb-acme"], false],
  ])("%s", async (_, choice, deleted, shown) => {
    const { wrapper } = await mountGallery({ choice, deleted });

    expect(wrapper.find("[data-design-default]").exists()).toBe(shown);
    expect(wrapper.find("[data-design-warnings]").exists()).toBe(!shown);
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
    const region = wrapper.find("[data-design-notices] [role=status]").element;
    expect(wrapper.find("[data-design-notices]").text()).toBe("");
    await removeWithFakeTimers(remove);

    expect(wrapper.find("[data-design-notices]").text()).toContain('Design "Acme" deleted');
    expect(wrapper.find("[data-design-notices] [role=status]").element).toBe(region);
    expect(region.textContent).toContain('Design "Acme" deleted');
    expect(region.querySelector("button")).toBeNull();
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

    await wrapper.find("[data-design-notices]").trigger(enter);
    await vi.advanceTimersByTimeAsync(20000);
    expect(notice().exists()).toBe(true);

    await wrapper.find("[data-design-notices]").trigger(leave);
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
