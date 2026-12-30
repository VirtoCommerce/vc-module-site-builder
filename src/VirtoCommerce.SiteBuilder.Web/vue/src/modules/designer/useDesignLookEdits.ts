import { computed, ref, shallowRef } from "vue";
import { clone, mergeKeys, same } from "./json";
import { mergeStyles } from "./themeStyles";
import type { ColorScheme } from "./previewMessages";
import {
  designFiles,
  editableDesignLook,
  sameColors,
  sameFiles,
  sameLook,
  sameSchemes,
  sameStyles,
  type DesignLook,
  type SchemeColors,
  type ThemeDesign,
} from "./themeDesign";
import type { PaletteStep } from "./paletteContrast";

/** The own design whose look the tab edits, as it was read. */
interface DesignScope {
  theme: string;
  title?: string;
  isLive: boolean;
  files: Record<string, string>;
  sourcesHash: string;
  saved: DesignLook;
}

/** Unsaved edits of an own design, to be kept while it is not open or the session ended. */
export interface KeptDesign {
  theme: string;
  /** The sources the edits were made over. */
  sourcesHash: string;
  /** The look those sources have. */
  saved: DesignLook;
  look: DesignLook;
}

/** The colors a design had when the designer first read it, to go back to; `known` is what its sources had last, to tell a change made elsewhere. */
interface OwnColors {
  own: SchemeColors;
  known: SchemeColors;
}

/** A save of the own design's look: its folder with the edits, over the sources it was read at. */
export interface PendingDesignLook {
  theme: string;
  files: Record<string, string>;
  baseHash: string;
  /** The sources as the save left them, which the edits made since are kept over. */
  saved: (next: ThemeDesign) => void;
}

/**
 * The colors and styles of the own design open, as edited over the sources read: what is saved of them, what waits for its design to be open
 * again, and the colors to go back to. A preset's colors are all in the look, whatever tokens the storefront names: it may name them later,
 * and a color left out would then be missing from the steps to undo.
 */
export function useDesignLookEdits() {
  /** Unset, as `look`, while no own design is open. */
  const scope = shallowRef<DesignScope>();
  const look = ref<DesignLook>();
  // Kept edits of own designs not open, each given back once its design's sources are read.
  const keptDesigns = shallowRef<KeptDesign[]>([]);
  // The design last given, whose sources the edits may not have taken for their base yet.
  let latest: ThemeDesign | undefined;
  const knownColors = shallowRef<Record<string, OwnColors>>({});
  // The folders sent to be saved: sources that come back as one of them were not changed elsewhere.
  const sent = new Set<PendingDesignLook>();

  const dirty = computed(() => !!scope.value && !!look.value && !sameLook(look.value, scope.value.saved));
  const design = computed(() => scope.value && { theme: scope.value.theme, title: scope.value.title, isLive: scope.value.isLive });
  /** The folder as edited, for the preview to build; none while nothing of the look changed. */
  const preview = computed(() => (scope.value && look.value && dirty.value ? designFiles(scope.value, look.value) : undefined));
  /** The own designs with kept edits, which have them once they are open. */
  const waiting = computed(() => keptDesigns.value.map((x) => x.theme));

  /** The open own design's edits, to be kept. */
  const openEdits = (): KeptDesign[] =>
    scope.value && look.value && dirty.value
      ? [{ theme: scope.value.theme, sourcesHash: scope.value.sourcesHash, saved: clone(scope.value.saved), look: clone(look.value) }]
      : [];

  /** Colors changed elsewhere, as by an agent, become the design's own ones; those a save of the tab wrote do not. */
  function noteColors({ name: theme, files }: ThemeDesign) {
    if (!theme || !files) return;
    const now = editableDesignLook(theme, files);
    const before = knownColors.value[theme];
    const written = [...sent].filter((x) => x.theme === theme).map((x) => editableDesignLook(theme, x.files));
    const ownIn = (scheme: ColorScheme) =>
      before && [before.known, ...written].some((x) => sameColors(x[scheme], now[scheme])) ? before.own[scheme] : now[scheme];
    knownColors.value = { ...knownColors.value, [theme]: { own: { light: ownIn("light"), dark: ownIn("dark") }, known: now } };
  }

  function read(next: ThemeDesign & { name: string }) {
    const saved = editableDesignLook(next.name, next.files);
    scope.value = { theme: next.name, title: next.title, isLive: !!next.isLive, files: next.files, sourcesHash: next.sourcesHash, saved };
    look.value = clone(saved);
    giveKept();
  }

  // Edits over sources changed since keep their base, so that their save is refused rather than written over the change.
  function giveKept() {
    const current = scope.value;
    const kept = keptDesigns.value.find((x) => x.theme === current?.theme);
    if (!current || !kept) return;
    keptDesigns.value = keptDesigns.value.filter((x) => x !== kept);
    look.value = clone(kept.look);
    if (dirty.value) scope.value = { ...current, sourcesHash: kept.sourcesHash, saved: kept.saved };
  }

  // Another design takes the open one's place, as when it is deleted, here or by an agent: its edits wait for it to be back.
  function keepOpenEdits() {
    const edits = openEdits();
    if (edits.length) keptDesigns.value = [...edits, ...keptDesigns.value.filter((x) => x.theme !== edits[0].theme)];
  }

  /**
   * Takes the own design open, or none; true when the steps to undo are of colors no longer edited: another design's, or those of sources
   * changed elsewhere since, which an undo would write over. The edits stay while other sources of the same
   * design are read, as after an agent's edit, so that their save is refused rather than written over those.
   */
  function set(next: ThemeDesign | undefined): boolean {
    latest = next;
    const current = scope.value;
    if (!next?.name) {
      keepOpenEdits();
      scope.value = undefined;
      look.value = undefined;
      return !!current;
    }
    if (current?.theme === next.name) {
      return takeSources(current, { ...next, name: next.name });
    }
    keepOpenEdits();
    noteColors(next);
    read({ ...next, name: next.name });
    return true;
  }

  /** The open design as read again, perhaps with other sources; true when it took sources changed elsewhere. */
  function takeSources(current: DesignScope, next: ThemeDesign & { name: string }): boolean {
    if (current.sourcesHash === next.sourcesHash) {
      if (current.title !== next.title || current.isLive !== !!next.isLive) scope.value = { ...current, title: next.title, isLive: !!next.isLive };
      return false;
    }
    const saving = [...sent].some((x) => x.theme === next.name && sameFiles(x.files, next.files ?? {}));
    noteColors(next);
    if (dirty.value) return false;
    const edited = look.value;
    read(next);
    // the look was put back while its save was on its way: that is an edit over what was saved
    if (saving) look.value = edited;
    return !saving;
  }

  /** Takes the sources that came while there were edits, once those are undone; the answer is as that of `set`. */
  function takeLatest(): boolean {
    const current = scope.value;
    return !!current && !dirty.value && latest?.name === current.theme && takeSources(current, { ...latest, name: current.theme });
  }

  /** The open design's own colors: those it had when it was first opened here, or that it was given elsewhere since. */
  const colors = computed<SchemeColors | undefined>(() => scope.value && knownColors.value[scope.value.theme]?.own);
  const colorsShown = computed(() => {
    const [own, edited] = [colors.value, look.value];
    return !!own && !!edited && sameSchemes(own, edited);
  });

  /** Puts colors made over `before` over those the design has now: every color not edited is as it is now. */
  const rebaser = (before: DesignLook) => {
    const now = scope.value?.saved ?? before;
    return (from: PaletteStep): PaletteStep => ({
      light: mergeKeys(before.light, from.light, now.light),
      dark: mergeKeys(before.dark, from.dark, now.dark),
    });
  };

  /** Puts the design's own colors back in place of all the present ones; the answer is as that of `rebase`, when newer sources were read. */
  function applyColors(): ((colors: PaletteStep) => PaletteStep) | undefined {
    const before = scope.value?.saved;
    if (!look.value || !before) return undefined;
    // with no other edits left, the sources that came meanwhile are the ones to go on from
    const rebased = sameStyles(look.value.styles, before.styles) && readLatest() ? rebaser(before) : undefined;
    look.value = { ...look.value, ...clone(colors.value) };
    return rebased;
  }

  /** Reads the sources that came while the edits kept their base; false when there are none. */
  function readLatest(): boolean {
    const current = scope.value;
    if (!current || latest?.name !== current.theme || latest.sourcesHash === current.sourcesHash) return false;
    read({ ...latest, name: current.theme });
    return true;
  }

  /** Drops the open design's edits. */
  function drop() {
    if (scope.value && !readLatest()) look.value = clone(scope.value.saved);
  }

  /** Drops the edits of every design. */
  function dropAll() {
    keptDesigns.value = [];
    drop();
  }

  /** Another store or theme, whose designs have nothing of the ones before. */
  function startOver() {
    keptDesigns.value = [];
    knownColors.value = {};
    sent.clear();
    if (latest) noteColors(latest);
  }

  /** The open design's edits to save; none while there are none. */
  function pending(): PendingDesignLook | undefined {
    const current = scope.value;
    if (!current || !look.value || !dirty.value) return undefined;
    const written = clone(look.value);
    const save: PendingDesignLook = {
      theme: current.theme,
      files: designFiles(current, written),
      baseHash: current.sourcesHash,
      saved: (next) => {
        noteColors(next);
        sent.delete(save);
        if (scope.value?.theme !== current.theme || !next.name) {
          settleKept(current, written, next);
          return;
        }
        latest = next;
        const edited = look.value;
        read({ ...next, name: next.name });
        if (!same(edited, written)) look.value = edited;
      },
    };
    sent.add(save);
    return save;
  }

  // The save was on its way when its design was replaced: of the edits kept then, those it did not write stay, over what it wrote.
  function settleKept(from: DesignScope, written: DesignLook, next: ThemeDesign) {
    keptDesigns.value = keptDesigns.value.flatMap((x) => {
      if (x.theme !== from.theme || x.sourcesHash !== from.sourcesHash) return [x];
      return same(x.look, written) ? [] : [{ ...x, sourcesHash: next.sourcesHash, saved: written }];
    });
  }

  /**
   * Takes the design's sources as they are now for the base of its unsaved edits, which stay: their save was refused because the sources had
   * changed elsewhere, and saved again they are put over that change. Every color, style and font not edited is as the sources have it now.
   * The answer puts other colors of before, as those an undo brings back, over that change as well.
   */
  function rebase(next: ThemeDesign): ((colors: PaletteStep) => PaletteStep) | undefined {
    const current = scope.value;
    const edited = look.value;
    if (!current || !edited || next.name !== current.theme) return undefined;
    latest = next;
    noteColors(next);
    sent.clear();
    read({ ...next, name: current.theme });
    const now = scope.value?.saved ?? current.saved;
    const rebased = rebaser(current.saved);
    look.value = { ...rebased(edited), styles: clone(mergeStyles(current.saved.styles, edited.styles, now.styles)) };
    return rebased;
  }

  /** Drops the kept edits of the designs that are no more, as those whose deletion was published. */
  function forgetGone(exists: (theme: string) => boolean) {
    if (!waiting.value.every(exists)) keptDesigns.value = keptDesigns.value.filter((x) => exists(x.theme));
  }

  /** Every design's unsaved edits, to be kept for a session that ends, and given back. */
  const take = (): KeptDesign[] => [...openEdits(), ...keptDesigns.value];
  function give(kept: KeptDesign[]) {
    keptDesigns.value = kept;
    giveKept();
  }

  return { look, design, dirty, preview, waiting, colors, colorsShown, set, takeLatest, applyColors, drop, dropAll, startOver, pending, rebase, forgetGone, take, give };
}
