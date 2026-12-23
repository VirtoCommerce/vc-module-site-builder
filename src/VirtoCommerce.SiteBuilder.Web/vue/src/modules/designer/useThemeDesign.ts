import { computed, ref, shallowRef } from "vue";
import {
  ApiError,
  createThemeDesign,
  deleteThemeDesign,
  loadThemeDesign,
  resetThemeDesignLook,
  restoreThemeDesign,
  saveThemeDesignChoice,
  saveThemeDesignCss,
  saveThemeDesignSources,
} from "./api";
import { cssRefusal, designSourcesHash, themeSourcesMessage, type ThemeDesign, type ThemeDesignStatus } from "./themeDesign";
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
 * The theme's design: the preview builds its CSS from the sources it is sent, and the CSS it built from the sources the server stores is
 * saved as the design's draft, which the next theme publication puts live.
 */
export function useThemeDesign(options: ThemeDesignOptions) {
  const design = shallowRef<ThemeDesign>();
  const building = ref(false);
  const saving = ref(false);
  const violations = ref<ThemeViolation[]>([]);
  const hints = ref<ThemeViolation[]>([]);
  const error = ref<string>();
  /** The server's reasons for refusing the CSS; one with no reason given is an empty one. */
  const refused = ref<string[]>();
  /** A choice, a new design, a deletion or a bring-back on its way, and the server's reasons for refusing the last one. */
  const acting = ref(false);
  const actionErrors = ref<string[]>();
  let storeId: string | undefined;
  let reads = 0;
  // Only the latest save's answer is shown; the build it saves is not saved twice while it runs.
  let saves = 0;
  let savingBuild: ThemeBuilt | undefined;
  // A late answer for sources sent before is not taken for the current ones.
  let sent = new Set<string>();
  // The hash of the folder last sent as edited and not saved: its build is shown, never saved.
  let previewHash: string | undefined;
  let previews = 0;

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
    sent.add(design.value!.sourcesHash);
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
    if (!current?.theme || !options.connected() || !options.builds()) return;
    if (!files) {
      if (previewHash) rebuild();
      return;
    }
    const request = ++previews;
    const hash = await designSourcesHash(files);
    if (request !== previews || design.value?.theme !== current.theme || hash === previewHash) return;
    reset();
    previewHash = hash;
    building.value = true;
    options.send({ type: "themeSources", theme: current.theme, files });
  }

  /** Reads the sources, and has the preview build them when they changed; the answer is those sources, unless a later read took over. */
  async function load(id: string): Promise<ThemeDesign | undefined> {
    const read = ++reads;
    if (id !== storeId) {
      storeId = id;
      design.value = undefined;
      sent = new Set();
      savingBuild = undefined;
      actionErrors.value = undefined;
      reset();
    }
    const next = await loadThemeDesign(id).catch(() => undefined);
    if (read !== reads || !next) return undefined;
    show(next);
    return next;
  }

  function show(next: ThemeDesign) {
    const changed = next.theme !== design.value?.theme || next.sourcesHash !== design.value?.sourcesHash;
    design.value = next;
    if (changed) {
      reset();
      rebuild();
    }
  }

  /** A write of the design's drafts; the answer is the sources as they are now. */
  async function act(write: (id: string) => Promise<ThemeDesign>): Promise<boolean> {
    const id = storeId;
    if (!id || acting.value || !options.maySave) return false;
    acting.value = true;
    actionErrors.value = undefined;
    try {
      const next = await write(id);
      if (id !== storeId) return false;
      // a read on its way has the sources of before
      reads++;
      show(next);
      options.onSaved?.();
      return true;
    } catch (e) {
      if (id !== storeId) return false;
      actionErrors.value = e instanceof ApiError ? themeErrors(e.status, e.body) : [];
      // the sources changed since they were read: those stored are shown instead
      if (e instanceof ApiError && e.status === 409) void load(id);
      return false;
    } finally {
      acting.value = false;
    }
  }

  /** Chooses the design the store shows: a built-in one, as "soft", or the own design by its name. */
  const choose = (name: string) => act((id) => saveThemeDesignChoice(id, name, options.catalogHash()));
  /** Creates the own design from the storefront's example of a built-in one, and chooses it. */
  const create = (base: string, title: string) => act((id) => createThemeDesign(id, base, title, options.catalogHash()));
  const remove = () => act((id) => deleteThemeDesign(id, design.value?.sourcesHash ?? ""));
  const restore = () => act((id) => restoreThemeDesign(id));
  /** Takes the own design's presets and styles back to the published ones, dropping what was saved of them since. */
  const resetLook = () => act((id) => resetThemeDesignLook(id, design.value?.theme ?? "", design.value?.sourcesHash ?? ""));

  /**
   * Saves the own design's folder as the Theme tab edited its look; the answer is the sources as they are now, whose CSS is then built and
   * saved. Throws the server's refusal, a 409 when the sources changed since `baseHash`, as by an agent.
   */
  async function saveSources(save: { theme: string; files: Record<string, string>; baseHash: string }): Promise<ThemeDesign | undefined> {
    const id = storeId;
    if (!id || !options.maySave) return undefined;
    const next = await saveThemeDesignSources(id, save.theme, save.files, save.baseHash);
    if (id !== storeId) return undefined;
    // a read on its way has the sources of before
    reads++;
    show(next);
    options.onSaved?.();
    return next;
  }

  const designs = computed(() => options.designs());

  function onBuilt(built: ThemeBuilt) {
    const current = design.value;
    if (!current?.theme || built.theme !== current.theme) return;
    // a late answer for sources sent before, or for edits sent before the last ones; a build that failed has no hash and shows its error
    const edited = built.sourcesHash !== current.sourcesHash;
    if (edited && built.sourcesHash && (sent.has(built.sourcesHash) || built.sourcesHash !== previewHash)) return;
    building.value = false;
    violations.value = built.violations;
    hints.value = built.hints;
    error.value = built.error;
    refused.value = undefined;
    if (edited || built.error || built.violations.length || !built.css || !options.maySave) return;
    const saved = current.build;
    if (!current.stale && saved?.sourcesHash === built.sourcesHash && saved.builtWith === built.builtWith) return;
    if (savingBuild?.sourcesHash === built.sourcesHash && savingBuild.builtWith === built.builtWith) return;
    void save(built);
  }

  async function save(built: ThemeBuilt) {
    const id = storeId;
    if (!id) return;
    const request = ++saves;
    savingBuild = built;
    saving.value = true;
    try {
      const build = await saveThemeDesignCss(id, built);
      const current = design.value;
      if (id !== storeId || !current || current.sourcesHash !== built.sourcesHash) return;
      // a later save's answer is the one shown, but this one changed the drafts too
      if (request === saves) {
        refused.value = undefined;
        design.value = { ...current, build: build ?? { sourcesHash: built.sourcesHash, builtWith: built.builtWith }, stale: false };
      }
      options.onSaved?.();
    } catch (e) {
      if (id !== storeId || request !== saves) return;
      refused.value = e instanceof ApiError ? cssRefusal(e.status, e.body) : [];
      // the sources changed since they were sent: those stored are built instead
      if (e instanceof ApiError && e.status === 409) void load(id);
    } finally {
      if (request === saves) {
        saving.value = false;
        savingBuild = undefined;
      }
    }
  }

  const status = computed<ThemeDesignStatus | undefined>(() => {
    const current = design.value;
    if (!current?.theme) return undefined;
    const builds = options.builds();
    if (builds === false) return "unsupported";
    if (builds && (building.value || saving.value)) return "building";
    if (error.value || violations.value.length || refused.value) return "failed";
    if (current.stale) return "stale";
    const version = options.frontendVersion();
    return version && current.build && current.build.builtWith !== version ? "rebuild" : "built";
  });

  const frontendVersion = computed(() => options.frontendVersion());

  return {
    design,
    status,
    violations,
    hints,
    error,
    refused,
    frontendVersion,
    designs,
    acting,
    actionErrors,
    maySave: options.maySave,
    load,
    handshake,
    rebuild,
    onBuilt,
    choose,
    create,
    remove,
    restore,
    resetLook,
    saveSources,
    preview,
  };
}

export type ThemeDesignState = ReturnType<typeof useThemeDesign>;
