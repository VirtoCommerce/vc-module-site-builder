import { computed, readonly, ref, watch } from "vue";
import * as api from "./api";
import type { PendingThemeFile } from "./designerSave";
import { THEME_FILES } from "./history";
import { clone, isRecord } from "./json";
import { addFont, readStyles, removeFont, setShadow, setStyleToken, type StyleTokens, type ThemeFont, type ThemeStyles } from "./themeStyles";
import type { ColorScheme, StorefrontPreset, StorefrontPresets } from "./previewMessages";
import { LOOK_FILES, brandFile, lookDraft, lookFileContent, lookFiles, plainColors, readBrand, readColors, type BrandField, type ThemeLook } from "./themeLook";
import type { ThemeDesign } from "./themeDesign";
import { useDesignLookEdits, type KeptDesign } from "./useDesignLookEdits";
import type { EditsSource } from "./useKeptEdits";
import { undoStep, withGenerated, withStep, type GeneratedPalettes, type PaletteStep } from "./paletteContrast";

// Without the storefront's tokens, the panel's are the palette's: the kit's own (color_vc_*) are the design's to keep.
const PANEL_TOKEN = /^color_(?!vc_)/;

const emptyLook = (): ThemeLook => ({ brand: {}, light: {}, dark: {}, styles: {} });

export interface ThemeLookOptions {
  /** The palette tokens the panel shows, by the storefront previewed; an own design keeps its other colors when a palette is generated. */
  paletteTokens?: () => Partial<Record<ColorScheme, string[]>> | undefined;
}

/**
 * The theme's look as the Theme tab edits it: the brand is the store's; the colors and styles are the open design's: the store's palette and
 * styles for a built-in one, as those share them, and its own presets and styles.json for an own one.
 */
export function useThemeLook(options: ThemeLookOptions = {}) {
  let at: { storeId: string; theme: string } | undefined;
  /** The store's look files as edited, and as saved. */
  const store = ref<ThemeLook>(emptyLook());
  const saved = ref<ThemeLook>(emptyLook());
  const shownToken = (scheme: ColorScheme, token: string) => {
    const tokens = options.paletteTokens?.()?.[scheme];
    return tokens?.length ? tokens.includes(token) : PANEL_TOKEN.test(token);
  };
  const own = useDesignLookEdits();
  const loaded = ref(false);
  const loadError = ref<unknown>();
  let eTags: Record<string, string> = {};
  const steps = ref<PaletteStep[]>([]);
  const canUndoColors = computed(() => steps.value.length > 0);
  // Typing a color edits one token many times, which is one step to undo.
  let lastEdited: string | undefined;

  const look = computed<ThemeLook>(() => (own.look.value ? { brand: store.value.brand, ...own.look.value } : store.value));
  const dirty = computed(() => (loaded.value && !!at && lookFiles(at.theme, store.value, saved.value).length > 0) || own.dirty.value);
  /** An empty brand in a brand file means no logos, so the published ones must not show. */
  const hasBrandFile = ref(false);
  // The store's look: an own design's colors and styles reach the preview with its rebuilt CSS.
  const draft = computed(() =>
    loaded.value ? lookDraft(store.value, hasBrandFile.value || JSON.stringify(brandFile(store.value.brand)) !== JSON.stringify(brandFile(saved.value.brand))) : undefined,
  );

  function forgetSteps() {
    steps.value = [];
    lastEdited = undefined;
  }

  watch(own.dirty, (edited) => {
    if (!edited && own.takeLatest()) forgetSteps();
  });

  async function load(storeId: string, theme: string) {
    if (at && (at.storeId !== storeId || at.theme !== theme)) own.startOver();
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

  /** Puts the colors and styles in the open design's look; the brand, the store's, is set by `setBrand` alone. */
  function put(next: ThemeLook) {
    if (own.look.value) own.look.value = { light: next.light, dark: next.dark, styles: next.styles };
    else store.value = next;
  }

  /** The own design open, whose look the tab then edits; none while a built-in one is. */
  function setDesign(next: ThemeDesign | undefined) {
    if (own.set(next)) forgetSteps();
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

  const notShown = (scheme: ColorScheme, colors: Record<string, string>) =>
    Object.fromEntries(Object.entries(colors).filter(([token]) => !shownToken(scheme, token)));

  function applyGenerated(generated: GeneratedPalettes) {
    const { light, dark } = look.value;
    const next = withGenerated(look.value, steps.value, generated);
    // the generator makes the storefront's tokens only: an own design's other colors are its to keep
    put(own.look.value ? { ...next.look, light: { ...notShown("light", light), ...next.look.light }, dark: { ...notShown("dark", dark), ...next.look.dark } } : next.look);
    steps.value = next.steps;
    lastEdited = undefined;
  }

  // The storefront sets the dark colors over the light ones, so a dark color may name a light one.
  const presetColors = (scheme: ColorScheme, { light, dark = {} }: StorefrontPreset) => {
    const colors = scheme === "dark" ? plainColors(dark, { ...light, ...dark }) : plainColors(light);
    return Object.fromEntries(Object.entries(colors).filter(([token]) => shownToken(scheme, token)));
  };

  /**
   * Starts the colors from a storefront preset, light and dark, as one step to undo: they become the store's palette while a built-in design is
   * open; an own design takes them into its presets and keeps the colors the preset does not set.
   */
  function applyPreset(preset: StorefrontPreset) {
    const current = look.value;
    const light = presetColors("light", preset);
    const dark = presetColors("dark", preset);
    steps.value = withStep(steps.value, current);
    lastEdited = undefined;
    put(own.look.value ? { ...current, light: { ...current.light, ...light }, dark: { ...current.dark, ...dark } } : { ...current, light, dark });
  }

  /** Puts the own design's own colors back in place of all the present ones, as one step to undo. */
  function applyOwnColors() {
    if (!own.colors.value || own.colorsShown.value) return;
    steps.value = withStep(steps.value, look.value);
    lastEdited = undefined;
    const rebased = own.applyColors();
    if (rebased) steps.value = steps.value.map(rebased);
  }

  /** Whether the colors are the preset's, as far as it sets them. */
  function hasPreset(preset: StorefrontPreset): boolean {
    const current = look.value;
    const matches = (scheme: ColorScheme, colors: Record<string, string>) =>
      Object.entries(colors).every(([token, color]) => current[scheme][token]?.toLowerCase() === color.toLowerCase());
    const light = presetColors("light", preset);
    return Object.keys(light).length > 0 && matches("light", light) && matches("dark", presetColors("dark", preset));
  }

  /**
   * The one preset the colors are, by its name: the storefront's active one when several look the same. A built-in design without a palette
   * shows the active one.
   */
  function presetShown({ presets, active }: StorefrontPresets): string | undefined {
    const { light, dark } = look.value;
    if (!own.look.value && !Object.keys(light).length && !Object.keys(dark).length) return active;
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
    own.dropAll();
    forgetSteps();
  }

  /** The store's look files to save: the brand, and the colors and styles as edited while a built-in design was open. */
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

  /** Drops the own design's unsaved edits, and reads its sources as they came last. */
  function revertDesign() {
    own.drop();
    forgetSteps();
  }

  /** Puts the own design's unsaved edits over its sources as they are now; an undo is not to bring the old colors back either. */
  function rebaseDesign(next: ThemeDesign) {
    const rebased = own.rebase(next);
    if (rebased) steps.value = steps.value.map(rebased);
  }

  type Kept = { look: ThemeLook; eTags: Record<string, string>; designs?: KeptDesign[] };
  const unsavedEdits: EditsSource<Kept> = {
    key: () => (loaded.value && at ? `${at.storeId}/${at.theme}/look` : undefined),
    dirty: () => dirty.value || own.waiting.value.length > 0,
    take: () => ({
      look: clone(store.value),
      eTags: { ...eTags },
      designs: own.take(),
    }),
    give: (kept) => {
      // A part the kept look lacks, such as one an earlier build did not have, stays as loaded.
      store.value = { ...clone(saved.value), ...clone(kept.look) };
      eTags = { ...eTags, ...kept.eTags };
      own.give(kept.designs ?? []);
      forgetSteps();
    },
  };

  return {
    look,
    /** The store's own look, whichever design is open: what its files are saved from. */
    storeLook: store,
    loaded,
    loadError,
    dirty,
    draft,
    design: own.design,
    designPreview: own.preview,
    unsavedEdits,
    waitingDesigns: own.waiting,
    forgetGone: own.forgetGone,
    load,
    setDesign,
    setBrand,
    setColor,
    styles,
    applyGenerated,
    applyPreset,
    presetShown,
    ownColors: own.colors,
    ownColorsShown: own.colorsShown,
    applyOwnColors,
    canUndoColors,
    undoColors,
    revert,
    revertDesign,
    rebaseDesign,
    pending,
    pendingDesign: own.pending,
  };
}

export type ThemeLookState = ReturnType<typeof useThemeLook>;
