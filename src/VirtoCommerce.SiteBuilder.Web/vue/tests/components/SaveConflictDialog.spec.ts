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

  it("offers only a Save over the other version or loading it when the changes cannot be compared", async () => {
    const wrapper = mountDialog({ page: { id: "g1", eTag: '"v2"' }, themeFiles: [] });

    expect(wrapper.text()).toContain("can't be compared part by part");
    expect(button(wrapper, "conflict-merge").attributes("disabled")).toBeDefined();
    await button(wrapper, "conflict-overwrite").trigger("click");
    await button(wrapper, "conflict-reload").trigger("click");

    expect([wrapper.emitted("overwrite"), wrapper.emitted("reload")]).toEqual([[[]], [[]]]);
  });
});
