import { afterEach, describe, expect, it, vi } from "vitest";
import { effectScope, nextTick, ref } from "vue";
import { basePreset, ownDesignLook, sceneDocument, sceneLookFiles, sceneLookRequest, sceneMarkup } from "../../src/modules/designer/designScene";
import { parsePreviewMessage, type DesignerMessage, type SceneKit, type StorefrontPresets } from "../../src/modules/designer/previewMessages";
import * as api from "../../src/modules/designer/api";
import { SCENE_ANSWER_MS, useDesignScenes } from "../../src/modules/designer/useDesignScenes";

const KIT: SceneKit = {
  builtWith: "2.40.0",
  html: '<header class="vc-header">Shop</header><div class="vc-product-card"><button class="vc-button">Add</button></div>',
  css: ".vc-button { color: var(--color-primary-500); }",
  cssHrefs: [],
  designs: { soft: 'html[data-design="soft"] .vc-button { border-radius: 99px; }' },
  designFonts: { soft: ["https://fonts.googleapis.com/css2?family=Manrope"] },
};
afterEach(() => vi.restoreAllMocks());

const PRESETS: StorefrontPresets = {
  presets: [
    { name: "default", light: { color_primary_500: "#000000", color_secondary_500: "#111111" }, dark: { color_primary_500: "#ffffff" } },
    { name: "coffee", light: { color_primary_500: "#6f4e37" } },
  ],
  active: "default",
};
const LOOK = { id: "scene-1", css: ":root { --color-primary-500: #f00; }" };

describe("the scene's document", () => {
  it("styles the kit's markup with the storefront's CSS, the built-in design's and its look, in that order", () => {
    const doc = sceneDocument({ kit: KIT, design: "soft", look: LOOK, base: "https://shop.example/" });

    expect(doc).toContain('<html lang="en" data-design="soft">');
    expect(doc).toContain('<base href="https://shop.example/">');
    const at = (text: string) => doc.indexOf(text);
    expect(at(KIT.css)).toBeGreaterThan(0);
    expect(at(KIT.designs.soft)).toBeGreaterThan(at(KIT.css));
    expect(at(LOOK.css)).toBeGreaterThan(at(KIT.designs.soft));
    expect(doc).toContain('<button class="vc-button">Add</button>');
  });

  it("links the storefront's style sheets of other origins ahead of its own CSS", () => {
    const doc = sceneDocument({ kit: { ...KIT, cssHrefs: ["https://cdn.example/kit.css", "javascript:x()"] }, design: "soft", look: LOOK });

    expect(doc).toContain('<link rel="stylesheet" crossorigin="anonymous" href="https://cdn.example/kit.css">');
    expect(doc).not.toContain("javascript:");
    expect(doc.indexOf("https://cdn.example/kit.css")).toBeLessThan(doc.indexOf(KIT.css));
  });

  it("links a built-in design's fonts in its own scene only", () => {
    const soft = sceneDocument({ kit: KIT, design: "soft", look: LOOK });
    const classic = sceneDocument({ kit: KIT, design: "classic", look: LOOK });

    expect(soft).toContain('href="https://fonts.googleapis.com/css2?family=Manrope"');
    expect(classic).not.toContain("Manrope");
    expect(sceneDocument({ kit: KIT, design: "sb-acme", designCss: "", look: LOOK })).not.toContain("<link");
  });

  it("takes an own design's CSS as built, not a built-in one's, and marks the dark scheme", () => {
    const doc = sceneDocument({ kit: KIT, design: "sb-acme", designCss: 'html[data-design="sb-acme"] .vc-button { color: teal; }', look: LOOK, dark: true });

    expect(doc).toContain('<html lang="en" data-design="sb-acme" data-preset="sb-acme" class="dark">');
    expect(doc).toContain("color: teal");
    expect(doc).not.toContain("border-radius: 99px");
    expect(doc).not.toContain("<base");
  });

  it("names the preset shown, whose rules the storefront's CSS scopes to it: an own design's is its own", () => {
    const html = (design: string, preset?: string) => sceneDocument({ kit: KIT, design, look: LOOK, preset }).split("\n")[1];

    expect(html("soft", "coffee")).toBe('<html lang="en" data-design="soft" data-preset="coffee">');
    expect(html("sb-acme", "coffee")).toBe('<html lang="en" data-design="sb-acme" data-preset="sb-acme">');
    expect(html("soft", 'a"b')).toBe('<html lang="en" data-design="soft" data-preset="a&quot;b">');
  });

  it("keeps a style sheet from closing its element", () => {
    const doc = sceneDocument({ kit: { ...KIT, css: ".a{}</style><script>alert(1)</script>" }, design: "classic", look: LOOK });

    expect(doc).not.toContain("</style><script>");
    expect(new DOMParser().parseFromString(doc, "text/html").querySelectorAll("script")).toHaveLength(0);
  });

  it("drops from the kit's markup what could run or navigate, and links that are not web addresses", () => {
    const markup = sceneMarkup(
      '<a href="javascript:alert(1)" onclick="x()">a</a><img src="data:image/png;base64,AA" onerror="x()"><script>x()</script><iframe src="https://e.example"></iframe><meta http-equiv="refresh" content="0">',
    );

    expect(markup).toBe('<a>a</a><img src="data:image/png;base64,AA">');
    expect(sceneDocument({ kit: { ...KIT, designFonts: { soft: ["javascript:x()"] } }, design: "soft", look: LOOK, base: "javascript:x()" })).not.toContain("javascript:");
  });

  it("sends of an own design's folder only the files of its look", () => {
    const files = {
      "assets/presets/sb-acme.json": "{}",
      "assets/presets/sb-acme.dark.json": "{}",
      "designs/sb-acme/styles.json": "{}",
      "designs/sb-acme/design.json": '{"fonts":[]}',
      "designs/sb-acme/index.scss": "",
      "designs/sb-acme/_tokens.scss": "",
    };

    expect(Object.keys(sceneLookFiles("sb-acme", files)).sort()).toEqual([
      "assets/presets/sb-acme.dark.json",
      "assets/presets/sb-acme.json",
      "designs/sb-acme/design.json",
      "designs/sb-acme/styles.json",
    ]);
  });
});

describe("a scene's look", () => {
  const [DEFAULT, COFFEE] = PRESETS.presets;

  it("puts the store's palette over the active preset and an own design's over the default one, as the storefront does, and has no dark scheme without dark colors of its own", () => {
    expect(basePreset(PRESETS, "soft")).toBe(DEFAULT);
    expect(basePreset({ ...PRESETS, active: "coffee" }, "soft")).toBe(COFFEE);
    expect(basePreset({ ...PRESETS, active: "coffee" }, "sb-acme")).toBe(DEFAULT);
    expect(basePreset({ ...PRESETS, active: "gone" }, "soft")).toBe(DEFAULT);

    expect(sceneLookRequest(DEFAULT, null, null)).toEqual({ preset: DEFAULT.light, darkPreset: DEFAULT.dark });
    expect(sceneLookRequest(DEFAULT, { light: { color_primary_500: "#f00" } }, { tokens: { a: "1" } })).toEqual({
      preset: { color_primary_500: "#f00", color_secondary_500: "#111111" },
      styles: { tokens: { a: "1" } },
    });
    expect(sceneLookRequest(DEFAULT, { light: {}, dark: { color_secondary_500: "#222222" } }, null)).toEqual({
      preset: DEFAULT.light,
      darkPreset: { color_primary_500: "#ffffff", color_secondary_500: "#222222" },
    });
  });

  it("reads an own design's presets, styles and fonts from its folder", () => {
    const files = {
      "assets/presets/sb-acme.json": '{"color_primary_500":"#0f0","x":1}',
      "assets/presets/sb-acme.dark.json": "not json",
      "designs/sb-acme/styles.json": '{"shadow":"none"}',
      "designs/sb-acme/design.json": '{"fonts":["https://fonts.googleapis.com/css2?family=Lora"]}',
    };

    expect(ownDesignLook("sb-acme", files)).toEqual({
      palette: { light: { color_primary_500: "#0f0" } },
      styles: { shadow: "none" },
      fonts: ["https://fonts.googleapis.com/css2?family=Lora"],
    });
  });
});

describe("the preview's scene messages", () => {
  it("reads the kit and a look, and drops a malformed one", () => {
    const { cssHrefs: _cssHrefs, designFonts: _designFonts, ...older } = KIT;
    expect(parsePreviewMessage({ source: "preview", type: "sceneKit", data: older })).toEqual({
      type: "sceneKit",
      kit: { ...KIT, cssHrefs: [], designFonts: {} },
    });
    expect(parsePreviewMessage({ source: "preview", type: "sceneKit", data: KIT })).toEqual({ type: "sceneKit", kit: KIT });
    expect(parsePreviewMessage({ source: "preview", type: "sceneKit", data: { ...KIT, designFonts: { soft: "x" } } })).toBeUndefined();
    expect(parsePreviewMessage({ source: "preview", type: "sceneKit", data: { ...KIT, cssHrefs: ["https://cdn.example/kit.css"] } })).toEqual({
      type: "sceneKit",
      kit: { ...KIT, cssHrefs: ["https://cdn.example/kit.css"] },
    });
    expect(parsePreviewMessage({ source: "preview", type: "sceneLook", data: { id: "scene-1", css: "" } })).toEqual({
      type: "sceneLook",
      look: { id: "scene-1", css: "" },
    });
    vi.spyOn(console, "warn").mockImplementation(() => undefined);
    expect(parsePreviewMessage({ source: "preview", type: "sceneKit", data: { ...KIT, designs: { soft: 1 } } })).toBeUndefined();
  });
});

describe("the scenes", () => {
  function setup(folder?: Record<string, string>, dark = false) {
    const sent: DesignerMessage[] = [];
    const draws = ref<boolean | undefined>(false);
    const presets = ref<StorefrontPresets | undefined>(PRESETS);
    const scope = effectScope();
    const scenes = scope.run(() =>
      useDesignScenes({
        storeId: () => "store",
        draws: () => draws.value,
        frontendVersion: () => "2.40.0",
        send: (message) => sent.push(message),
        storeLook: () => ({ palette: { light: { color_primary_500: "#f00" } }, styles: null }),
        presets: () => presets.value,
        openFolder: () => folder,
        storefrontUrl: () => "https://shop.example/",
        dark: () => dark,
      }),
    )!;
    const looks = () => sent.flatMap((x) => (x.type === "sceneLook" ? [x.id] : []));
    return { sent, draws, presets, scenes, scope, looks };
  }

  it("asks for the kit once the preview draws scenes, and not again from a reloaded preview of the same storefront", async () => {
    const { sent, draws, scenes, scope } = setup();
    expect(sent).toEqual([]);

    draws.value = true;
    await nextTick();
    scenes.onKit(KIT);
    draws.value = false;
    await nextTick();
    draws.value = true;
    await nextTick();

    expect(sent).toEqual([{ type: "sceneKit" }]);
    scope.stop();
  });

  it("draws a built-in design with the store's palette over the active preset, once the preview has given its presets", async () => {
    const { sent, draws, presets, scenes, scope } = setup();
    presets.value = undefined;
    draws.value = true;
    await nextTick();
    scenes.onKit(KIT);

    const drawn = scenes.scene("soft");
    await nextTick();
    expect(sent.some((x) => x.type === "sceneLook")).toBe(false);
    presets.value = PRESETS;
    await nextTick();
    await nextTick();
    const request = sent.find((x) => x.type === "sceneLook");
    expect(request).toEqual({ type: "sceneLook", id: expect.any(String), preset: { color_primary_500: "#f00", color_secondary_500: "#111111" } });
    scenes.onLook({ ...LOOK, id: request?.type === "sceneLook" ? request.id : "" });

    const scene = await drawn;
    expect("srcdoc" in scene && scene.srcdoc).toContain(KIT.designs.soft);
    expect("srcdoc" in scene && scene.srcdoc).toContain('data-preset="default"');
    scope.stop();
  });

  it("asks for an own design's look over the default preset with its fonts, which the look's CSS then holds", async () => {
    const lora = "https://fonts.googleapis.com/css2?family=Lora";
    vi.spyOn(api, "loadThemeDesignCss").mockResolvedValue(".a {}");
    const { sent, draws, presets, scenes, scope } = setup({ "designs/sb-acme/design.json": JSON.stringify({ fonts: [lora] }) });
    presets.value = { ...PRESETS, active: "coffee" };
    draws.value = true;
    await nextTick();
    scenes.onKit(KIT);

    const drawn = scenes.scene("sb-acme");
    await vi.waitFor(() => expect(sent.at(-1)).toMatchObject({ type: "sceneLook", fonts: [lora], preset: PRESETS.presets[0].light }));
    const request = sent.at(-1);
    scenes.onLook({ id: request?.type === "sceneLook" ? request.id : "", css: `@import url("${lora}");` });

    const scene = await drawn;
    expect("srcdoc" in scene && scene.srcdoc).toContain(`@import url("${lora}");`);
    expect("srcdoc" in scene && scene.srcdoc).not.toContain("<link");
    scope.stop();
  });

  it("draws two scenes at once, and the next as one of them is drawn", async () => {
    const { draws, scenes, scope, looks } = setup();
    draws.value = true;
    await nextTick();
    scenes.onKit(KIT);

    const drawn = ["soft", "classic", "soft"].map((x) => scenes.scene(x));
    await nextTick();
    expect(looks()).toHaveLength(2);

    scenes.onLook({ ...LOOK, id: looks()[0] });
    await drawn[0];
    await nextTick();
    expect(looks()).toHaveLength(3);
    looks()
      .slice(1)
      .forEach((id) => scenes.onLook({ ...LOOK, id }));
    await Promise.all(drawn);
    scope.stop();
  });

  it("skips a scene nobody wants when its turn comes, and hands the turn on", async () => {
    const { draws, scenes, scope, looks } = setup();
    draws.value = true;
    await nextTick();
    scenes.onKit(KIT);
    let wanted = true;
    const drawn = [scenes.scene("soft"), scenes.scene("soft"), scenes.scene("classic", () => wanted), scenes.scene("soft")];
    await nextTick();

    wanted = false;
    scenes.onLook({ ...LOOK, id: looks()[0] });
    expect(await drawn[2]).toBeUndefined();
    await vi.waitFor(() => expect(looks()).toHaveLength(3));

    looks().forEach((id) => scenes.onLook({ ...LOOK, id }));
    expect(await drawn[3]).toHaveProperty("srcdoc");
    scope.stop();
  });

  it("does not wait for a look asked of a preview that is gone", async () => {
    const { draws, scenes, scope, looks } = setup();
    draws.value = true;
    await nextTick();
    scenes.onKit(KIT);
    const drawn = scenes.scene("soft");
    await vi.waitFor(() => expect(looks()).toHaveLength(1));

    draws.value = undefined;

    expect(await drawn).toEqual({ unavailable: "unanswered" });
    scope.stop();
  });

  it.each([
    ["stays light without dark colors, as the storefront does", {}, false],
    ["is dark with them", { "assets/presets/sb-acme.dark.json": '{"color_primary_500":"#0f0"}' }, true],
  ])("with the dark scheme on, %s", async (_, folder, dark) => {
    vi.spyOn(api, "loadThemeDesignCss").mockResolvedValue(".a {}");
    const { draws, scenes, scope, looks } = setup(folder, true);
    draws.value = true;
    await nextTick();
    scenes.onKit(KIT);
    const drawn = scenes.scene("sb-acme");
    await vi.waitFor(() => expect(looks()).toHaveLength(1));
    scenes.onLook({ ...LOOK, id: looks()[0] });

    const scene = await drawn;
    expect(scene && "srcdoc" in scene && scene.srcdoc.includes('class="dark"')).toBe(dark);
    scope.stop();
  });

  it("draws nothing while the preview draws no scenes, and waits while it is not connected", async () => {
    const { scenes, scope } = setup();
    expect(await scenes.scene("soft")).toEqual({ unavailable: "unsupported" });
    scope.stop();

    const waiting = effectScope();
    const connecting = waiting.run(() =>
      useDesignScenes({
        storeId: () => "store",
        draws: () => undefined,
        frontendVersion: () => undefined,
        send: () => undefined,
        storeLook: () => ({ palette: null, styles: null }),
        presets: () => undefined,
        storefrontUrl: () => undefined,
      }),
    )!;
    expect(await connecting.scene("soft")).toEqual({ unavailable: "connecting" });
    waiting.stop();
  });

  it("draws a scene again once a kit that came too late for it is here", async () => {
    vi.useFakeTimers();
    try {
      const { draws, scenes, scope } = setup();
      draws.value = true;
      await nextTick();
      const drawn = scenes.scene("soft");
      const before = scenes.revision("soft");
      await vi.advanceTimersByTimeAsync(SCENE_ANSWER_MS);
      expect(await drawn).toEqual({ unavailable: "unanswered" });
      expect(scenes.revision("soft")).toBe(before);

      scenes.onKit(KIT);

      expect(scenes.revision("soft")).not.toBe(before);
      scope.stop();
    } finally {
      vi.useRealTimers();
    }
  });

  it("draws a scene again, and only it, with a look that came too late for it, until the preview reloads", async () => {
    vi.useFakeTimers();
    try {
      const { sent, draws, scenes, scope } = setup();
      const asked = () => sent.flatMap((x) => (x.type === "sceneLook" ? [x.id] : []));
      const revisions = () => ["soft", "classic"].map((x) => scenes.revision(x));
      draws.value = true;
      await nextTick();
      scenes.onKit(KIT);
      const [soft, classic] = revisions();
      const drawn = scenes.scene("soft");
      await vi.advanceTimersByTimeAsync(SCENE_ANSWER_MS);
      expect(await drawn).toEqual({ unavailable: "unsupported" });

      scenes.onLook({ ...LOOK, id: asked()[0] });

      expect(scenes.revision("soft")).not.toBe(soft);
      expect(scenes.revision("classic")).toBe(classic);
      expect(await scenes.scene("soft")).toHaveProperty("srcdoc");
      expect(asked()).toHaveLength(1);

      draws.value = false;
      await nextTick();
      draws.value = true;
      await nextTick();
      expect(revisions()).toEqual([soft, classic]);
      scope.stop();
    } finally {
      vi.useRealTimers();
    }
  });

  it("draws a scene again when the store's look, the active preset, the scheme or the preview's support changes", () => {
    const { scenes, scope } = setup();

    expect(scenes.revision("soft")).toBe(JSON.stringify([{ palette: { light: { color_primary_500: "#f00" } }, styles: null }, "default", false, false, false, null]));
    expect(scenes.revision("sb-acme")).toBe(JSON.stringify(["", "default", false, false, false, null]));
    scope.stop();
  });
});

describe("the preview's presets", () => {
  it("reads the storefront's presets and the active one, leaving out a preset it cannot read", () => {
    const data = {
      presets: [{ name: "default", light: { color_primary_500: "#000" }, dark: { color_primary_500: "#fff" } }, { name: "broken", light: "x" }, { name: "coffee", light: {} }],
      active: "default",
    };

    expect(parsePreviewMessage({ source: "preview", type: "presets", data })).toEqual({
      type: "presets",
      presets: {
        presets: [
          { name: "default", light: { color_primary_500: "#000" }, dark: { color_primary_500: "#fff" } },
          { name: "coffee", light: {} },
        ],
        active: "default",
      },
    });
    expect(parsePreviewMessage({ source: "preview", type: "presets", data: { presets: "x" } })).toBeUndefined();
  });
});
