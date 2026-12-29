import { mount } from "@vue/test-utils";
import { afterEach, beforeEach, expect, it, vi } from "vitest";
import { ref, shallowRef } from "vue";
import ThemeDesignNotice from "../../src/modules/designer/components/ThemeDesignNotice.vue";
import type { ThemeDesignState } from "../../src/modules/designer/useThemeDesign";

const NOTICE_MS = 8000;

beforeEach(() => void vi.useFakeTimers());
afterEach(() => void vi.useRealTimers());

function mountNotice(restore = vi.fn(async (_name: string) => true)) {
  const list = shallowRef({ designs: [{ name: "sb-acme", title: "Acme", deleted: true }] });
  const design = { list, acting: ref(false), label: () => "Acme" } as unknown as ThemeDesignState;
  const wrapper = mount(ThemeDesignNotice, {
    props: { design, restore, modelValue: "sb-acme", "onUpdate:modelValue": (modelValue?: string) => wrapper.setProps({ modelValue }) },
  });
  const undo = () => wrapper.find("[data-design-undo]");
  return { wrapper, list, restore, undo };
}

it("names the design deleted, for as long as its time", async () => {
  const { wrapper, undo } = mountNotice();
  await wrapper.setProps({ modelValue: undefined });
  await wrapper.setProps({ modelValue: "sb-acme" });
  expect(wrapper.find("[role=status]").text()).toContain("Acme");

  await vi.advanceTimersByTimeAsync(NOTICE_MS);

  expect(wrapper.find("[role=status]").text()).toBe("");
  expect(undo().exists()).toBe(false);
});

it("waits while the pointer is on it", async () => {
  const { wrapper, undo } = mountNotice();
  await wrapper.trigger("mouseenter");
  await vi.advanceTimersByTimeAsync(NOTICE_MS * 2);
  expect(undo().exists()).toBe(true);

  await wrapper.trigger("mouseleave");
  await vi.advanceTimersByTimeAsync(NOTICE_MS);
  expect(undo().exists()).toBe(false);
});

it.each([true, false])("goes once the design is back, and stays when that was refused: %s", async (restored) => {
  const { undo, restore } = mountNotice(vi.fn(async (_name: string) => restored));

  await undo().trigger("click");
  await vi.advanceTimersByTimeAsync(0);

  expect(restore).toHaveBeenCalledWith("sb-acme");
  expect(undo().exists()).toBe(!restored);
});

it("goes when the design is brought back elsewhere", async () => {
  const { wrapper, list } = mountNotice();

  list.value = { designs: [{ name: "sb-acme", title: "Acme", deleted: false }] };
  await vi.advanceTimersByTimeAsync(0);

  expect(wrapper.props("modelValue")).toBeUndefined();
});
