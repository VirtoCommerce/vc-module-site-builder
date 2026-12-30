import { flushPromises, mount } from "@vue/test-utils";
import { beforeEach, expect, it } from "vitest";
import { effectScope } from "vue";
import ThemeDesignViewing from "../../src/modules/designer/components/ThemeDesignViewing.vue";
import { useThemeDesign } from "../../src/modules/designer/useThemeDesign";
import { fakePlatform } from "./support/fakePlatform";
import { notification } from "./support/vcShell";

beforeEach(() => notification.error.mockClear());

function themeDesign() {
  return effectScope().run(() =>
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
}

it("keeps its live region while it has nothing to say, and its button out of that", async () => {
  fakePlatform().on("GET", "/api/site-builder/theme/designs", { designs: [], choice: { draft: "soft" }, limit: 20 }).install();
  const design = themeDesign();
  await design.load("B2B-store");
  const wrapper = mount(ThemeDesignViewing, { props: { design } });
  const region = wrapper.find("[role=status]").element;
  expect(region.textContent).toBe("");
  expect(wrapper.find("[data-design-viewing]").exists()).toBe(false);

  await design.open("classic");
  await flushPromises();

  expect(wrapper.find("[role=status]").element).toBe(region);
  expect(region.textContent).toContain("Classic");
  expect(wrapper.find("[data-design-viewing] button").exists()).toBe(true);
  expect(wrapper.find("[role=status] button").exists()).toBe(false);
});

it.each([
  ["the server's reason", 400, { errors: ["Too many designs.", "Delete one."] }, "Too many designs. Delete one."],
  ["that nothing changed, given no reason,", 500, "", "The design wasn't changed. Try again."],
])("says %s when the store does not take the design, with no Theme tab to show it", async (_, code, body, said) => {
  fakePlatform()
    .on("GET", "/api/site-builder/theme/designs", { designs: [], choice: { draft: "soft" }, limit: 20 })
    .on("PUT", "/api/site-builder/theme/design/choice", () => new Response(JSON.stringify(body), { status: code }))
    .install();
  const design = themeDesign();
  await design.load("B2B-store");
  await design.open("classic");
  const wrapper = mount(ThemeDesignViewing, { props: { design } });

  await wrapper.find("[data-design-viewing] button").trigger("click");
  await flushPromises();

  expect(notification.error.mock.calls).toEqual([[said]]);
  expect(wrapper.find("[data-design-viewing] button").exists()).toBe(true);
});
