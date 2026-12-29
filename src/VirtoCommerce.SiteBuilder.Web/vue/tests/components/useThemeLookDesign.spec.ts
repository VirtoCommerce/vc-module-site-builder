import { describe, expect, it } from "vitest";
import { effectScope, nextTick } from "vue";
import { designSourcesHash, type ThemeDesign } from "../../src/modules/designer/themeDesign";
import { useThemeLook } from "../../src/modules/designer/useThemeLook";

const LIGHT = "assets/presets/sb-acme.json";
const DARK = "assets/presets/sb-acme.dark.json";
const TOKENS = "designs/sb-acme/_tokens.scss";

function acme(light: Record<string, string>, hash = "h1"): ThemeDesign {
  return {
    name: "sb-acme",
    title: "Acme",
    files: { [LIGHT]: JSON.stringify(light), [DARK]: JSON.stringify({ color_primary_500: "#111111" }), [TOKENS]: "$a: 1;" },
    sourcesHash: hash,
    stale: false,
    isLive: true,
  };
}

function lookOf(design: ThemeDesign | undefined) {
  const look = effectScope().run(() => useThemeLook({ paletteTokens: () => ({ light: ["color_primary_500"], dark: ["color_primary_500"] }) }))!;
  look.setDesign(design);
  return look;
}

describe("the Theme tab over an own design", () => {
  it("edits the design's presets and keeps the colors the storefront does not name and the keys that are no colors", () => {
    const design = acme({});
    design.files![LIGHT] = JSON.stringify({ color_primary_500: "#000000", color_vc_focus: "#123456", version: 2 });
    const look = lookOf(design);

    expect(look.design.value).toEqual({ theme: "sb-acme", title: "Acme", isLive: true });
    expect(look.look.value.light).toEqual({ color_primary_500: "#000000", color_vc_focus: "#123456" });

    look.setColor("light", "color_primary_500", "#ff0000");
    const pending = look.pendingDesign()!;

    expect(look.dirty.value).toBe(true);
    expect(look.pending()).toEqual([]);
    expect(pending.baseHash).toBe("h1");
    expect(JSON.parse(pending.files[LIGHT])).toEqual({ color_primary_500: "#ff0000", color_vc_focus: "#123456", version: 2 });
    expect(pending.files[DARK]).toBe(acme({}).files[DARK]);
    expect(pending.files[TOKENS]).toBe("$a: 1;");
  });

  it("keeps a preset's keys that are no colors, and the colors the generator does not make", () => {
    const design = acme({});
    design.files![LIGHT] = JSON.stringify({ color_primary_500: "#000000", color_vc_focus: "#123456", meta: { by: "Acme" } });
    const look = lookOf(design);

    look.applyGenerated({ light: { color_primary_500: "#00ff00" }, dark: {} } as never);

    expect(JSON.parse(look.pendingDesign()!.files[LIGHT])).toEqual({ color_primary_500: "#00ff00", color_vc_focus: "#123456", meta: { by: "Acme" } });
  });

  it("keeps the edits over the sources they were made at while others come, and reads those once the edits are dropped", () => {
    const look = lookOf(acme({ color_primary_500: "#000000" }));
    look.setColor("light", "color_primary_500", "#ff0000");

    look.setDesign(acme({ color_primary_500: "#00ff00" }, "h2"));
    expect(look.pendingDesign()!.baseHash).toBe("h1");

    look.revert();
    expect(look.dirty.value).toBe(false);
    expect(look.look.value.light).toEqual({ color_primary_500: "#00ff00" });
  });

  it("reads the sources that came meanwhile once the edits are undone, for the next save to go over those", async () => {
    const look = lookOf(acme({ color_primary_500: "#000000" }));
    look.setColor("light", "color_primary_500", "#ff0000");
    await nextTick();
    look.setDesign(acme({ color_primary_500: "#00ff00" }, "h2"));

    look.undoColors();
    await nextTick();
    expect(look.look.value.light).toEqual({ color_primary_500: "#00ff00" });
    expect(look.canUndoColors.value).toBe(false);

    look.setColor("light", "color_primary_500", "#0000ff");
    expect(look.pendingDesign()!.baseHash).toBe("h2");
  });

  it.each([
    [
      "a style set and cleared",
      (look: ReturnType<typeof lookOf>) => {
        look.styles.setToken("vc_radius", "4px");
        look.styles.setToken("vc_radius", null);
      },
    ],
    [
      "a color removed and set again",
      (look: ReturnType<typeof lookOf>) => {
        look.setColor("light", "color_primary_500", null);
        look.setColor("light", "color_primary_500", "#000000");
      },
    ],
  ])("has nothing to save after %s", (_, edit) => {
    const look = lookOf(acme({ color_primary_500: "#000000", color_accent_500: "#ffffff" }));

    edit(look);

    expect(look.dirty.value).toBe(false);
    expect(look.pendingDesign()).toBeUndefined();
  });

  it.each(["before", "after"])("undoes an edit after its save, the saved sources coming %s the answer, but not over colors changed elsewhere since", (order) => {
    const look = lookOf(acme({ color_primary_500: "#ff0000" }));
    look.setColor("light", "color_primary_500", "#0000ff");
    const save = look.pendingDesign()!;
    const next = { ...acme({}, "h2"), files: save.files };
    if (order === "before") look.setDesign(next);
    save.saved(next);
    if (order === "after") look.setDesign({ ...next });
    look.setDesign({ ...next, title: "Renamed" });
    expect(look.canUndoColors.value).toBe(true);

    look.setDesign(acme({ color_primary_500: "#00ff00" }, "h3"));

    expect(look.canUndoColors.value).toBe(false);
    look.undoColors();
    expect(look.look.value.light).toEqual({ color_primary_500: "#00ff00" });
    expect(look.pendingDesign()).toBeUndefined();
  });

  it("puts the edits over the sources as they are now after a refused save", () => {
    const look = lookOf(acme({ color_primary_500: "#000000" }));
    look.setColor("light", "color_primary_500", "#ff0000");

    look.rebaseDesign(acme({ color_primary_500: "#00ff00" }, "h2"));

    expect(look.pendingDesign()!.baseHash).toBe("h2");
    expect(look.look.value.light).toEqual({ color_primary_500: "#ff0000" });
  });

  it("saves again after a refused save only what was edited, also over kept edits and after an undo", () => {
    const now = acme({ color_primary_500: "#000000" }, "h2");
    now.files![DARK] = JSON.stringify({ color_primary_500: "#222222" });
    const first = lookOf(acme({ color_primary_500: "#000000" }));
    first.setColor("light", "color_primary_500", "#ff0000");
    const second = lookOf(now);
    second.unsavedEdits.give(first.unsavedEdits.take());
    expect(second.pendingDesign()!.baseHash).toBe("h1");

    for (const look of [first, second]) {
      look.rebaseDesign(now);

      const { files, baseHash } = look.pendingDesign()!;
      expect(baseHash).toBe("h2");
      expect(JSON.parse(files[LIGHT])).toEqual({ color_primary_500: "#ff0000" });
      expect(files[DARK]).toBe(now.files![DARK]);
    }

    first.undoColors();
    expect(first.pendingDesign()).toBeUndefined();
  });

  it.each([
    ["none, when it wrote them all", undefined, undefined],
    ["those made after it, over what it wrote", "#0000ff", "h2"],
  ])("keeps of a design replaced while its save was on its way: %s", (_, later, baseHash) => {
    const look = lookOf(acme({ color_primary_500: "#000000" }, "h1"));
    look.setColor("light", "color_primary_500", "#ff0000");
    const save = look.pendingDesign()!;
    if (later) look.setColor("light", "color_primary_500", later);
    look.setDesign(undefined);

    save.saved(acme({ color_primary_500: "#ff0000" }, "h2"));
    expect(look.waitingDesigns.value).toEqual(later ? ["sb-acme"] : []);

    look.setDesign(acme({ color_primary_500: "#ff0000" }, "h2"));
    expect(look.look.value.light).toEqual({ color_primary_500: later ?? "#ff0000" });
    expect(look.pendingDesign()?.baseHash).toBe(baseHash);
  });

  it("puts back after a refused save no token, font or key that only the other side changed, also after an undo", () => {
    const TWO = ["color_primary_500", "color_accent_500", "color_info_500", "color_new_500"];
    const STYLES = "designs/sb-acme/styles.json";
    const roboto = { source: "google", family: "Roboto" };
    const inter = { source: "google", family: "Inter" };
    const version = (light: Record<string, string>, styles: object, hash: string) => {
      const design = acme(light, hash);
      return { ...design, files: { ...design.files, [STYLES]: JSON.stringify(styles) } };
    };
    const look = effectScope().run(() => useThemeLook({ paletteTokens: () => ({ light: TWO, dark: TWO }) }))!;
    look.setDesign(
      version({ color_primary_500: "#000000", color_accent_500: "#000000", color_info_500: "#000000" }, { fonts: [roboto], tokens: { vc_radius: "4px", vc_gap: "4px", vc_base_font_family: "Roboto" } }, "h1"),
    );
    look.setColor("light", "color_primary_500", "#ff0000");
    look.setColor("dark", "color_primary_500", "#ff0000");
    look.styles.setToken("vc_radius", "8px");

    // the other side changed one color, removed another and added a third, and took another gap and font
    look.rebaseDesign(
      version({ color_primary_500: "#000000", color_accent_500: "#00ff00", color_new_500: "#0000ff" }, { fonts: [inter], tokens: { vc_radius: "4px", vc_gap: "12px", vc_base_font_family: "Inter" } }, "h2"),
    );

    const theirs = { color_accent_500: "#00ff00", color_new_500: "#0000ff" };
    expect(look.look.value.light).toEqual({ color_primary_500: "#ff0000", ...theirs });
    expect(look.look.value.styles).toEqual({ fonts: [inter], tokens: { vc_radius: "8px", vc_gap: "12px", vc_base_font_family: "Inter" } });

    look.undoColors();
    look.undoColors();
    expect(look.look.value.light).toEqual({ color_primary_500: "#000000", ...theirs });
  });

  it("edits the store's colors again once the store shows a built-in design", () => {
    const look = lookOf(acme({ color_primary_500: "#000000" }));

    look.setDesign(undefined);

    expect(look.design.value).toBeUndefined();
    expect(look.pendingDesign()).toBeUndefined();
  });

  it("hashes a folder as the server and the storefront do: by path in code-unit order", async () => {
    const a = await designSourcesHash({ b: "2", a: "1" });
    const b = await designSourcesHash({ a: "1", b: "2" });

    expect(a).toBe(b);
    expect(a).toMatch(/^[0-9a-f]{64}$/);
    expect(await designSourcesHash({ a: "1", b: "3" })).not.toBe(a);
  });
});

describe("kept edits of an own design that is not the open one", () => {
  const spring = (hash = "h1"): ThemeDesign => ({
    ...acme({ color_primary_500: "#000000" }, hash),
    name: "sb-spring",
    files: { "assets/presets/sb-spring.json": "{}" },
  });

  function keptOfAcme() {
    const look = lookOf(acme({ color_primary_500: "#000000" }));
    look.setColor("light", "color_primary_500", "#ff0000");
    return look.unsavedEdits.take();
  }

  it("wait for it, are kept again meanwhile, and are back once it opens", () => {
    const kept = keptOfAcme();
    const look = lookOf(spring());

    look.unsavedEdits.give(kept);
    expect(look.waitingDesigns.value).toEqual(["sb-acme"]);
    expect(look.pendingDesign()).toBeUndefined();
    expect(look.unsavedEdits.dirty()).toBe(true);
    expect(look.unsavedEdits.take().designs?.map((x) => x.theme)).toEqual(["sb-acme"]);

    look.setDesign(acme({ color_primary_500: "#000000" }));
    expect(look.waitingDesigns.value).toEqual([]);
    expect(look.look.value.light).toEqual({ color_primary_500: "#ff0000" });
  });

  it("are not dropped when its sources changed since: their save goes over the ones they were made at, to be refused", () => {
    const kept = keptOfAcme();
    const look = lookOf(undefined);
    look.unsavedEdits.give(kept);

    look.setDesign(acme({ color_primary_500: "#00ff00" }, "h2"));

    expect(look.look.value.light).toEqual({ color_primary_500: "#ff0000" });
    expect(look.pendingDesign()!.baseHash).toBe("h1");
  });

  it("of an earlier build, without the colors the panel did not show then, remove none of those", () => {
    const kept = keptOfAcme();
    const look = lookOf(undefined);
    look.unsavedEdits.give(kept);

    look.setDesign(acme({ color_primary_500: "#000000", color_vc_focus: "#123456" }));

    expect(JSON.parse(look.pendingDesign()!.files[LIGHT])).toEqual({ color_primary_500: "#ff0000", color_vc_focus: "#123456" });
  });
});

describe("a generated palette", () => {
  const generated = { light: { color_primary_500: "#ff0000" }, dark: { color_primary_500: "#aa0000" }, check: { failures: [], unchecked: 0 } };

  it("keeps an own design's colors the storefront does not name, and drops those it names and did not generate", () => {
    const look = effectScope().run(() =>
      useThemeLook({ paletteTokens: () => ({ light: ["color_primary_500", "color_accent_500"], dark: ["color_primary_500"] }) }),
    )!;
    look.setDesign(acme({ color_primary_500: "#000000", color_accent_500: "#222222", color_vc_focus: "#123456" }));

    look.applyGenerated(generated);

    expect(look.look.value.light).toEqual({ color_primary_500: "#ff0000", color_vc_focus: "#123456" });
    expect(look.look.value.dark).toEqual({ color_primary_500: "#aa0000" });
  });
});

describe("the way back to an own design's own colors", () => {
  const PRIMARY = "color_primary_500";
  const EXTRA = "color_accent_500";
  const OWN = { light: { [PRIMARY]: "#000000" }, dark: { [PRIMARY]: "#111111" } };
  const COFFEE = { name: "coffee", light: { [PRIMARY]: "#6f4e37", [EXTRA]: "#c0ffee" }, dark: { [PRIMARY]: "#c8a27a", [EXTRA]: "#c0ffee" } };
  const colors = (look: ReturnType<typeof useThemeLook>) => ({ light: look.look.value.light, dark: look.look.value.dark });

  function opened(design = acme(OWN.light)) {
    const look = effectScope().run(() => useThemeLook({ paletteTokens: () => ({ light: [PRIMARY, EXTRA], dark: [PRIMARY, EXTRA] }) }))!;
    look.setDesign(design);
    return look;
  }

  const savedAs = (files: Record<string, string>, hash: string): ThemeDesign => ({ ...acme({}, hash), files });

  it("drops the colors a preset added, as one step to undo", () => {
    const look = opened();
    look.applyPreset(COFFEE);

    look.applyOwnColors();
    expect(colors(look)).toEqual(OWN);
    expect(look.dirty.value).toBe(false);

    look.undoColors();
    expect(colors(look)).toEqual({ light: COFFEE.light, dark: COFFEE.dark });
  });

  it.each(["before", "after"])("is still there once a preset is saved, the saved sources coming %s the save's answer", (order) => {
    const look = opened(acme({ ...OWN.light, color_vc_focus: "#123456" }));
    look.applyPreset(COFFEE);
    const pending = look.pendingDesign()!;
    const next = savedAs(pending.files, "h2");
    if (order === "before") look.setDesign(next);
    pending.saved(next);
    if (order === "after") look.setDesign(next);
    look.setDesign(undefined);
    look.setDesign(next);
    expect(colors(look).light).toEqual({ ...COFFEE.light, color_vc_focus: "#123456" });

    look.applyOwnColors();

    expect(colors(look)).toEqual({ ...OWN, light: { ...OWN.light, color_vc_focus: "#123456" } });
    const again = look.pendingDesign()!;
    expect(again.baseHash).toBe("h2");
    expect(JSON.parse(again.files[LIGHT])).toEqual({ ...OWN.light, color_vc_focus: "#123456" });
  });

  it("holds when taken while the preset's save is on its way", () => {
    const look = opened();
    look.applyPreset(COFFEE);
    const pending = look.pendingDesign()!;
    look.applyOwnColors();

    const next = savedAs(pending.files, "h2");
    look.setDesign(next);
    pending.saved(next);

    expect(colors(look)).toEqual(OWN);
    expect(look.pendingDesign()!.baseHash).toBe("h2");
  });

  it("leads to the colors the design was given elsewhere, over the sources that have them", () => {
    const look = opened();
    look.applyPreset(COFFEE);
    look.setDesign(acme({ [PRIMARY]: "#00ff00" }, "h2"));

    look.applyOwnColors();

    expect(colors(look)).toEqual({ ...OWN, light: { [PRIMARY]: "#00ff00" } });
    expect(look.dirty.value).toBe(false);
  });

  it("leaves steps to undo that lead to the colors given elsewhere, not to those of before", () => {
    const look = opened();
    look.applyPreset(COFFEE);
    look.setDesign(acme({ [PRIMARY]: "#00ff00" }, "h2"));

    look.applyOwnColors();
    look.undoColors();
    expect(colors(look).light).toEqual(COFFEE.light);
    look.undoColors();

    expect(colors(look)).toEqual({ ...OWN, light: { [PRIMARY]: "#00ff00" } });
    expect(look.pendingDesign()).toBeUndefined();
  });

  it("leads to the colors a refused save found", () => {
    const look = opened();
    look.applyPreset(COFFEE);
    look.pendingDesign();
    look.rebaseDesign(acme({ [PRIMARY]: "#00ff00" }, "h2"));
    expect(colors(look).light).toEqual(COFFEE.light);

    look.applyOwnColors();

    expect(colors(look)).toEqual({ ...OWN, light: { [PRIMARY]: "#00ff00" } });
  });

  it("keeps the steps to undo when the look was put back while its save was on its way", () => {
    const look = opened();
    look.setColor("light", PRIMARY, "#0000ff");
    const pending = look.pendingDesign()!;
    look.applyPreset(COFFEE);
    look.applyOwnColors();

    look.setDesign(savedAs(pending.files, "h2"));

    look.undoColors();
    expect(colors(look).light).toEqual(COFFEE.light);
  });

  it("leads to the saved colors, not to the kept edits given back", () => {
    const first = opened();
    first.applyPreset(COFFEE);
    const look = opened();
    look.unsavedEdits.give(first.unsavedEdits.take());
    expect(colors(look).light).toEqual(COFFEE.light);

    look.applyOwnColors();

    expect(colors(look)).toEqual(OWN);
  });

  it("is not offered for a built-in design", () => {
    const look = opened();
    look.setDesign(undefined);

    expect(look.ownColors.value).toBeUndefined();
    expect(look.ownColorsShown.value).toBe(false);
  });
});

describe("starting the colors from a storefront preset", () => {
  const COFFEE = { name: "coffee", light: { color_primary_500: "#6f4e37" }, dark: { color_primary_500: "#c8a27a" } };

  it("makes the preset the store's palette while a built-in design is open, as one step to undo", () => {
    const look = lookOf(undefined);
    expect(look.presetShown({ presets: [COFFEE], active: "coffee" })).toBe("coffee");

    look.setColor("light", "color_primary_500", "#ff0000");
    look.applyPreset(COFFEE);

    expect(look.look.value.light).toEqual({ color_primary_500: "#6f4e37" });
    expect(look.look.value.dark).toEqual({ color_primary_500: "#c8a27a" });
    expect(look.presetShown({ presets: [COFFEE], active: "default" })).toBe("coffee");

    look.undoColors();
    expect(look.look.value.light).toEqual({ color_primary_500: "#ff0000" });
  });

  it("takes the preset's colors into an own design's presets and keeps those it does not set", () => {
    const look = lookOf(acme({ color_primary_500: "#000000", color_vc_focus: "#123456" }));

    look.applyPreset({ name: "plain", light: { color_primary_500: "#6f4e37", color_unknown: "#abcdef" } });
    const pending = look.pendingDesign()!;

    expect(JSON.parse(pending.files[LIGHT])).toEqual({ color_primary_500: "#6f4e37", color_vc_focus: "#123456" });
    expect(look.look.value.dark).toEqual({ color_primary_500: "#111111" });
    expect(look.pending()).toEqual([]);
  });

  it("takes the color a preset's var() names, as a saved palette holds plain colors only", () => {
    const look = effectScope().run(() => useThemeLook())!;
    look.setDesign(acme({ color_primary_500: "#000000" }));
    const preset = {
      name: "melon",
      light: { color_primary_500: "#6f4e37", color_info_500: "#0000ff" },
      dark: {
        color_neutral_100: "#372f2f",
        color_search_chip_bg: "var(--color-neutral-100)",
        color_badge_bg: "var( --color-info-500 )",
        color_chain: "var(--color-search-chip-bg)",
        color_missing: "var(--color-nowhere)",
        color_loop: "var(--color-loop)",
      },
    };

    look.applyPreset(preset);

    expect(JSON.parse(look.pendingDesign()!.files[DARK])).toEqual({
      color_primary_500: "#111111",
      color_neutral_100: "#372f2f",
      color_search_chip_bg: "#372f2f",
      color_badge_bg: "#0000ff",
      color_chain: "#372f2f",
    });
    expect(look.presetShown({ presets: [preset], active: "default" })).toBe("melon");
  });

  it("shows one preset of those that look the same: the storefront's active one, else the first", () => {
    const presets = [
      { name: "coffee", light: { color_primary_500: "#6f4e37" } },
      { name: "default", light: { color_primary_500: "#F99E24" } },
      { name: "mercury", light: { color_primary_500: "#f99e24" } },
    ];
    const look = lookOf(acme({ color_primary_500: "#f99e24" }));

    expect(look.presetShown({ presets, active: "default" })).toBe("default");
    expect(look.presetShown({ presets, active: "mercury" })).toBe("mercury");
    expect(look.presetShown({ presets, active: "coffee" })).toBe("default");

    look.setColor("light", "color_primary_500", "#ff0000");
    expect(look.presetShown({ presets, active: "default" })).toBeUndefined();
  });
});

describe("a design read before the preview named its tokens", () => {
  const design = acme({ color_primary_500: "#000000", color_vc_focus: "#123456" });

  function editedBefore() {
    let tokens: { light: string[]; dark: string[] } | undefined;
    const look = effectScope().run(() => useThemeLook({ paletteTokens: () => tokens }))!;
    look.setDesign(design);
    look.setColor("light", "color_primary_500", "#ff0000");
    return { look, nameTokens: () => (tokens = { light: ["color_primary_500", "color_vc_focus"], dark: ["color_primary_500"] }) };
  }

  it.each([
    ["an undo", (look: ReturnType<typeof useThemeLook>) => look.undoColors(), "#000000"],
    ["an edit made while the save was on its way", () => undefined, "#0000ff"],
  ])("keeps all its colors after a save and %s", (_, after, primary) => {
    const { look, nameTokens } = editedBefore();
    const save = look.pendingDesign()!;
    if (primary !== "#000000") look.setColor("light", "color_primary_500", primary);
    nameTokens();
    save.saved({ ...design, files: save.files, sourcesHash: "h2" });

    after(look);

    const { files, baseHash } = look.pendingDesign()!;
    expect(baseHash).toBe("h2");
    expect(JSON.parse(files[LIGHT])).toEqual({ color_primary_500: primary, color_vc_focus: "#123456" });
  });

  it("keeps them in the kept edits too", () => {
    const { look, nameTokens } = editedBefore();
    look.setDesign(undefined);

    nameTokens();
    look.setDesign(design);

    expect(look.pendingDesign()?.baseHash).toBe("h1");
    expect(JSON.parse(look.pendingDesign()!.files[LIGHT])).toEqual({ color_primary_500: "#ff0000", color_vc_focus: "#123456" });
  });
});
