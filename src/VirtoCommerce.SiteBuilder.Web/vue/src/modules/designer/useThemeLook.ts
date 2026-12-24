import { computed, readonly, ref, shallowRef } from "vue";
import * as api from "./api";
import type { PendingThemeFile } from "./designerSave";
import { THEME_FILES } from "./history";
import { clone, isRecord, parseJson } from "./json";
import { addFont, readStyles, removeFont, setShadow, setStyleToken, stylesFile, type StyleTokens, type ThemeFont, type ThemeStyles } from "./themeStyles";
import type { ColorScheme, StorefrontPreset, StorefrontPresets } from "./previewMessages";
import { LOOK_FILES, brandFile, lookDraft, lookFileContent, lookFiles, readBrand, readColors, type BrandField, type ThemeLook } from "./themeLook";
import { designLookPaths, type ThemeDesign } from "./themeDesign";
import type { EditsSource } from "./useKeptEdits";
import { undoStep, withGenerated, withStep, type GeneratedPalettes, type PaletteStep } from "./paletteContrast";

const emptyLook = (): ThemeLook => ({ brand: {}, light: {}, dark: {}, styles: {} });

/** What an own design's folder holds of the look the Theme tab edits: its presets and its styles; the brand stays the store's. */
type DesignLook = Pick<ThemeLook, "light" | "dark" | "styles">;

const SCHEMES: ColorScheme[] = ["light", "dark"];
const same = (a: unknown, b: unknown) => JSON.stringify(a) === JSON.stringify(b);
const byPath = (files: Record<string, string>) => Object.entries(files).sort(([a], [b]) => (a < b ? -1 : 1));
// Without the storefront's tokens, the panel's are the palette's: the kit's own (color_vc_*) are the design's to keep.
const PANEL_TOKEN = /^color_(?!vc_)/;

/** The own design whose look the tab edits, as it was read; `hidden` holds the keys of its presets the panel does not show. */
interface DesignScope {
  theme: string;
  title?: string;
  isLive: boolean;
  files: Record<string, string>;
  sourcesHash: string;
  hidden: Record<ColorScheme, Record<string, unknown>>;
  saved: DesignLook;
}

interface KeptDesign {
  theme: string;
  /** The sources the edits were made over. */
  sourcesHash: string;
  /** The look those sources have. */
  saved: DesignLook;
  look: DesignLook;
}

type SchemeColors = Record<ColorScheme, Record<string, string>>;

/** The colors a design had when the designer first read it, to go back to; `known` is what its sources had last, to tell a change made elsewhere. */
interface OwnColors {
  own: SchemeColors;
  known: SchemeColors;
}

const sameEntries = (a: Record<string, string>, b: Record<string, string>) => {
  const tokens = Object.keys(a);
  return tokens.length === Object.keys(b).length && tokens.every((token) => a[token].toLowerCase() === b[token]?.toLowerCase());
};

function fileColors(theme: string, files: Record<string, string>): SchemeColors {
  const paths = designLookPaths(theme);
  return { light: readColors(parseJson(files[paths.light])), dark: readColors(parseJson(files[paths.dark])) };
}

/** A save of the own design's look: its folder with the edits, over the sources it was read at. */
export interface PendingDesignLook {
  theme: string;
  files: Record<string, string>;
  baseHash: string;
  /** The sources as the save left them, which the edits made since are kept over. */
  saved: (next: ThemeDesign) => void;
}

export interface ThemeLookOptions {
  /** The palette tokens the panel shows, by the storefront previewed; a preset's other keys are kept as they are. */
  paletteTokens?: () => Partial<Record<ColorScheme, string[]>> | undefined;
}

/**
 * The theme's look as the Theme tab edits it: the brand is the store's; the colors and styles are those of the design the store shows, the
 * store's palette and styles for the built-in ones, which share them, and an own design's presets and styles.json for it.
 */
export function useThemeLook(options: ThemeLookOptions = {}) {
  let at: { storeId: string; theme: string } | undefined;
  /** The store's look files as edited, and as saved. */
  const store = ref<ThemeLook>(emptyLook());
  const saved = ref<ThemeLook>(emptyLook());
  const scope = shallowRef<DesignScope>();
  const designLook = ref<DesignLook>({ light: {}, dark: {}, styles: {} });
  // Kept edits of own designs not open, each given back once its design's sources are read.
  const keptDesigns = shallowRef<KeptDesign[]>([]);
  // The design last given, whose sources the edits may not have taken for their base yet.
  let latest: ThemeDesign | undefined;
  const designColors = shallowRef<Record<string, OwnColors>>({});
  // The folders sent to be saved: sources that come back as one of them were not changed elsewhere.
  const sent = new Set<PendingDesignLook>();
  const loaded = ref(false);
  const loadError = ref<unknown>();
  let eTags: Record<string, string> = {};
  const steps = ref<PaletteStep[]>([]);
  const canUndoColors = computed(() => steps.value.length > 0);
  // Typing a color edits one token many times, which is one step to undo.
  let lastEdited: string | undefined;

  const look = computed<ThemeLook>(() => (scope.value ? { brand: store.value.brand, ...designLook.value } : store.value));
  const designDirty = computed(() => !!scope.value && !same(designLook.value, scope.value.saved));
  const dirty = computed(() => (loaded.value && !!at && lookFiles(at.theme, store.value, saved.value).length > 0) || designDirty.value);
  /** An empty brand in a brand file means no logos, so the published ones must not show. */
  const hasBrandFile = ref(false);
  // The store's look: an own design's colors and styles reach the preview with its rebuilt CSS.
  const draft = computed(() =>
    loaded.value ? lookDraft(store.value, hasBrandFile.value || JSON.stringify(brandFile(store.value.brand)) !== JSON.stringify(brandFile(saved.value.brand))) : undefined,
  );
  /** The own design whose look the tab edits; none while the store shows a built-in design. */
  const design = computed(() => (scope.value ? { theme: scope.value.theme, title: scope.value.title, isLive: scope.value.isLive } : undefined));

  function forgetSteps() {
    steps.value = [];
    lastEdited = undefined;
  }

  async function load(storeId: string, theme: string) {
    if (at?.storeId !== storeId || at.theme !== theme) keptDesigns.value = [];
    if (at && (at.storeId !== storeId || at.theme !== theme)) {
      designColors.value = {};
      sent.clear();
      if (latest) noteColors(latest);
    }
    at = { storeId, theme };
    loaded.value = false;
    loadError.value = undefined;
    try {
      const paths = [LOOK_FILES.brand, LOOK_FILES.light, LOOK_FILES.dark, LOOK_FILES.styles].map((part) => THEME_FILES[part](theme));
      const files = await Promise.all(paths.map((path) => api.loadThemeFile(storeId, path)));
      const [brand, light, dark, stylesContent] = files.map((x) => x.content);
      hasBrandFile.value = isRecord(brand);
      const settingsData = hasBrandFile.value ? undefined : (await api.loadThemeFile(storeId, THEME_FILES.settingsData(theme))).content;
      eTags = Object.fromEntries(paths.map((path, i) => [path, files[i].eTag]));
      saved.value = { brand: readBrand(brand, settingsData), light: readColors(light), dark: readColors(dark), styles: readStyles(stylesContent) };
      store.value = clone(saved.value);
      forgetSteps();
      loaded.value = true;
    } catch (e) {
      loadError.value = e;
    }
  }

  const shownToken = (scheme: ColorScheme, token: string) => {
    const tokens = options.paletteTokens?.()?.[scheme];
    return tokens?.length ? tokens.includes(token) : PANEL_TOKEN.test(token);
  };

  /** Colors changed elsewhere, as by an agent, become the design's own ones; those a save of the tab wrote do not. */
  function noteColors({ theme, files }: ThemeDesign) {
    if (!theme || !files) return;
    const now = fileColors(theme, files);
    const before = designColors.value[theme];
    const written = [...sent].filter((x) => x.theme === theme).map((x) => fileColors(theme, x.files));
    const ownIn = (scheme: ColorScheme) =>
      before && [before.known, ...written].some((x) => sameEntries(x[scheme], now[scheme])) ? before.own[scheme] : now[scheme];
    designColors.value = { ...designColors.value, [theme]: { own: { light: ownIn("light"), dark: ownIn("dark") }, known: now } };
  }

  function readDesign(next: ThemeDesign & { theme: string }) {
    const paths = designLookPaths(next.theme);
    const hidden = { light: {}, dark: {} } as DesignScope["hidden"];
    const colors = { light: {}, dark: {} } as Record<ColorScheme, Record<string, string>>;
    for (const scheme of SCHEMES) {
      const preset = parseJson(next.files[paths[scheme]]);
      const shown = readColors(preset);
      colors[scheme] = Object.fromEntries(Object.entries(shown).filter(([token]) => shownToken(scheme, token)));
      hidden[scheme] = isRecord(preset) ? Object.fromEntries(Object.entries(preset).filter(([token]) => !(token in colors[scheme]))) : {};
    }
    const designSaved: DesignLook = { ...colors, styles: readStyles(parseJson(next.files[paths.styles])) };
    scope.value = { theme: next.theme, title: next.title, isLive: !!next.isLive, files: next.files, sourcesHash: next.sourcesHash, hidden, saved: designSaved };
    designLook.value = clone(designSaved);
    const kept = keptDesigns.value.find((x) => x.theme === next.theme);
    if (kept) giveDesign(scope.value, kept);
  }

  // Edits over sources changed since keep their base, so that their save is refused rather than written over the change.
  function giveDesign(current: DesignScope, kept: KeptDesign) {
    keptDesigns.value = keptDesigns.value.filter((x) => x.theme !== kept.theme);
    designLook.value = clone(kept.look);
    if (designDirty.value) scope.value = { ...current, sourcesHash: kept.sourcesHash, saved: kept.saved };
  }

  /**
   * The own design the store shows, whose look the tab then edits, or none. Its edits stay while other sources of it are read, as an agent's
   * edit, so that their save is refused rather than written over those.
   */
  function setDesign(next: ThemeDesign | undefined) {
    latest = next;
    const current = scope.value;
    if (!next?.theme) {
      if (current) {
        scope.value = undefined;
        forgetSteps();
      }
      return;
    }
    if (current?.theme === next.theme) {
      if (current.sourcesHash === next.sourcesHash) {
        if (current.title !== next.title || current.isLive !== !!next.isLive) scope.value = { ...current, title: next.title, isLive: !!next.isLive };
        return;
      }
      const saving = [...sent].some((x) => x.theme === next.theme && same(byPath(x.files), byPath(next.files ?? {})));
      noteColors(next);
      if (designDirty.value) return;
      const edited = designLook.value;
      readDesign({ ...next, theme: next.theme });
      // the look was put back while its save was on its way: that is an edit over what was saved
      if (saving) designLook.value = edited;
      return;
    }
    forgetSteps();
    noteColors(next);
    readDesign({ ...next, theme: next.theme });
  }

  /** The look as edited: the brand is the store's, the colors and styles the scope's. */
  function put(next: ThemeLook) {
    if (!scope.value) {
      store.value = next;
      return;
    }
    if (next.brand !== store.value.brand) store.value = { ...store.value, brand: next.brand };
    designLook.value = { light: next.light, dark: next.dark, styles: next.styles };
  }

  function setBrand(field: BrandField, url: string | null) {
    store.value = { ...store.value, brand: { ...store.value.brand, [field]: url || undefined } };
  }

  function setColor(scheme: ColorScheme, token: string, color: string | null) {
    const current = look.value;
    if ((current[scheme][token] ?? null) === (color || null)) return;
    if (lastEdited !== `${scheme}:${token}`) steps.value = withStep(steps.value, current);
    lastEdited = `${scheme}:${token}`;
    const colors = { ...current[scheme] };
    if (color) colors[token] = color;
    else delete colors[token];
    put({ ...current, [scheme]: colors });
  }

  function setStyles(change: (styles: ThemeStyles) => ThemeStyles) {
    put({ ...look.value, styles: change(look.value.styles) });
  }

  // The label of a style field whose typed value is out of range; the designer saves nothing while it is set.
  const outOfRange = ref<string>();

  const styles = {
    outOfRange: readonly(outOfRange),
    markOutOfRange: (field: string | undefined) => {
      outOfRange.value = field;
    },
    setToken: (token: string, value: string | null) => setStyles((x) => setStyleToken(x, token, value)),
    setShadow: (shadow: string | null) => setStyles((x) => setShadow(x, shadow)),
    addFont: (font: ThemeFont) => setStyles((x) => addFont(x, font)),
    removeFont: (family: string, tokens: StyleTokens) => setStyles((x) => removeFont(x, family, tokens)),
  };

  function applyGenerated(generated: GeneratedPalettes) {
    const next = withGenerated(look.value, steps.value, generated);
    put(next.look);
    steps.value = next.steps;
    lastEdited = undefined;
  }

  const presetColors = (scheme: ColorScheme, colors: Record<string, string> | undefined) =>
    Object.fromEntries(Object.entries(colors ?? {}).filter(([token]) => shownToken(scheme, token)));

  /**
   * Starts the colors from a storefront preset, light and dark, as one step to undo: they become the store's palette while a built-in design is
   * open; an own design takes them into its presets and keeps the colors the preset does not set.
   */
  function applyPreset(preset: StorefrontPreset) {
    const current = look.value;
    const light = presetColors("light", preset.light);
    const dark = presetColors("dark", preset.dark);
    steps.value = withStep(steps.value, current);
    lastEdited = undefined;
    put(scope.value ? { ...current, light: { ...current.light, ...light }, dark: { ...current.dark, ...dark } } : { ...current, light, dark });
  }

  /** The open own design's own colors: those it had when it was first opened here, or that it was given elsewhere since. */
  const ownColors = computed<SchemeColors | undefined>(() => {
    const current = scope.value;
    const own = current && designColors.value[current.theme]?.own;
    if (!own) return undefined;
    const shown = (scheme: ColorScheme) => Object.fromEntries(Object.entries(own[scheme]).filter(([token]) => !(token in current.hidden[scheme])));
    return { light: shown("light"), dark: shown("dark") };
  });
  const ownColorsShown = computed(() => !!ownColors.value && SCHEMES.every((x) => sameEntries(ownColors.value![x], look.value[x])));

  /** Puts the own design's own colors back in place of all the present ones, as one step to undo. */
  function applyOwnColors() {
    const current = scope.value;
    if (!current || !ownColors.value || ownColorsShown.value) return;
    steps.value = withStep(steps.value, look.value);
    lastEdited = undefined;
    // with no other edits left, the sources that came meanwhile are the ones to go on from
    if (latest && latest.theme === current.theme && latest.sourcesHash !== current.sourcesHash && same(designLook.value.styles, current.saved.styles)) {
      readDesign({ ...latest, theme: current.theme });
    }
    put({ ...look.value, ...clone(ownColors.value) });
  }

  /** Whether the colors are the preset's, as far as it sets them. */
  function hasPreset(preset: StorefrontPreset): boolean {
    const current = look.value;
    const matches = (scheme: ColorScheme, colors: Record<string, string>) =>
      Object.entries(colors).every(([token, color]) => current[scheme][token]?.toLowerCase() === color.toLowerCase());
    const light = presetColors("light", preset.light);
    return Object.keys(light).length > 0 && matches("light", light) && matches("dark", presetColors("dark", preset.dark));
  }

  /**
   * The one preset the colors are, by its name: the storefront's active one when several look the same. A built-in design without a palette
   * shows the active one.
   */
  function presetShown({ presets, active }: StorefrontPresets): string | undefined {
    const { light, dark } = look.value;
    if (!scope.value && !Object.keys(light).length && !Object.keys(dark).length) return active;
    const names = presets.filter(hasPreset).map((x) => x.name);
    return names.find((x) => x === active) ?? names[0];
  }

  function undoColors() {
    const previous = undoStep(look.value, steps.value);
    if (!previous) return;
    put(previous.look);
    steps.value = previous.steps;
    lastEdited = undefined;
  }

  function revert() {
    store.value = clone(saved.value);
    keptDesigns.value = [];
    dropDesignEdits();
    forgetSteps();
  }

  // The edits kept their base while other sources of the design came: those are read once the edits are gone.
  function dropDesignEdits() {
    const current = scope.value;
    if (!current) return;
    if (latest?.theme === current.theme && latest.sourcesHash !== current.sourcesHash) readDesign({ ...latest, theme: current.theme });
    else designLook.value = clone(current.saved);
  }

  /** The store's look files to save: the brand, and the colors and styles while the store shows a built-in design or they were edited for one. */
  function pending(): PendingThemeFile[] {
    if (!at || !loaded.value) return [];
    const edited = clone(store.value);
    return lookFiles(at.theme, edited, saved.value).map(({ part, file }) => ({
      part: LOOK_FILES[part],
      file: { ...file, eTag: eTags[file.path] ?? "", base: lookFileContent(saved.value, part) },
      // What was sent, part by part, so that an edit made while it was on its way stays unsaved.
      saved: (eTag?: string) => {
        saved.value = { ...saved.value, [part]: edited[part] };
        if (part === "brand") hasBrandFile.value = true;
        if (eTag) eTags[file.path] = eTag;
      },
    }));
  }

  /** The own design's folder with its look as edited: only the files whose part changed are written again, keeping the keys not shown. */
  function designFiles(current: DesignScope, edited: DesignLook): Record<string, string> {
    const paths = designLookPaths(current.theme);
    const files = { ...current.files };
    for (const scheme of SCHEMES) {
      if (!same(edited[scheme], current.saved[scheme])) files[paths[scheme]] = JSON.stringify({ ...current.hidden[scheme], ...edited[scheme] }, null, 2);
    }
    if (!same(edited.styles, current.saved.styles)) files[paths.styles] = JSON.stringify(stylesFile(edited.styles), null, 2);
    return files;
  }

  /** The own design's folder as edited, for the preview to build; none while nothing of its look changed. */
  const designPreview = computed(() => (scope.value && designDirty.value ? designFiles(scope.value, designLook.value) : undefined));

  function pendingDesign(): PendingDesignLook | undefined {
    const current = scope.value;
    if (!current || !designDirty.value) return undefined;
    const written = clone(designLook.value);
    const save: PendingDesignLook = {
      theme: current.theme,
      files: designFiles(current, written),
      baseHash: current.sourcesHash,
      saved: (next) => {
        noteColors(next);
        sent.delete(save);
        if (scope.value?.theme !== current.theme || !next.theme) return;
        latest = next;
        const edited = designLook.value;
        readDesign({ ...next, theme: next.theme });
        if (!same(edited, written)) designLook.value = edited;
      },
    };
    sent.add(save);
    return save;
  }

  /** Drops the own design's unsaved edits, and reads its sources as they came last. */
  function revertDesign() {
    dropDesignEdits();
    forgetSteps();
  }

  /**
   * Takes the design's sources as they are now for the base of its unsaved edits, which stay: their save was refused because the sources had
   * changed elsewhere, and saved again they are put over that change. What was not edited, light, dark or styles, is as the sources have it now.
   */
  function rebaseDesign(next: ThemeDesign) {
    const current = scope.value;
    if (!current || next.theme !== current.theme) return;
    latest = next;
    noteColors(next);
    sent.clear();
    const edited = designLook.value;
    readDesign({ ...next, theme: current.theme });
    const now = designLook.value;
    const take = <K extends keyof DesignLook>(part: K, from: Pick<DesignLook, K>): DesignLook[K] =>
      same(from[part], current.saved[part]) ? clone(now[part]) : from[part];
    designLook.value = { light: take("light", edited), dark: take("dark", edited), styles: take("styles", edited) };
    // an undo is not to bring the old colors back either
    steps.value = steps.value.map((x) => ({ light: take("light", x), dark: take("dark", x) }));
  }

  /** An own design with kept edits given back, which has them once it is open. */
  const waitingDesign = computed(() => keptDesigns.value[0]?.theme);

  type Kept = { look: ThemeLook; eTags: Record<string, string>; designs?: KeptDesign[] };
  const unsavedEdits: EditsSource<Kept> = {
    key: () => (loaded.value && at ? `${at.storeId}/${at.theme}/look` : undefined),
    dirty: () => dirty.value || keptDesigns.value.length > 0,
    take: () => ({
      look: clone(store.value),
      eTags: { ...eTags },
      designs: [
        ...(scope.value && designDirty.value ? [{ theme: scope.value.theme, sourcesHash: scope.value.sourcesHash, saved: clone(scope.value.saved), look: clone(designLook.value) }] : []),
        ...keptDesigns.value,
      ],
    }),
    give: (kept) => {
      // A part the kept look lacks, such as one an earlier build did not have, stays as loaded.
      store.value = { ...clone(saved.value), ...clone(kept.look) };
      eTags = { ...eTags, ...kept.eTags };
      keptDesigns.value = kept.designs ?? [];
      const current = scope.value;
      const edits = keptDesigns.value.find((x) => x.theme === current?.theme);
      if (current && edits) giveDesign(current, edits);
      forgetSteps();
    },
  };

  return {
    look,
    loaded,
    loadError,
    dirty,
    draft,
    design,
    designPreview,
    unsavedEdits,
    waitingDesign,
    load,
    setDesign,
    setBrand,
    setColor,
    styles,
    applyGenerated,
    applyPreset,
    presetShown,
    ownColors,
    ownColorsShown,
    applyOwnColors,
    canUndoColors,
    undoColors,
    revert,
    revertDesign,
    rebaseDesign,
    pending,
    pendingDesign,
  };
}

export type ThemeLookState = ReturnType<typeof useThemeLook>;
