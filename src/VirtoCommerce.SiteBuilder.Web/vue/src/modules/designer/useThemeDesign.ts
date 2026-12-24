import { computed, ref, shallowRef } from "vue";
import { ApiError, loadThemeDesign, saveThemeDesignCss } from "./api";
import { cssRefusal, themeSourcesMessage, type ThemeDesign, type ThemeDesignStatus } from "./themeDesign";
import type { ThemeBuilt, ThemeSourcesMessage, ThemeViolation } from "./previewMessages";

export interface ThemeDesignOptions {
  /** Whether the storefront previewed builds designs, by its catalog; undefined until it has loaded. */
  builds: () => boolean | undefined;
  connected: () => boolean;
  send: (message: ThemeSourcesMessage) => void;
  /** The version of the storefront previewed, which a publication requires the CSS to be built with. */
  frontendVersion: () => string | undefined;
  maySave: boolean;
  /** The CSS was saved as the design's draft, so the theme's drafts changed. */
  onSaved?: () => void;
  /** The design the preview was sent is gone from the theme: only a reload takes it off the preview. */
  onGone?: () => void;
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
  /** The latest read of the sources failed: what is known of the design may be out of date. */
  const readFailed = ref(false);
  let storeId: string | undefined;
  let reads = 0;
  // Only the latest save's answer is shown; the build it saves is not saved twice while it runs.
  let saves = 0;
  let savingBuild: ThemeBuilt | undefined;
  // A late answer for sources sent before is not taken for the current ones.
  let sent = new Set<string>();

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

  /** Reads the sources, and has the preview build them when they changed. */
  async function load(id: string) {
    const read = ++reads;
    if (id !== storeId) {
      storeId = id;
      design.value = undefined;
      sent = new Set();
      savingBuild = undefined;
      readFailed.value = false;
      reset();
    }
    const next = await loadThemeDesign(id).catch(() => undefined);
    if (read !== reads) return;
    readFailed.value = !next;
    if (!next) return;
    const changed = next.theme !== design.value?.theme || next.sourcesHash !== design.value?.sourcesHash;
    design.value = next;
    if (changed) {
      reset();
      rebuild();
    }
    if (!next.theme && sent.size) {
      sent = new Set();
      options.onGone?.();
    }
  }

  const retry = () => (storeId ? load(storeId) : undefined);

  function onBuilt(built: ThemeBuilt) {
    const current = design.value;
    if (!current?.theme || built.theme !== current.theme) return;
    if (built.sourcesHash !== current.sourcesHash && sent.has(built.sourcesHash)) return;
    building.value = false;
    violations.value = built.violations;
    hints.value = built.hints;
    error.value = built.error;
    refused.value = undefined;
    if (built.error || built.violations.length || !built.css || !options.maySave) return;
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
    if (readFailed.value) return "unread";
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

  return { design, status, violations, hints, error, refused, frontendVersion, maySave: options.maySave, load, retry, handshake, rebuild, onBuilt };
}

export type ThemeDesignState = ReturnType<typeof useThemeDesign>;
