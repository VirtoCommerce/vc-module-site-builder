import { flushPromises, mount } from "@vue/test-utils";
import { describe, expect, it } from "vitest";
import { effectScope } from "vue";
import ThemeDesignChoice from "../../src/modules/designer/components/ThemeDesignChoice.vue";
import { useThemeDesign } from "../../src/modules/designer/useThemeDesign";
import { fakePlatform } from "./support/fakePlatform";

async function mountChoice() {
  let title = "Acme";
  fakePlatform()
    .on("GET", "/api/site-builder/theme/designs", () => ({
      designs: [{ name: "sb-acme", title, base: "soft", sourcesHash: "h1", status: "new", deleted: false }],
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
  await opener().trigger("click");
  await flushPromises();
  return { wrapper, opener, input: wrapper.find<HTMLInputElement>(".pd-design-choice__rename input") };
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
