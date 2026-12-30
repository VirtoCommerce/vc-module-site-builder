import { expect, it } from "vitest";
import { flushPromises, mount } from "@vue/test-utils";
import ThemeDesignStatus from "../../src/modules/designer/components/ThemeDesignStatus.vue";
import { useThemeDesign } from "../../src/modules/designer/useThemeDesign";
import { fakePlatform, status } from "./support/fakePlatform";

const SOURCES = "/api/site-builder/theme/design/sources";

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

  platform.on("GET", SOURCES, { name: "sb-acme", files: { "designs/sb-acme/index.scss": "a{}" }, sourcesHash: "h1", stale: false });
  await wrapper.get("button").trigger("click");
  await flushPromises();

  expect(platform.to(SOURCES)).toHaveLength(2);
  expect(design.status.value).toBe("building");
  expect(wrapper.text()).not.toContain("couldn't be loaded");
});

it("keeps the style hints closed under a title with their count, and the problems in sight", async () => {
  fakePlatform()
    .on("GET", "/api/site-builder/theme/designs", { designs: [{ name: "sb-acme", sourcesHash: "h1", deleted: false }], choice: { draft: "sb-acme" }, limit: 20 })
    .on("GET", SOURCES, { name: "sb-acme", files: { "designs/sb-acme/index.scss": "a{}" }, sourcesHash: "h1", stale: false })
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
  design.onBuilt({
    type: "themeBuilt",
    theme: "sb-acme",
    sourcesHash: "h1",
    builtWith: "2.40.0",
    css: "a{}",
    violations: [{ file: "index.scss", line: 1, message: "No imports." }],
    hints: [
      { file: "blocks.scss", line: 3, message: "Use a token." },
      { file: "blocks.scss", line: 9, message: "Nest less." },
    ],
  } as never);
  const wrapper = mount(ThemeDesignStatus, { props: { design, connected: true }, attachTo: document.body });
  await flushPromises();
  const toggle = wrapper.get("[data-design-hints]");
  const list = wrapper.get(`[id="${toggle.attributes("aria-controls")}"]`);
  const shownItems = () => wrapper.findAll("li").filter((x) => x.isVisible());

  expect(toggle.element.tagName).toBe("BUTTON");
  expect(toggle.text()).toBe("Style hints, which don't stop the CSS from being saved: 2");
  expect(toggle.attributes("aria-expanded")).toBe("false");
  expect(list.isVisible()).toBe(false);
  expect(shownItems().map((x) => x.text())).toEqual(["index.scss:1No imports."]);

  await toggle.trigger("click");
  expect(toggle.attributes("aria-expanded")).toBe("true");
  expect(shownItems()).toHaveLength(3);

  await toggle.trigger("click");
  expect(list.isVisible()).toBe(false);
});

it("names a problem of a whole file by the file alone", async () => {
  fakePlatform()
    .on("GET", "/api/site-builder/theme/designs", { designs: [{ name: "sb-acme", sourcesHash: "h1", deleted: false }], choice: { draft: "sb-acme" }, limit: 20 })
    .on("GET", SOURCES, { name: "sb-acme", files: { "designs/sb-acme/index.scss": "" }, sourcesHash: "h1", stale: false })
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
  design.onBuilt({
    theme: "sb-acme",
    sourcesHash: "h1",
    builtWith: "2.40.0",
    css: "",
    violations: [{ file: "index.scss", line: 0, rule: "css/empty", message: "No CSS." }],
    hints: [{ file: "blocks.scss", line: 0, rule: "style/empty", message: "No rules." }],
  });
  const wrapper = mount(ThemeDesignStatus, { props: { design, connected: true } });

  expect(wrapper.findAll("code").map((x) => x.text())).toEqual(["index.scss", "blocks.scss"]);
});
