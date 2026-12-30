import { computed, ref, shallowReadonly, shallowRef } from "vue";
import {
  ApiError,
  copyThemeDesign,
  createThemeDesign,
  deleteThemeDesign,
  listThemeDesigns,
  loadThemeDesign,
  renameThemeDesign,
  resetThemeDesignLook,
  restoreThemeDesign,
  saveThemeDesignChoice,
  saveThemeDesignCss,
  saveThemeDesignSources,
} from "./api";
import {
  cssRefusal,
  designLabel,
  designSourcesHash,
  isOwnDesign,
  themeSourcesMessage,
  type ThemeDesign,
  type ThemeDesignList,
  type ThemeDesignStatus,
  type ThemeDesignSummary,
} from "./themeDesign";
import { themeErrors } from "./themePublication";
import type { ThemeBuilt, ThemeSourcesMessage, ThemeViolation } from "./previewMessages";

export interface ThemeDesignOptions {
  /** Whether the storefront previewed builds designs, by its catalog; undefined until it has loaded. */
  builds: () => boolean | undefined;
  connected: () => boolean;
  send: (message: ThemeSourcesMessage) => void;
  /** The version of the storefront previewed, which a publication requires the CSS to be built with. */
  frontendVersion: () => string | undefined;
  /** The storefront's built-in designs in their order, by the catalog previewed; empty: it offers no choice. */
  designs: () => string[];
  /** The hash of the catalog previewed, which the server checks a choice and a new design against. */
  catalogHash: () => string | undefined;
  maySave: boolean;
  /** Before a new design opens in the place of the open one: saves the open one's edits; false: they were refused, so it stays open. */
  leave?: () => Promise<boolean>;
  /** The CSS was saved as the design's draft, so the theme's drafts changed. */
  onSaved?: () => void;
}

/**
 * The theme's designs and the one open in the designer, which the preview shows and the Theme tab edits; the store shows the one chosen, which
 * opening another does not change. The preview builds an own design's CSS from the sources it is sent, and the CSS it built from the sources
 * the server stores is saved as the design's draft, which the next theme publication puts live.
 */
export function useThemeDesign(options: ThemeDesignOptions) {
  /** The theme's designs as last read; unset until then. */
  const list = shallowRef<ThemeDesignList>();
  /** The design open: a built-in one, as "soft", or an own one by its name; unset: the storefront's default. */
  const opened = ref<string>();
  /** The open own design's sources; unset while a built-in design or the default is open. */
  const design = shallowRef<ThemeDesign>();
  const building = ref(false);
  const violations = ref<ThemeViolation[]>([]);
  const hints = ref<ThemeViolation[]>([]);
  const error = ref<string>();
  /** The server's reasons for refusing the CSS; one with no reason given is an empty one. */
  const refused = ref<string[]>();
  /** A choice, a new design, a deletion or a bring-back on its way, and the server's reasons for refusing the last one. */
  const acting = ref(false);
  const actionErrors = ref<string[]>();
  /** The latest read of the sources failed: what is known of the design may be out of date. */
  const readFailed = ref(false);
  /** The latest read of the list failed: opening a design does not make up for it. */
  const listFailed = ref(false);
  /** The store's list is on its way for the first time: which design is open is not known yet. */
  const listLoading = ref(false);
  /** The store was taken back to the storefront's default here, which its line in the gallery is to say. */
  const tookDefault = ref(false);
  let storeId: string | undefined;
  // The list and the sources are counted apart: opening a design must not drop the list on its way.
  let listReads = 0;
  let sourceReads = 0;
  // Only the latest save's answer is shown; the build it saves is not saved twice while it runs.
  let saves = 0;
  const savingBuild = shallowRef<ThemeBuilt>();
  // The hash of the folder last sent as edited and not saved: its build is shown, never saved.
  let previewHash: string | undefined;
  let previews = 0;
  /** Counts the times the preview was sent the stored sources, which replace the unsaved edits it showed. */
  const storedSends = ref(0);

  function reset() {
    building.value = false;
    violations.value = [];
    hints.value = [];
    error.value = undefined;
    refused.value = undefined;
  }

  /** The message for a preview that builds designs, which then builds the CSS. */
  function take(): ThemeSourcesMessage | undefined {
    const message = options.builds() ? themeSourcesMessage(design.value) : undefined;
    if (!message) return undefined;
    reset();
    previewHash = undefined;
    previews++;
    storedSends.value++;
    building.value = true;
    return message;
  }

  /** Sent with the handshake, because a preview reloaded has lost the sources. */
  const handshake = (): ThemeSourcesMessage[] => {
    const message = take();
    return message ? [message] : [];
  };

  function rebuild() {
    if (!options.connected()) return;
    const message = take();
    if (message) options.send(message);
  }

  /**
   * Has the preview build the design as edited in the Theme tab and not saved, so that the edit shows; its violations show too, but its CSS
   * is not saved, as the server keeps only CSS built from the sources it stores. Without files, the stored sources are built again.
   */
  async function preview(files: Record<string, string> | undefined) {
    const current = design.value;
    if (!current?.name || !options.connected() || !options.builds()) return;
    if (!files) {
      if (previewHash) rebuild();
      return;
    }
    const request = ++previews;
    const hash = await designSourcesHash(files);
    if (request !== previews || design.value?.name !== current.name || hash === previewHash) return;
    reset();
    previewHash = hash;
    building.value = true;
    options.send({ type: "themeSources", theme: current.name, files });
  }

  /** An own design the list has, neither deleted nor broken, which can be open. */
  const openable = (name: string | undefined, known = list.value) =>
    !isOwnDesign(name) || !!known?.designs.some((x) => x.name === name && !x.deleted && x.status !== "broken");

  /**
   * Reads the designs and the open own design's sources, and has the preview build them when they changed; the answer is those sources, unless
   * a later read took over. The first read opens the design the store shows, and a read that finds the open one gone opens it as well.
   */
  async function load(id: string): Promise<ThemeDesign | undefined> {
    const read = ++listReads;
    if (id !== storeId) {
      storeId = id;
      list.value = undefined;
      listFailed.value = false;
      listLoading.value = true;
      opened.value = undefined;
      close();
      savingBuild.value = undefined;
      actionErrors.value = undefined;
      tookDefault.value = false;
    }
    const next = await listThemeDesigns(id).catch(() => undefined);
    if (read !== listReads) return undefined;
    listLoading.value = false;
    readFailed.value = !next;
    listFailed.value = !next;
    if (!next) return undefined;
    // the storefront's default has no card: a design the store comes to show opens in its place
    if (!list.value || !opened.value || !openable(opened.value, next)) opened.value = next.choice.draft;
    list.value = next;
    return readOpened(id);
  }

  /** Reads the list again and answers it as last read, whichever read that was; undefined when that read failed. */
  async function readList(id: string): Promise<ThemeDesignList | undefined> {
    let read: number;
    do {
      read = listReads + 1;
      await load(id);
    } while (read !== listReads && id === storeId);
    return id === storeId && !listFailed.value ? list.value : undefined;
  }

  async function readOpened(id: string): Promise<ThemeDesign | undefined> {
    const read = ++sourceReads;
    const name = opened.value;
    if (!name || !isOwnDesign(name)) {
      close();
      return undefined;
    }
    const next = await loadThemeDesign(id, name).catch(() => undefined);
    if (id !== storeId || read !== sourceReads || opened.value !== name) return undefined;
    readFailed.value = !next;
    if (!next) return undefined;
    show(next);
    return next;
  }

  /** No own design is open: what the preview builds stops showing. */
  function close() {
    design.value = undefined;
    previewHash = undefined;
    readFailed.value = false;
    reset();
  }

  /** Opens a design for the preview to show and the Theme tab to edit; the design the store shows stays. */
  async function open(name: string | undefined) {
    const id = storeId;
    if (!id || (name === opened.value && !readFailed.value) || !openable(name)) return;
    opened.value = name;
    close();
    await readOpened(id);
  }

  function show(next: ThemeDesign) {
    const changed = next.name !== design.value?.name || next.sourcesHash !== design.value?.sourcesHash;
    design.value = next;
    if (changed) {
      reset();
      rebuild();
    }
  }

  const leave = async () => !options.leave || (await options.leave());

  /** A write of the designs' drafts, after which they are read again; `opens` names the design it opens, as a new one, by the server's answer. */
  async function act(write: (id: string) => Promise<ThemeDesign>, opens?: (written: ThemeDesign) => string | undefined): Promise<boolean> {
    const id = storeId;
    if (!id || acting.value || !options.maySave) return false;
    acting.value = true;
    actionErrors.value = undefined;
    try {
      if (opens && !(await leave())) return false;
      const next = await write(id);
      // edits made to the open design meanwhile are saved too; refused, it stays open and the design written is in the list
      const left = opens && (await leave());
      if (id !== storeId) return false;
      const name = left ? opens(next) : opened.value;
      if (name !== opened.value) {
        opened.value = name;
        close();
      }
      await load(id);
      options.onSaved?.();
      return true;
    } catch (e) {
      if (id !== storeId) return false;
      actionErrors.value = e instanceof ApiError ? themeErrors(e.status, e.body) : [];
      // the designs may have changed elsewhere since they were read: those stored are shown instead
      if (e instanceof ApiError) void load(id);
      return false;
    } finally {
      acting.value = false;
    }
  }

  const summary = (name: string): ThemeDesignSummary | undefined => list.value?.designs.find((x) => x.name === name);

  /** Chooses the design the store shows: a built-in one, as "soft", or an own one by its name. */
  const choose = (name: string) => act((id) => saveThemeDesignChoice(id, name, options.catalogHash()));
  /** Takes the store back to the storefront's default and shows it, which a storefront without designs has as well. */
  async function chooseDefault(): Promise<boolean> {
    const done = await act(
      (id) => saveThemeDesignChoice(id, ""),
      () => undefined,
    );
    if (done) tookDefault.value = true;
    return done;
  }
  // the answer names no design when it made none
  const written = (next: ThemeDesign) => next.name || opened.value;
  /** Creates an own design from the storefront's example of a built-in one and opens it; the store keeps the design it shows. */
  const create = (base: string, title: string) => act((id) => createThemeDesign(id, base, title, options.catalogHash()), written);
  /** Copies an own design and opens the copy; without a title the server calls it after the design it copies. */
  const copy = (name: string, title?: string) => act((id) => copyThemeDesign(id, name, title), written);
  const rename = (name: string, title: string) => act((id) => renameThemeDesign(id, name, title, summary(name)?.sourcesHash));
  const remove = (name: string) => act((id) => deleteThemeDesign(id, summary(name)?.sourcesHash ?? "", name));
  const restore = (name: string) => act((id) => restoreThemeDesign(id, name));
  /** Takes the open own design back to how it was published, dropping all that was saved of it since but its name. */
  const resetLook = () => act((id) => resetThemeDesignLook(id, design.value?.name ?? "", design.value?.sourcesHash ?? ""));
  /** The same for a damaged design, open or not: its files have no hash to check the write against. */
  const resetBroken = (name: string) => act((id) => resetThemeDesignLook(id, name, ""));

  /** The design the store shows by the drafts; unset: the storefront's default. */
  const choice = computed(() => list.value?.choice.draft);
  /** How the designer names a design: an own one by the name the owner gave it. */
  const label = (name: string) => summary(name)?.title ?? designLabel(name);

  /**
   * Saves the own design's folder as the Theme tab edited its look; the answer is the sources as they are now, whose CSS is then built and
   * saved. Throws the server's refusal, a 412 when the sources changed since `baseHash`, as by an agent.
   */
  async function saveSources(edited: { theme: string; files: Record<string, string>; baseHash: string }): Promise<ThemeDesign | undefined> {
    const id = storeId;
    if (!id || !options.maySave) return undefined;
    const next = await saveThemeDesignSources(id, edited.theme, edited.files, edited.baseHash);
    if (id !== storeId) return undefined;
    if (opened.value === edited.theme) {
      // a read on its way has the sources of before
      sourceReads++;
      readFailed.value = false;
      show(next);
    }
    options.onSaved?.();
    return next;
  }

  const designs = computed(() => options.designs());
  const mayChooseDefault = computed(() => options.maySave && !!choice.value);
  /** There is a choice to make or to take back; without built-in designs, only the latter. */
  const hasGallery = computed(() => !!designs.value.length || mayChooseDefault.value || tookDefault.value);
  // deleted designs count until a publication removes them, as the server counts them
  const full = computed(() => !!list.value?.limit && list.value.designs.length >= list.value.limit);
  const retry = () => (storeId ? load(storeId) : undefined);

  function onBuilt(built: ThemeBuilt) {
    const current = design.value;
    if (!current?.name || built.theme !== current.name) return;
    // a late answer for sources or edits sent before the last ones; a build that failed has no hash and shows its error
    const edited = built.sourcesHash !== current.sourcesHash;
    if (edited && built.sourcesHash && built.sourcesHash !== previewHash) return;
    building.value = false;
    violations.value = built.violations;
    hints.value = built.hints;
    error.value = built.error;
    refused.value = undefined;
    if (edited || built.error || built.violations.length || !built.css || !options.maySave) return;
    const saved = current.build;
    if (!current.stale && saved?.sourcesHash === built.sourcesHash && saved.builtWith === built.builtWith) return;
    if (savingBuild.value?.sourcesHash === built.sourcesHash && savingBuild.value.builtWith === built.builtWith) return;
    void save(built);
  }

  async function save(built: ThemeBuilt) {
    const id = storeId;
    if (!id) return;
    const request = ++saves;
    savingBuild.value = built;
    // another design may be open by the time the server answers, or the same one with other sources
    const isShown = () => request === saves && design.value?.name === built.theme && design.value?.sourcesHash === built.sourcesHash;
    try {
      const build = await saveThemeDesignCss(id, { ...built, name: built.theme });
      if (id !== storeId) return;
      if (design.value && isShown()) {
        refused.value = undefined;
        design.value = { ...design.value, build: build ?? { sourcesHash: built.sourcesHash, builtWith: built.builtWith }, stale: false };
      }
      // shown or not, the save changed the drafts
      options.onSaved?.();
    } catch (e) {
      if (id !== storeId || !isShown()) return;
      refused.value = e instanceof ApiError ? cssRefusal(e.status, e.body) : [];
      // the sources changed since they were sent: those stored are built instead
      if (e instanceof ApiError && e.status === 409) void load(id);
    } finally {
      if (request === saves) savingBuild.value = undefined;
    }
  }

  const listUnread = computed(() => listFailed.value && !list.value);

  const status = computed<ThemeDesignStatus | undefined>(() => {
    const current = design.value;
    if (readFailed.value || listUnread.value) return "unread";
    if (!current?.name) return undefined;
    const builds = options.builds();
    if (builds === false) return "unsupported";
    if (builds && (building.value || savingBuild.value?.theme === current.name)) return "building";
    if (error.value || violations.value.length || refused.value) return "failed";
    if (current.stale) return "stale";
    const version = options.frontendVersion();
    return version && current.build && current.build.builtWith !== version ? "rebuild" : "built";
  });

  const frontendVersion = computed(() => options.frontendVersion());

  /** The open own design's sources are not here, or which design is open is not known: its look has nothing to be edited over. */
  const locked = computed(() => (isOwnDesign(opened.value) && !design.value?.name) || listUnread.value || listLoading.value);

  return {
    list: shallowReadonly(list),
    opened: shallowReadonly(opened),
    choice,
    label,
    design: shallowReadonly(design),
    status,
    locked,
    violations: shallowReadonly(violations),
    hints: shallowReadonly(hints),
    error: shallowReadonly(error),
    refused: shallowReadonly(refused),
    frontendVersion,
    designs,
    mayChooseDefault,
    hasGallery,
    full,
    acting: shallowReadonly(acting),
    actionErrors: shallowReadonly(actionErrors),
    maySave: options.maySave,
    load,
    readList,
    retry,
    open,
    handshake,
    rebuild,
    onBuilt,
    choose,
    chooseDefault,
    create,
    copy,
    rename,
    remove,
    restore,
    resetLook,
    resetBroken,
    saveSources,
    preview,
    storedSends: shallowReadonly(storedSends),
    openable,
  };
}

export type ThemeDesignState = ReturnType<typeof useThemeDesign>;
