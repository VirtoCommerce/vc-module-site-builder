import { afterEach, beforeEach, describe, expect, it } from "vitest";
import { flushPromises, mount, type VueWrapper } from "@vue/test-utils";
import { defineComponent, effectScope, h, type PropType } from "vue";
import SettingsPanel from "../../src/modules/designer/components/SettingsPanel.vue";
import { useDesigner, type Designer } from "../../src/modules/designer/useDesigner";
import type { FilePage } from "../../src/modules/designer/api";
import type { Schemas } from "../../src/modules/designer/types";
import { fakePlatform, status } from "./support/fakePlatform";
import { notification } from "./support/vcShell";

// As VcDropdown does: a pick runs the item, and closes the menu only when asked to with closeOnSelect.
const VcDropdown = defineComponent({
  name: "VcDropdown",
  props: { modelValue: Boolean, items: { type: Array as PropType<{ title: string }[]>, default: () => [] }, closeOnSelect: Boolean },
  emits: ["update:modelValue", "item-click"],
  setup(props, { emit, slots }) {
    const pick = (item: unknown) => {
      emit("item-click", item);
      if (props.closeOnSelect) emit("update:modelValue", false);
    };
    return () =>
      h("div", [
        slots.trigger?.({ isActive: props.modelValue, toggle: () => emit("update:modelValue", !props.modelValue) }),
        props.modelValue ? h("ul", { role: "menu" }, props.items.map((item) => h("li", { role: "menuitem", onClick: () => pick(item) }, item.title))) : null,
      ]);
  },
});

const SCHEMAS: Schemas = {
  sections: { promo: { name: "Promo", displayField: "title", settings: [{ id: "title", type: "string", translatable: true }] } },
  blocks: {},
  shared: {},
  objects: {},
};

const TEMPLATE: FilePage = { storeId: "B2B-store", theme: "default", type: "themes", path: "default/templates/product.json" };

let designer: Designer;
let scope: ReturnType<typeof effectScope>;

beforeEach(() => {
  scope = effectScope();
  designer = scope.run(() => useDesigner())!;
  designer.schemas.value = SCHEMAS;
  designer.languages.value = { all: ["en-US", "de-DE"], default: "en-US" };
  designer.language.value = "de-DE";
  designer.doc.value = { settings: { id: "settings", type: "settings" }, content: [{ id: "promo-1", type: "promo", title: { "de-DE": "Rabatt", "en-US": "Sale" } }] };
  designer.selection.value = { kind: "section", id: "promo-1" };
});

afterEach(() => scope.stop());

const mountPanel = () => mount(SettingsPanel, { props: { designer, selection: designer.selection.value! }, global: { stubs: { VcDropdown } } });
const menuItem = (wrapper: VueWrapper, text: string) => wrapper.findAll('[role="menuitem"]').find((x) => x.text() === text)!;

describe("SettingsPanel", () => {
  it("closes the actions menu once an action is picked", async () => {
    const wrapper = mountPanel();
    await wrapper.find('button[aria-label="More actions"]').trigger("click");

    await menuItem(wrapper, "Copy").trigger("click");

    expect(wrapper.emitted("copy")).toHaveLength(1);
    expect(wrapper.find('[role="menu"]').exists()).toBe(false);
  });

  it("offers no duplicate or hiding of a template's section of a type the storefront lacks now, which is kept as it is, but offers them on a page", async () => {
    designer.doc.value = { ...designer.doc.value, content: [{ id: "plugin-1", type: "sample-plugin-promo" }] };
    designer.selection.value = { kind: "section", id: "plugin-1" };
    const page = mountPanel();
    await page.find('button[aria-label="More actions"]').trigger("click");
    expect(page.findAll('[role="menuitem"]').map((x) => x.text())).toEqual(["Duplicate", "Copy", "Paste", "Hide", "Remove"]);

    designer.file.value = TEMPLATE;
    const template = mountPanel();
    await template.find('button[aria-label="More actions"]').trigger("click");
    expect(template.findAll('[role="menuitem"]').map((x) => x.text())).toEqual(["Copy", "Paste", "Remove"]);
  });

  it("offers no duplicate or hiding of a template's block of a type the storefront lacks now, nor a duplicate of its section", async () => {
    designer.file.value = TEMPLATE;
    designer.doc.value = { ...designer.doc.value, content: [{ id: "promo-1", type: "promo", blocks: [{ id: "badge-1", type: "sample-plugin-badge" }] }] };
    designer.selection.value = { kind: "block", sectionId: "promo-1", id: "badge-1" };
    const block = mountPanel();
    await block.find('button[aria-label="More actions"]').trigger("click");
    expect(block.findAll('[role="menuitem"]').map((x) => x.text())).toEqual(["Copy", "Paste", "Remove"]);

    designer.selection.value = { kind: "section", id: "promo-1" };
    const section = mountPanel();
    await section.find('button[aria-label="More actions"]').trigger("click");
    expect(section.findAll('[role="menuitem"]').map((x) => x.text())).toEqual(["Copy", "Paste", "Hide", "Remove"]);
  });

  it("titles a section by the default language's text, whichever language is edited", () => {
    expect(mountPanel().find(".pd-panel-head__title").text()).toBe("Sale");
  });

  it("tells the user, and leaves the placement in place, when the shared component's sections can't be read to detach it", async () => {
    fakePlatform().on("GET", "/api/site-builder-shared-components/footer/content", status(404)).install();
    designer.doc.value = { ...designer.doc.value, content: [{ id: "placed-1", type: "componentRef", componentRef: "footer" }] };
    designer.components.set("footer", { name: "Footer", usageCount: 2, content: [] });
    designer.selection.value = { kind: "section", id: "placed-1" };
    const wrapper = mountPanel();

    await wrapper.findAll("button").find((x) => x.text() === "Detach")!.trigger("click");
    await flushPromises();

    expect(notification.error).toHaveBeenCalledWith("The shared component couldn't be detached.");
    expect(designer.doc.value.content).toEqual([{ id: "placed-1", type: "componentRef", componentRef: "footer" }]);
  });

  describe("defaults added after the section", () => {
    const title = { id: "title", type: "string", label: "Title", translatable: true, default: { "en-US": "Feature", "de-DE": "Funktion" } };
    const label = { id: "label", type: "string", label: "Label", translatable: true, default: { "en-US": "More", "de-DE": "Mehr" } };

    beforeEach(() => {
      designer.schemas.value = {
        ...SCHEMAS,
        sections: {
          ...SCHEMAS.sections,
          features: { name: "Features", settings: [{ id: "items", type: "list", label: "Items", element: [title] }, { id: "cta", type: "object", label: "More", element: [label] }] },
        },
      };
    });

    const addRow = (wrapper: VueWrapper) => wrapper.findAll("button").find((x) => x.text() === "Add")!.trigger("click");
    const items = () => designer.doc.value.content[0].items;

    it("take the edited language's text on a page, which keeps one text, in a list row and in an object setting", async () => {
      designer.doc.value = { ...designer.doc.value, content: [{ id: "features-1", type: "features" }] };
      designer.selection.value = { kind: "section", id: "features-1" };
      const wrapper = mountPanel();

      await addRow(wrapper);

      expect(items()).toEqual([{ title: "Funktion" }]);
      expect((wrapper.find('input[aria-label="Label"]').element as HTMLInputElement).value).toBe("Mehr");
    });

    it("keep their texts by language in the header, which keeps every language", async () => {
      designer.doc.value = { ...designer.doc.value, content: [{ id: "features-1", type: "features", __group: "header" }] };
      designer.selection.value = { kind: "section", id: "features-1" };
      const wrapper = mountPanel();

      await addRow(wrapper);

      expect(items()).toEqual([{ title: { "en-US": "Feature", "de-DE": "Funktion" } }]);
    });
  });
});
