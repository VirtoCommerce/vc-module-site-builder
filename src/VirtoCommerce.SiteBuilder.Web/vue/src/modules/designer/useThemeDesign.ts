import { computed, ref, shallowReadonly, shallowRef } from "vue";
import {
  ApiError,
  copyThemeDesign,
  createThemeDesign,
  deleteThemeDesign,
  listThemeDesigns,
  loadThemeDesign,
  renameThemeDesign,
  restoreThemeDesign,
  saveThemeDesignChoice,
  saveThemeDesignCss,
} from "./api";
import {
  cssRefusal,
  designLabel,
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
  /** The CSS was saved as the design's draft, so the theme's drafts changed. */
  onSaved?: () => void;
}

/**
 * The theme's designs and the one open in the designer, which the preview shows; the store shows the one chosen, which opening another does
 * not change. The preview builds an own design's CSS from the sources it is sent, and the CSS it built from the sources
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
  let storeId: string | undefined;
  // The list and the sources are counted apart: opening a design must not drop the list on its way.
  let listReads = 0;
  let sourceReads = 0;
  // Only the latest save's answer is shown; the build it saves is not saved twice while it runs.
  let saves = 0;
  const savingBuild = shallowRef<ThemeBuilt>();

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
      opened.value = undefined;
      close();
      savingBuild.value = undefined;
      actionErrors.value = undefined;
    }
    const next = await listThemeDesigns(id).catch(() => undefined);
    if (read !== listReads) return undefined;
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
    readFailed.value = false;
    reset();
  }

  /** Opens a design for the preview to show; the design the store shows stays. */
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

  /** A write of the designs' drafts, after which they are read again; `opens` opens the design written, as a new one. */
  async function act(write: (id: string) => Promise<ThemeDesign>, opens = false): Promise<boolean> {
    const id = storeId;
    if (!id || acting.value || !options.maySave) return false;
    acting.value = true;
    actionErrors.value = undefined;
    try {
      const next = await write(id);
      if (id !== storeId) return false;
      if (opens && next.name && next.name !== opened.value) {
        opened.value = next.name;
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
  /** Creates an own design from the storefront's example of a built-in one and opens it; the store keeps the design it shows. */
  const create = (base: string, title: string) => act((id) => createThemeDesign(id, base, title, options.catalogHash()), true);
  /** Copies an own design and opens the copy; without a title the server calls it after the design it copies. */
  const copy = (name: string, title?: string) => act((id) => copyThemeDesign(id, name, title), true);
  const rename = (name: string, title: string) => act((id) => renameThemeDesign(id, name, title, summary(name)?.sourcesHash));
  const remove = (name: string) => act((id) => deleteThemeDesign(id, summary(name)?.sourcesHash ?? "", name));
  const restore = (name: string) => act((id) => restoreThemeDesign(id, name));

  /** The design the store shows by the drafts; unset: the storefront's default. */
  const choice = computed(() => list.value?.choice.draft);
  /** How the designer names a design: an own one by the name the owner gave it. */
  const label = (name: string) => summary(name)?.title ?? designLabel(name);

  const designs = computed(() => options.designs());
  // deleted designs count until a publication removes them, as the server counts them
  const full = computed(() => !!list.value?.limit && list.value.designs.length >= list.value.limit);
  const retry = () => (storeId ? load(storeId) : undefined);

  function onBuilt(built: ThemeBuilt) {
    const current = design.value;
    if (!current?.name || built.theme !== current.name) return;
    // a late answer for sources sent before the last ones; a build that failed has no hash and shows its error
    const other = built.sourcesHash !== current.sourcesHash;
    if (other && built.sourcesHash) return;
    building.value = false;
    violations.value = built.violations;
    hints.value = built.hints;
    error.value = built.error;
    refused.value = undefined;
    if (other || built.error || built.violations.length || !built.css || !options.maySave) return;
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

  /** Colors and styles are edited of the store's look only: an own design open locks them, or its edits would go to that look. */
  const locked = computed(() => isOwnDesign(opened.value) || listUnread.value);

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
    create,
    copy,
    rename,
    remove,
    restore,
  };
}

export type ThemeDesignState = ReturnType<typeof useThemeDesign>;
