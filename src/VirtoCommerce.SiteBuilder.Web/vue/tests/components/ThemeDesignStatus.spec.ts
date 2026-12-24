import { expect, it } from "vitest";
import { flushPromises, mount } from "@vue/test-utils";
import ThemeDesignStatus from "../../src/modules/designer/components/ThemeDesignStatus.vue";
import { useThemeDesign } from "../../src/modules/designer/useThemeDesign";
import { fakePlatform, status } from "./support/fakePlatform";

const SOURCES = "/api/site-builder/theme/sources";

it("says that the design couldn't be loaded, and reads it again on a click", async () => {
  const platform = fakePlatform()
    .on("GET", "/api/site-builder/theme/designs", { designs: [{ name: "sb-acme", sourcesHash: "h1", deleted: false }], choice: { draft: "sb-acme" }, limit: 20 })
    .on("GET", SOURCES, status(500))
    .install();
  const design = useThemeDesign({
    builds: () => true,
    connected: () => true,
    send: () => undefined,
    frontendVersion: () => undefined,
    designs: () => [],
    catalogHash: () => undefined,
    maySave: false,
  });
  await design.load("store-1");
  const wrapper = mount(ThemeDesignStatus, { props: { design, connected: true } });
  expect(wrapper.text()).toContain("The design couldn't be loaded.");
  // a live region with the button in it would read the button with every change
  expect(wrapper.get('[role="status"]').text()).toBe("The design couldn't be loaded.");

  platform.on("GET", SOURCES, { theme: "sb-acme", files: { "designs/sb-acme/index.scss": "a{}" }, sourcesHash: "h1", stale: false });
  await wrapper.get("button").trigger("click");
  await flushPromises();

  expect(platform.to(SOURCES)).toHaveLength(2);
  expect(design.status.value).toBe("building");
  expect(wrapper.text()).not.toContain("couldn't be loaded");
});
