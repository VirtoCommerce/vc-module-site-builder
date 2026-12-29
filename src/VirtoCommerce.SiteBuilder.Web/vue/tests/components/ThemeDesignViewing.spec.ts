import { flushPromises, mount } from "@vue/test-utils";
import { expect, it } from "vitest";
import { effectScope } from "vue";
import ThemeDesignViewing from "../../src/modules/designer/components/ThemeDesignViewing.vue";
import { useThemeDesign } from "../../src/modules/designer/useThemeDesign";
import { fakePlatform, status } from "./support/fakePlatform";
import { notification } from "./support/vcShell";

const openDesigns = () =>
  effectScope().run(() =>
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

it("keeps its live region while it has nothing to say, and its button out of that", async () => {
  fakePlatform().on("GET", "/api/site-builder/theme/designs", { designs: [], choice: { draft: "soft" }, limit: 20 }).install();
  const design = openDesigns();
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

it("says why the store did not take the design", async () => {
  fakePlatform()
    .on("GET", "/api/site-builder/theme/designs", { designs: [], choice: { draft: "soft" }, limit: 20 })
    .on("PUT", "/api/site-builder/theme/design/choice", () => status(500))
    .install();
  const design = openDesigns();
  await design.load("B2B-store");
  await design.open("classic");
  const wrapper = mount(ThemeDesignViewing, { props: { design } });
  notification.error.mockClear();

  await wrapper.find("[data-design-viewing] button").trigger("click");
  await flushPromises();

  expect(notification.error).toHaveBeenCalledTimes(1);
});
