import { computed, readonly, ref } from "vue";
import * as api from "./api";
import type { PendingThemeFile } from "./designerSave";
import { THEME_FILES } from "./history";
import { clone, isRecord } from "./json";
import { addFont, readStyles, removeFont, setShadow, setStyleToken, type StyleTokens, type ThemeFont, type ThemeStyles } from "./themeStyles";
import type { ColorScheme } from "./previewMessages";
import { LOOK_FILES, brandFile, lookDraft, lookFileContent, lookFiles, readBrand, readColors, type BrandField, type ThemeLook } from "./themeLook";
import type { EditsSource } from "./useKeptEdits";
import { undoStep, withGenerated, withStep, type GeneratedPalettes, type PaletteStep } from "./paletteContrast";

const emptyLook = (): ThemeLook => ({ brand: {}, light: {}, dark: {}, styles: {} });

export function useThemeLook() {
  let at: { storeId: string; theme: string } | undefined;
  const look = ref<ThemeLook>(emptyLook());
  const saved = ref<ThemeLook>(emptyLook());
  const loaded = ref(false);
  const loadError = ref<unknown>();
  let eTags: Record<string, string> = {};
  const steps = ref<PaletteStep[]>([]);
  const canUndoColors = computed(() => steps.value.length > 0);
  // Typing a color edits one token many times, which is one step to undo.
  let lastEdited: string | undefined;
  const dirty = computed(() => loaded.value && !!at && lookFiles(at.theme, look.value, saved.value).length > 0);
  /** An empty brand in a brand file means no logos, so the published ones must not show. */
  const hasBrandFile = ref(false);
  const draft = computed(() =>
    loaded.value ? lookDraft(look.value, hasBrandFile.value || JSON.stringify(brandFile(look.value.brand)) !== JSON.stringify(brandFile(saved.value.brand))) : undefined,
  );

  async function load(storeId: string, theme: string) {
    at = { storeId, theme };
    loaded.value = false;
    loadError.value = undefined;
    try {
      const paths = [LOOK_FILES.brand, LOOK_FILES.light, LOOK_FILES.dark, LOOK_FILES.styles].map((part) => THEME_FILES[part](theme));
      const files = await Promise.all(paths.map((path) => api.loadThemeFile(storeId, path)));
      const [brand, light, dark, stylesFile] = files.map((x) => x.content);
      hasBrandFile.value = isRecord(brand);
      const settingsData = hasBrandFile.value ? undefined : (await api.loadThemeFile(storeId, THEME_FILES.settingsData(theme))).content;
      eTags = Object.fromEntries(paths.map((path, i) => [path, files[i].eTag]));
      saved.value = { brand: readBrand(brand, settingsData), light: readColors(light), dark: readColors(dark), styles: readStyles(stylesFile) };
      look.value = clone(saved.value);
      steps.value = [];
      lastEdited = undefined;
      loaded.value = true;
    } catch (e) {
      loadError.value = e;
    }
  }

  function setBrand(field: BrandField, url: string | null) {
    look.value = { ...look.value, brand: { ...look.value.brand, [field]: url || undefined } };
  }

  function setColor(scheme: ColorScheme, token: string, color: string | null) {
    if ((look.value[scheme][token] ?? null) === (color || null)) return;
    if (lastEdited !== `${scheme}:${token}`) steps.value = withStep(steps.value, look.value);
    lastEdited = `${scheme}:${token}`;
    const colors = { ...look.value[scheme] };
    if (color) colors[token] = color;
    else delete colors[token];
    look.value = { ...look.value, [scheme]: colors };
  }

  function setStyles(change: (styles: ThemeStyles) => ThemeStyles) {
    look.value = { ...look.value, styles: change(look.value.styles) };
  }

  // The name of a style field that shows a value out of range: its token keeps another value, so a save would store
  // what the field does not show.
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
    look.value = next.look;
    steps.value = next.steps;
    lastEdited = undefined;
  }

  function undoColors() {
    const previous = undoStep(look.value, steps.value);
    if (!previous) return;
    look.value = previous.look;
    steps.value = previous.steps;
    lastEdited = undefined;
  }

  function revert() {
    look.value = clone(saved.value);
    steps.value = [];
    lastEdited = undefined;
  }

  function pending(): PendingThemeFile[] {
    if (!at || !loaded.value) return [];
    const sent = clone(look.value);
    return lookFiles(at.theme, sent, saved.value).map(({ part, file }) => ({
      part: LOOK_FILES[part],
      file: { ...file, eTag: eTags[file.path] ?? "", base: lookFileContent(saved.value, part) },
      // What was sent, part by part, so that an edit made while it was on its way stays unsaved.
      saved: (eTag?: string) => {
        saved.value = { ...saved.value, [part]: sent[part] };
        if (part === "brand") hasBrandFile.value = true;
        if (eTag) eTags[file.path] = eTag;
      },
    }));
  }

  const unsavedEdits: EditsSource<{ look: ThemeLook; eTags: Record<string, string>; saved?: ThemeLook }> = {
    key: () => (loaded.value && at ? `${at.storeId}/${at.theme}/look` : undefined),
    dirty: () => dirty.value,
    take: () => ({ look: clone(look.value), eTags: { ...eTags }, saved: clone(saved.value) }),
    give: (kept) => {
      look.value = clone(kept.look);
      if (kept.saved) saved.value = clone(kept.saved);
      eTags = { ...kept.eTags };
      steps.value = [];
      lastEdited = undefined;
    },
  };

  return { look, loaded, loadError, dirty, draft, unsavedEdits, load, setBrand, setColor, styles, applyGenerated, canUndoColors, undoColors, revert, pending };
}

export type ThemeLookState = ReturnType<typeof useThemeLook>;
