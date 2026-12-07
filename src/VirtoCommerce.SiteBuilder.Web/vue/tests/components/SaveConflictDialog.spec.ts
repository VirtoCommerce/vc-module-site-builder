import { describe, expect, it } from "vitest";
import { mount, type VueWrapper } from "@vue/test-utils";
import SaveConflictDialog from "../../src/modules/designer/components/SaveConflictDialog.vue";
import type { SaveConflict } from "../../src/modules/designer/saveConflict";

const HEADER = "default/sections/header-group.json";

const CONFLICT: SaveConflict = {
  page: {
    id: "g1",
    eTag: '"v2"',
    changes: [
      { key: "section:hero", kind: "section", id: "hero", type: "hero", mine: "changed", theirs: "removed", conflict: true },
      { key: "section:text", kind: "section", id: "text", type: "text", mine: "changed", conflict: false },
    ],
  },
  themeFiles: [{ id: HEADER, eTag: '"h2"', changes: [{ key: "section:bar", kind: "section", id: "bar", type: "bar", theirs: "changed", conflict: false }] }],
};

function mountDialog(conflict: SaveConflict = CONFLICT) {
  return mount(SaveConflictDialog, {
    props: { conflict, partLabel: (row) => row.change.id ?? row.change.key, objectLabel: (object) => (object === "page" ? "Page" : "Header") },
  });
}

const button = (wrapper: VueWrapper, test: string) => wrapper.find(`[data-test=${test}]`);

describe("SaveConflictDialog", () => {
  it("lists the sections both changed with a side to pick, and what only one side changed", () => {
    const wrapper = mountDialog();

    const rows = wrapper.findAll("[data-test=conflict-row]");
    expect(rows).toHaveLength(1);
    expect(rows[0].text()).toContain("Page: hero");
    expect(rows[0].text()).toContain("Mine (changed)");
    expect(rows[0].text()).toContain("Theirs (removed)");
    expect(wrapper.text()).toContain("Page: text — changed");
    expect(wrapper.text()).toContain("Header: bar — changed");
  });

  it("merges only once every section both changed has a side, sending the picks", async () => {
    const wrapper = mountDialog();

    expect(button(wrapper, "conflict-merge").attributes("disabled")).toBeDefined();
    await wrapper.find("input[value=theirs]").trigger("change");
    expect(button(wrapper, "conflict-merge").attributes("disabled")).toBeUndefined();
    await button(wrapper, "conflict-merge").trigger("click");

    expect(wrapper.emitted("merge")).toEqual([[{ "page\nsection:hero": "theirs" }]]);
  });

  it("drops the picks and says so when someone saved again while it was open", async () => {
    const wrapper = mountDialog();
    await wrapper.find("input[value=theirs]").trigger("change");

    await wrapper.setProps({ conflict: { ...CONFLICT, page: { ...CONFLICT.page!, eTag: '"v3"' } } });

    expect(wrapper.find("[data-test=conflict-saved-again]").exists()).toBe(true);
    expect(button(wrapper, "conflict-merge").attributes("disabled")).toBeDefined();
  });

  it("keeps the picks of the page when only another file was saved again", async () => {
    const wrapper = mountDialog();
    await wrapper.find("input[value=theirs]").trigger("change");

    await wrapper.setProps({ conflict: { ...CONFLICT, themeFiles: [{ ...CONFLICT.themeFiles[0], eTag: '"h3"' }] } });
    await button(wrapper, "conflict-merge").trigger("click");

    expect(wrapper.find("[data-test=conflict-saved-again]").exists()).toBe(true);
    expect(wrapper.emitted("merge")).toEqual([[{ "page\nsection:hero": "theirs" }]]);
  });

  it("keeps the picks, and says nothing, when the conflict is told again at the same versions", async () => {
    const wrapper = mountDialog();
    await wrapper.find("input[value=theirs]").trigger("change");

    await wrapper.setProps({ conflict: { ...CONFLICT } });

    expect(wrapper.find("[data-test=conflict-saved-again]").exists()).toBe(false);
    expect(button(wrapper, "conflict-merge").attributes("disabled")).toBeUndefined();
  });

  it("does not offer their side of a file they removed: loading their version takes it", () => {
    const wrapper = mountDialog({
      page: undefined,
      themeFiles: [{ id: HEADER, eTag: '"h2"', changes: [{ key: "document", kind: "document", mine: "changed", theirs: "removed", conflict: true }] }],
    });

    expect(wrapper.find("input[value=theirs]").attributes("disabled")).toBeDefined();
  });

  it("offers only a Save over the other version or loading it when the changes cannot be compared", async () => {
    const wrapper = mountDialog({ page: { id: "g1", eTag: '"v2"' }, themeFiles: [] });

    expect(wrapper.text()).toContain("can't be compared part by part");
    expect(button(wrapper, "conflict-merge").attributes("disabled")).toBeDefined();
    await button(wrapper, "conflict-overwrite").trigger("click");
    await button(wrapper, "conflict-reload").trigger("click");

    expect([wrapper.emitted("overwrite"), wrapper.emitted("reload")]).toEqual([[[]], [[]]]);
  });
});
