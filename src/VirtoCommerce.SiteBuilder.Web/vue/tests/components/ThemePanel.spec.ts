import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { flushPromises, mount, type VueWrapper } from "@vue/test-utils";
import { effectScope, markRaw, ref, watch } from "vue";
import StylesPanel from "../../src/modules/designer/components/StylesPanel.vue";
import ThemePanel from "../../src/modules/designer/components/ThemePanel.vue";
import { PaletteTokensKey, PickAssetKey } from "../../src/modules/designer/types";
import { PALETTE_CHECK_DEBOUNCE_MS, type PaletteFailure } from "../../src/modules/designer/paletteContrast";
import type { ThemeDesign } from "../../src/modules/designer/themeDesign";
import type { StyleTokens } from "../../src/modules/designer/themeStyles";
import { useThemeDesign } from "../../src/modules/designer/useThemeDesign";
import { useThemeLook } from "../../src/modules/designer/useThemeLook";
import { fakePlatform, status, themeFileAnswer, type FakePlatform } from "./support/fakePlatform";
import { VcSelect } from "./support/vcShellUi";

const STORE = "B2B-store";
const TOKENS = { light: ["color_primary_500", "color_neutral_50"], dark: ["color_primary_500"] };

const failure = (text: string): PaletteFailure => ({
  scheme: "light",
  pair: "button-solid-primary",
  text,
  background: "color_primary_500",
  textColor: "#ffffff",
  backgroundColor: "#f99e24",
  ratio: 2.11,
  minimumRatio: 4.5,
});

let platform: FakePlatform;
let scope: ReturnType<typeof effectScope>;

beforeEach(() => {
  vi.useFakeTimers();
  platform = fakePlatform()
    .on("GET", "/api/site-builder/designer/theme-file", themeFileAnswer({ "default/config/palette.json": { color_primary_500: "#f99e24" } }))
    .on("POST", "/api/site-builder/theme/palette/check", { failures: [failure("color_neutral_50")], unchecked: 1 })
    .on("POST", "/api/site-builder/theme/palette", {
      light: { color_primary_500: "#a25c27", color_neutral_50: "#f7f7f7" },
      dark: { color_primary_500: "#f99e24" },
      failures: [failure("color_vc_text_solid_primary")],
    })
    .install();
  scope = effectScope();
});

afterEach(() => {
  scope.stop();
  vi.useRealTimers();
});

async function mountPanel(provide: Record<symbol, unknown> = {}) {
  const look = scope.run(() => useThemeLook())!;
  await look.load(STORE, "default");
  const wrapper = mount(ThemePanel, { props: { look, storeId: STORE, paletteTokens: TOKENS }, global: { provide } });
  await settle();
  return { wrapper, look };
}

async function settle() {
  await vi.advanceTimersByTimeAsync(PALETTE_CHECK_DEBOUNCE_MS + 10);
  await flushPromises();
}

const checks = () => platform.to("/api/site-builder/theme/palette/check", "POST");
const failingTexts = (wrapper: VueWrapper) => wrapper.findAll(".pd-theme__pair-text > span:first-child").map((x) => x.text());

describe("ThemePanel: an own design open", () => {
  // the open one's sources could not be read, which locks as well
  async function openOwnDesign(wrapper: VueWrapper) {
    platform
      .on("GET", "/api/site-builder/theme/designs", { designs: [{ name: "sb-acme", sourcesHash: "h1", deleted: false }], choice: { draft: "sb-acme" }, limit: 20 })
      .on("GET", "/api/site-builder/theme/design/sources", status(500));
    const design = scope.run(() =>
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
    await design.load(STORE);
    // setProps would unwrap the refs in it, which the page passes as they are
    await wrapper.setProps({ design: markRaw(design) });
    scope.run(() => watch(design.locked, (designLocked) => void wrapper.setProps({ designLocked }), { immediate: true, flush: "sync" }));
    await wrapper.vm.$nextTick();
    return design;
  }

  it("lets nothing be edited without the design's sources, as the edits would go to the store's look", async () => {
    const { wrapper } = await mountPanel();
    const fields = () => wrapper.find("[data-look-colors]").attributes("inert");
    expect(fields()).toBeUndefined();

    const design = await openOwnDesign(wrapper);
    expect(fields()).toBeDefined();

    // as while a history version is shown
    await wrapper.setProps({ design: undefined });
    expect(fields()).toBeDefined();

    await design.open("soft");
    expect(fields()).toBeUndefined();
  });

  it("lets the store go back to the default of a storefront that offers no designs, and says that it did", async () => {
    let draft: string | undefined = "soft";
    platform
      .on("GET", "/api/site-builder/theme/designs", () => ({ designs: [], choice: { draft }, limit: 20 }))
      .on("PUT", "/api/site-builder/theme/design/choice", () => {
        draft = undefined;
        return { files: {}, stale: false };
      });
    const { wrapper } = await mountPanel();
    const design = scope.run(() =>
      useThemeDesign({
        builds: () => false,
        connected: () => false,
        send: () => {},
        frontendVersion: () => undefined,
        designs: () => [],
        catalogHash: () => undefined,
        maySave: true,
      }),
    )!;
    await design.load(STORE);
    await wrapper.setProps({ design: markRaw(design) });
    expect(wrapper.find("[data-design-create]").exists()).toBe(false);

    await wrapper.find("[data-design-use-default]").trigger("click");
    await settle();

    expect(wrapper.find("[data-design-use-default]").exists()).toBe(false);
    expect(wrapper.find("[data-design-default]").text()).toBe("The storefront's default design shows until you choose one.");
  });

  it("lets one who may not save a design only look at the open one, and says so at its colors and styles", async () => {
    const { wrapper, look } = await mountPanel();
    const inert = () => [wrapper.find("[data-look-colors]"), wrapper.findComponent(StylesPanel)].map((x) => x.attributes("inert") !== undefined);
    const reasons = () => wrapper.findAll("[data-look-read-only]").map((x) => x.text());
    await wrapper.setProps({ designReadOnly: true });
    expect([inert(), reasons()]).toEqual([[false, false], []]);

    look.setDesign({ name: "sb-acme", title: "Acme", files: {}, sourcesHash: "h1", stale: false });
    await flushPromises();
    expect([inert(), reasons()]).toEqual([[true, true], Array(2).fill("You don't have permission to change the store's design.")]);

    await wrapper.setProps({ designReadOnly: false });
    expect([inert(), reasons()]).toEqual([[false, false], []]);
  });

  const ACME = { name: "sb-acme", title: "Acme", files: {}, sourcesHash: "h1", stale: false, isLive: true };

  it("lets no own design be edited without the permission to save it, and says so", async () => {
    const { wrapper, look } = await mountPanel();
    const design = await openOwnDesign(wrapper);
    await wrapper.setProps({ designReadOnly: true });
    look.setDesign(ACME);
    await settle();

    expect(wrapper.find("[data-look-colors]").attributes("inert")).toBeDefined();
    expect(wrapper.findAll("[data-look-read-only]").length + wrapper.findAll("[data-look-unread]").length).toBe(2);

    look.setDesign(undefined);
    await design.open("soft");
    await settle();
    expect(wrapper.find("[data-look-colors]").attributes("inert")).toBeUndefined();
    expect(wrapper.find("[data-look-read-only]").exists()).toBe(false);
  });

  it("holds the way back to the published design while it runs", async () => {
    const { wrapper, look } = await mountPanel();
    const design = await openOwnDesign(wrapper);
    look.setDesign(ACME);
    platform.on("POST", "/api/site-builder/theme/design/reset", status(500));
    await settle();
    const button = () => wrapper.find("[data-reset-design-look]");
    expect(button().attributes("disabled")).toBeUndefined();

    const resetting = design.resetLook();
    await wrapper.vm.$nextTick();
    expect(button().attributes("disabled")).toBeDefined();
    await resetting;
    await settle();

    expect(button().attributes("disabled")).toBeUndefined();
  });

  it("says whose the colors and styles are", async () => {
    const { wrapper, look } = await mountPanel();
    const scopes = () => wrapper.findAll("[data-look-scope]").map((x) => x.text());
    const wholeStore = () => wrapper.find("[data-theme-scope]").exists();
    expect(scopes()).toEqual([]);
    expect(wholeStore()).toBe(true);

    const design = await openOwnDesign(wrapper);
    await design.open("soft");
    expect(scopes()).toEqual(Array(2).fill("Shared by the built-in designs: Classic, Soft."));

    look.setDesign({ name: "sb-acme", title: "Acme", files: {}, sourcesHash: "h1", stale: false });
    await flushPromises();
    expect(scopes()).toEqual(['Colors of the design "Acme": only it shows them.', 'Fonts and styles of the design "Acme": only it shows them.']);
    expect(wholeStore()).toBe(false);
  });

  it.each([
    ["the storefront offers designs", ["classic", "soft"]],
    ["it offers none", []],
  ])("says at the colors and the styles that the design could not be loaded, which locks them, when %s", async (_, offered) => {
    const { wrapper } = await mountPanel();
    const reasons = () => wrapper.findAll("[data-look-unread]").map((x) => x.text());
    expect(reasons()).toEqual([]);

    const design = await openOwnDesign(wrapper, offered);
    expect(reasons()).toEqual(Array(2).fill("The design couldn't be loaded."));

    await design.open("soft");
    expect(reasons()).toEqual([]);
  });

  it("drops a style typed out of range, which would hold the store's Save while its field is out of reach", async () => {
    const { wrapper, look } = await mountPanel();
    await wrapper.setProps({ styleTokens: { vc_radius: { type: "length", level: "basic" } } satisfies StyleTokens });
    const field = wrapper.find('[data-style-token="vc_radius"] input');
    await field.setValue("200");
    expect(look.styles.outOfRange.value).toBeDefined();

    await openOwnDesign(wrapper);
    expect(look.styles.outOfRange.value).toBeUndefined();
  });

  it("drops a style typed out of range in a design once another takes its place", async () => {
    const { wrapper, look } = await mountPanel();
    await wrapper.setProps({ styleTokens: { vc_radius: { type: "length", level: "basic" } } satisfies StyleTokens });
    const own = (theme: string): ThemeDesign => ({ name: theme, title: theme, files: {}, sourcesHash: `${theme}-h1`, stale: false });
    look.setDesign(own("sb-acme"));
    await flushPromises();
    await wrapper.find('[data-style-token="vc_radius"] input').setValue("200");
    expect(look.styles.outOfRange.value).toBeDefined();

    look.setDesign(own("sb-spring"));
    await flushPromises();
    expect(look.styles.outOfRange.value).toBeUndefined();
  });
});

describe("ThemePanel: palette contrast", () => {
  it("checks the palettes once they are loaded", async () => {
    const { wrapper } = await mountPanel();

    expect(checks()).toHaveLength(1);
    expect(failingTexts(wrapper)).toEqual(["Neutral 50 on Primary 500"]);
  });

  it("shows what the generator found right away, then checks the generated palettes for the pairs it can't; an edit after it is checked", async () => {
    const { wrapper, look } = await mountPanel();

    await wrapper.findAll("button").find((x) => x.text() === "Generate")!.trigger("click");
    await flushPromises();
    expect(platform.to("/api/site-builder/theme/palette", "POST")).toHaveLength(1);
    expect(look.look.value.light.color_primary_500).toBe("#a25c27");
    expect(checks()).toHaveLength(1);
    expect(failingTexts(wrapper)).toEqual(["Vc text solid primary on Primary 500"]);

    await settle();
    expect(checks()).toHaveLength(2);
    expect(failingTexts(wrapper)).toEqual(["Neutral 50 on Primary 500"]);

    look.setColor("light", "color_neutral_50", "#ffffff");
    await settle();
    expect(checks()).toHaveLength(3);
  });
});

describe("ThemePanel: brand images", () => {
  it("opens the picker on images for the logos and the favicon", async () => {
    const pickAsset = vi.fn(async (_acceptedTypes?: string[]) => undefined);
    const { wrapper } = await mountPanel({ [PickAssetKey as symbol]: pickAsset });

    for (const select of wrapper.findAll("button").filter((x) => x.text() === "Select")) await select.trigger("click");
    await flushPromises();

    expect(pickAsset.mock.calls.map(([types]) => types)).toEqual([["image/*"], ["image/*"], ["image/*"]]);
  });
});

describe("ThemePanel: styles", () => {
  const STYLE_TOKENS: StyleTokens = {
    vc_base_font_family: { type: "font", level: "basic" },
    vc_heading_text_transform: { type: "text-transform", level: "basic" },
    vc_radius: { type: "length", level: "basic" },
    vc_frame_bg_color: { type: "color", level: "basic" },
    vc_chip_radius: { type: "length", level: "advanced" },
  };

  async function mountStyles(styles: unknown, provide: Record<symbol, unknown> = {}) {
    platform.on("GET", "/api/site-builder/designer/theme-file", themeFileAnswer({ "default/config/styles.json": styles }));
    const look = scope.run(() => useThemeLook())!;
    await look.load(STORE, "default");
    const wrapper = mount(ThemePanel, { props: { look, storeId: STORE, paletteTokens: TOKENS, styleTokens: STYLE_TOKENS }, global: { provide } });
    await settle();
    return { wrapper, look };
  }

  it("has a field for each basic token and none for the advanced ones, and says an agent can change more", async () => {
    const { wrapper } = await mountStyles({ tokens: { vc_chip_radius: "2px" } });

    expect(wrapper.findAll("[data-style-token]").map((x) => x.attributes("data-style-token"))).toEqual([
      "vc_base_font_family",
      "vc_heading_text_transform",
      "vc_radius",
      "vc_frame_bg_color",
    ]);
    expect(wrapper.find("[data-styles-agent-hint]").exists()).toBe(true);
    expect(wrapper.find("[data-styles-agent-count]").exists()).toBe(true);
  });

  it("an edited value goes into the draft as it is typed, with px for a bare number, and waits for Save", async () => {
    const { wrapper, look } = await mountStyles(undefined);
    const input = wrapper.find('[data-style-token="vc_radius"] input');

    await input.setValue("12");

    expect((input.element as HTMLInputElement).value).toBe("12");
    expect(look.draft.value?.styles).toEqual({ tokens: { vc_radius: "12px" } });
    expect(look.dirty.value).toBe(true);
    expect(look.pending().map((x) => [x.part, x.file.path])).toEqual([["styles", "default/config/styles.json"]]);

    await input.trigger("blur");
    expect((input.element as HTMLInputElement).value).toBe("12px");
  });

  it("leaves valid and empty fields unmarked, and shows a length's range and the font family's rule as hints", async () => {
    const { wrapper } = await mountStyles({ tokens: { vc_radius: "4px" } });
    const radius = wrapper.find('[data-style-token="vc_radius"]');
    const family = wrapper.find("[data-font-family]");

    expect(radius.find("input").attributes("aria-invalid")).not.toBe("true");
    expect(radius.text()).toContain("From 0px to 64px, or the equivalent in rem.");
    expect(family.find("input").attributes("aria-invalid")).not.toBe("true");
    expect(family.text()).toContain("Only Latin letters, digits and spaces.");
    expect(wrapper.find('[role="alert"]').exists()).toBe(false);

    await family.find("input").setValue("Acme Sans 2");
    expect(family.find("input").attributes("aria-invalid")).not.toBe("true");

    await family.find("input").setValue("Acme-Sans");
    expect(family.find("input").attributes("aria-invalid")).toBe("true");
  });

  it("keeps a value out of range in the field only, marked invalid: the draft and the preview keep the last valid one", async () => {
    const { wrapper, look } = await mountStyles({ tokens: { vc_radius: "4px" } });
    const input = wrapper.find('[data-style-token="vc_radius"] input');

    await input.setValue("-0");

    expect((input.element as HTMLInputElement).value).toBe("-0");
    expect(input.attributes("aria-invalid")).toBe("true");
    expect(look.draft.value?.styles).toEqual({ tokens: { vc_radius: "4px" } });
    expect(look.dirty.value).toBe(false);

    await input.setValue("100");
    expect(look.draft.value?.styles).toEqual({ tokens: { vc_radius: "4px" } });

    await input.setValue("8");
    expect(look.draft.value?.styles).toEqual({ tokens: { vc_radius: "8px" } });
    expect(input.attributes("aria-invalid")).not.toBe("true");

    await input.setValue("-0");
    await input.trigger("blur");
    expect((input.element as HTMLInputElement).value).toBe("8px");
    expect(input.attributes("aria-invalid")).not.toBe("true");
  });

  it("names the field that shows a value out of range, so that a save does not store the token's other value; leaving the field ends it", async () => {
    const { wrapper, look } = await mountStyles({ tokens: { vc_radius: "4px" } });
    const input = wrapper.find('[data-style-token="vc_radius"] input');

    await input.setValue("20");
    expect(look.styles.outOfRange.value).toBeUndefined();

    await input.setValue("200");
    expect(look.draft.value?.styles).toEqual({ tokens: { vc_radius: "20px" } });
    expect(look.styles.outOfRange.value).toBe("Corner radius");

    await input.trigger("blur");
    expect((input.element as HTMLInputElement).value).toBe("20px");
    expect(look.styles.outOfRange.value).toBeUndefined();

    await input.setValue("200");
    wrapper.unmount();
    expect(look.styles.outOfRange.value).toBeUndefined();
  });

  it("a value the storefront has no style for can be cleared, which a save would refuse", async () => {
    const { wrapper, look } = await mountStyles({ tokens: { vc_gone: "3px", vc_radius: "4px" } });
    const field = wrapper.find('[data-style-token="vc_gone"]');

    expect(field.text()).toContain("vc_gone · not a style of this storefront");
    expect(wrapper.find("[data-styles-agent-count]").exists()).toBe(false);

    await field.find("input").setValue("");

    expect(look.pending().map((x) => x.file.content)).toEqual([{ tokens: { vc_radius: "4px" } }]);
  });

  it("a color token offers the palette's tokens with the chosen one's color, and a choice goes into the draft", async () => {
    const palette = ref({ tokens: ["color_primary_500", "color_neutral_50"], colors: { color_primary_500: "#f99e24" } });
    const { wrapper, look } = await mountStyles({ tokens: { vc_frame_bg_color: "color_primary_500" } }, { [PaletteTokensKey as symbol]: palette });
    const field = wrapper.find('[data-style-token="vc_frame_bg_color"]');
    const select = field.findComponent(VcSelect);

    expect((select.props("options") as { value: string }[]).map((x) => x.value)).toEqual(["color_primary_500", "color_neutral_50"]);
    expect(field.find(".pd-styles__swatch").attributes("style")).toMatch(/background: (rgb\(249, 158, 36\)|#f99e24)/);

    select.vm.$emit("update:modelValue", "color_neutral_50");
    expect(look.look.value.styles.tokens?.vc_frame_bg_color).toBe("color_neutral_50");
  });

  it("adds a Google font, which the font fields then offer, and removes it", async () => {
    const { wrapper, look } = await mountStyles(undefined);

    await wrapper.find("[data-font-family] input").setValue("Open Sans");
    await wrapper.find("[data-font-add]").trigger("click");
    expect(look.look.value.styles.fonts).toEqual([{ source: "google", family: "Open Sans", weights: [400, 700] }]);
    expect(wrapper.find('[data-style-token="vc_base_font_family"]').findComponent(VcSelect).props("options")).toContainEqual({ value: "Open Sans", label: "Open Sans" });

    await wrapper.find("[data-font-remove]").trigger("click");
    expect(look.draft.value?.styles).toBeNull();
  });

  it("a fifth family can't be added, a family the theme has can", async () => {
    const fonts = ["Roboto", "Lato", "Inter", "Oswald"].map((family) => ({ source: "google", family }));
    const { wrapper } = await mountStyles({ fonts });
    const add = () => wrapper.find("[data-font-add]").element as HTMLButtonElement;

    await wrapper.find("[data-font-family] input").setValue("Open Sans");
    expect(add().disabled).toBe(true);
    expect(wrapper.text()).toContain("A theme has at most 4 fonts.");

    await wrapper.find("[data-font-family] input").setValue("Lato");
    expect(add().disabled).toBe(false);
    expect(wrapper.text()).not.toContain("A theme has at most 4 fonts.");
  });

  it("says the styles wait for the preview, and that a storefront which announces none does not support them", async () => {
    const { wrapper } = await mountStyles(undefined);

    await wrapper.setProps({ styleTokens: undefined });
    expect(wrapper.text()).toContain("The styles come from the storefront preview and show once it has loaded.");

    await wrapper.setProps({ styleTokens: {} });
    expect(wrapper.text()).toContain("This storefront's version does not support the theme's styles.");
    expect(wrapper.text()).not.toContain("The styles come from the storefront preview");
  });

  it("a ninth file of a font can't be selected, a file of a weight and style it has can", async () => {
    const files = [100, 200, 300, 400, 500, 600, 700, 800].map((weight) => ({ url: `https://cdn.test/${weight}.woff2`, weight }));
    const { wrapper } = await mountStyles({ fonts: [{ source: "file", family: "Acme", files }] }, { [PickAssetKey]: vi.fn() });
    const add = () => wrapper.find("[data-font-add]").element as HTMLButtonElement;

    await wrapper.find('[data-font-source="file"]').trigger("click");
    await wrapper.find("[data-font-family] input").setValue("Acme");
    expect(add().disabled).toBe(false);
    expect(wrapper.text()).not.toContain("A font has at most 8 files.");

    await wrapper.findAll("button").find((x) => x.text() === "900")!.trigger("click");
    expect(add().disabled).toBe(true);
    expect(wrapper.text()).toContain("A font has at most 8 files.");
  });

  it("adds a font file from the asset library", async () => {
    const pick = vi.fn().mockResolvedValue("https://cdn.test/acme.woff2");
    const { wrapper, look } = await mountStyles(undefined, { [PickAssetKey]: pick });

    await wrapper.find('[data-font-source="file"]').trigger("click");
    await wrapper.find("[data-font-family] input").setValue("Acme");
    await wrapper.find("[data-font-add]").trigger("click");
    await settle();

    expect(pick).toHaveBeenCalledWith([".woff2", ".woff", ".ttf", ".otf"]);
    expect(look.look.value.styles.fonts).toEqual([{ source: "file", family: "Acme", files: [{ url: "https://cdn.test/acme.woff2", weight: 400 }] }]);
  });
});

describe("ThemePanel: presets", () => {
  it("offers the storefront's presets with the store's one pressed, and a click puts another's colors in the palette", async () => {
    const look = scope.run(() => useThemeLook())!;
    await look.load(STORE, "default");
    const presets = {
      presets: [
        { name: "default", light: { color_primary_500: "#F99E24" } },
        { name: "black-gold", light: { color_primary_500: "#c9a227", color_neutral_50: "#fafafa" }, dark: { color_primary_500: "#e0c068" } },
      ],
      active: "default",
    };
    const wrapper = mount(ThemePanel, { props: { look, storeId: STORE, paletteTokens: TOKENS, presets } });
    await settle();
    const pressed = () => wrapper.findAll("[data-preset]").map((x) => [x.text(), x.attributes("aria-pressed")]);

    expect(wrapper.text()).toContain("Start from a preset");
    expect(pressed()).toEqual([
      ["Default", "true"],
      ["Black gold", "false"],
    ]);

    await wrapper.find('[data-preset="black-gold"]').trigger("click");

    expect(look.look.value.light).toEqual({ color_primary_500: "#c9a227", color_neutral_50: "#fafafa" });
    expect(look.look.value.dark).toEqual({ color_primary_500: "#e0c068" });
    expect(pressed()).toEqual([
      ["Default", "false"],
      ["Black gold", "true"],
    ]);
  });
});

describe("ThemePanel: an own design among the presets", () => {
  it("comes first with its colors, and one entry at most is pressed", async () => {
    const { wrapper, look } = await mountPanel();
    look.setDesign({
      name: "sb-aurora",
      title: "Aurora",
      choice: "sb-aurora",
      files: { "assets/presets/sb-aurora.json": JSON.stringify({ color_primary_500: "#8b3dff" }) },
      sourcesHash: "h1",
      stale: false,
    });
    const presets = [
      { name: "violet", light: { color_primary_500: "#8B3DFF" } },
      { name: "coffee", light: { color_primary_500: "#6f4e37", color_neutral_50: "#fafafa" } },
    ];
    await wrapper.setProps({ presets: { presets, active: "violet" } });
    const entries = () => wrapper.findAll("[data-preset]");
    const pressed = () => entries().filter((x) => x.attributes("aria-pressed") === "true").map((x) => x.text());

    expect(entries().map((x) => x.text())).toEqual(["Aurora", "Violet", "Coffee"]);
    expect(entries()[0].attributes("title")).toBe("Aurora");
    expect(entries()[0].findAll(".pd-theme-presets__chip")).toHaveLength(1);
    expect(pressed()).toEqual(["Aurora"]);

    await entries()[2].trigger("click");
    expect(pressed()).toEqual(["Coffee"]);

    look.setColor("light", "color_neutral_50", "#eeeeee");
    await settle();
    expect(pressed()).toEqual([]);

    await entries()[0].trigger("click");
    expect(pressed()).toEqual(["Aurora"]);
    expect(look.look.value.light).toEqual({ color_primary_500: "#8b3dff" });

    look.setDesign(undefined);
    await settle();
    expect(entries().map((x) => x.text())).toEqual(["Violet", "Coffee"]);
  });
});

describe("ThemePanel: generating from the brand colors", () => {
  const GENERATE = "/api/site-builder/theme/palette";
  const own = (theme: string, light: Record<string, string>): ThemeDesign => ({
    name: theme,
    title: theme,
    choice: theme,
    files: { [`assets/presets/${theme}.json`]: JSON.stringify(light) },
    sourcesHash: `${theme}-hash`,
    stale: false,
  });
  const AURORA = own("sb-aurora", { color_primary_500: "#8b3dff", color_secondary_500: "#00c2a8" });
  const WALK = own("sb-walk", { color_primary_500: "#7f22fe" });

  const field = (wrapper: VueWrapper, label: string) => wrapper.find<HTMLInputElement>(`.pd-theme__generate input[aria-label="${label}"]`);
  const fields = (wrapper: VueWrapper) => [field(wrapper, "Primary color").element.value, field(wrapper, "Second color (optional)").element.value];
  const generateButton = (wrapper: VueWrapper) => wrapper.findAll("button").find((x) => x.text() === "Generate")!;

  it("shows the open design's primary, and the store's once none is open, and leaves the second color empty", async () => {
    const { wrapper, look } = await mountPanel();
    expect(fields(wrapper)).toEqual(["#f99e24", ""]);

    look.setDesign(AURORA);
    await settle();
    expect(fields(wrapper)).toEqual(["#8b3dff", ""]);

    await field(wrapper, "Second color (optional)").setValue("#00ff00");

    look.setDesign(WALK);
    await settle();
    expect(fields(wrapper)).toEqual(["#7f22fe", ""]);

    look.setDesign(undefined);
    await settle();
    expect(fields(wrapper)).toEqual(["#f99e24", ""]);
  });

  it("follows a preset put into the open design, and keeps the colors the owner generated from", async () => {
    const { wrapper, look } = await mountPanel();
    look.setDesign(WALK);
    look.applyPreset({ name: "coffee", light: { color_primary_500: "#6f4e37" } });
    await settle();
    expect(fields(wrapper)).toEqual(["#6f4e37", ""]);

    await field(wrapper, "Primary color").setValue("#123456");
    await generateButton(wrapper).trigger("click");
    await settle();

    expect(look.look.value.light.color_primary_500).toBe("#a25c27");
    expect(fields(wrapper)).toEqual(["#123456", ""]);
  });

  it("generates from a new primary alone, without the design's old secondary", async () => {
    const { wrapper, look } = await mountPanel();
    look.setDesign(AURORA);
    await settle();

    await field(wrapper, "Primary color").setValue("#0000ff");
    await generateButton(wrapper).trigger("click");
    await settle();

    const sent = platform.to(GENERATE, "POST").map((x) => x.body as { primary: string; secondary?: string | null });
    expect(sent.map((x) => [x.primary, x.secondary ?? null])).toEqual([["#0000ff", null]]);
  });

  it("keeps the colors typed through an Undo of the generated ones and an edit of a token", async () => {
    const { wrapper, look } = await mountPanel();
    look.setDesign(AURORA);
    await settle();
    await field(wrapper, "Primary color").setValue("#123456");
    await field(wrapper, "Second color (optional)").setValue("#654321");
    await generateButton(wrapper).trigger("click");
    await settle();

    look.undoColors();
    await settle();
    expect(look.look.value.light.color_primary_500).toBe("#8b3dff");
    expect(fields(wrapper)).toEqual(["#123456", "#654321"]);

    look.setColor("light", "color_primary_500", "#ff0000");
    look.setColor("light", "color_secondary_500", "#00ff00");
    await settle();
    expect(fields(wrapper)).toEqual(["#123456", "#654321"]);
  });

  it.each(["answers", "fails"])("leaves the design opened meanwhile alone when the generator %s late", async (outcome) => {
    const { wrapper, look } = await mountPanel();
    look.setDesign(AURORA);
    await settle();
    let finish!: () => void;
    const waiting = new Promise<void>((resolve) => (finish = resolve));
    platform.on("POST", GENERATE, async () => {
      await waiting;
      return outcome === "fails" ? new Response("", { status: 500 }) : { light: { color_primary_500: "#a25c27" }, dark: {}, failures: [] };
    });
    await generateButton(wrapper).trigger("click");
    expect(generateButton(wrapper).attributes("aria-busy")).toBe("true");

    look.setDesign(WALK);
    await settle();
    expect(generateButton(wrapper).attributes("aria-busy")).toBeUndefined();
    finish();
    await settle();

    expect(look.look.value.light).toEqual({ color_primary_500: "#7f22fe" });
    expect(look.dirty.value).toBe(false);
    expect(look.canUndoColors.value).toBe(false);
    expect(wrapper.find(".pd-theme__error").exists()).toBe(false);
  });

  it("has nothing to undo in a design opened after another's colors were edited", async () => {
    const { look } = await mountPanel();
    look.setDesign(AURORA);
    look.setColor("light", "color_primary_500", "#ff0000");
    expect(look.canUndoColors.value).toBe(true);

    look.setDesign(WALK);
    look.undoColors();

    expect(look.canUndoColors.value).toBe(false);
    expect(look.look.value.light).toEqual({ color_primary_500: "#7f22fe" });
  });
});
