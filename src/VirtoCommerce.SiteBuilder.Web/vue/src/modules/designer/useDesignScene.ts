import { onScopeDispose, ref, watch } from "vue";
import { watchDebounced } from "@vueuse/core";
import type { DesignScene } from "./useDesignScenes";

export interface DesignSceneOptions {
  design: () => string;
  /** Changes when the design's look or CSS does, so a shown scene is drawn again. */
  revision: () => string | undefined;
  /** The scene is on screen; one off screen is drawn once it shows. */
  visible: () => boolean;
  /** Draws the design's scene as of now, unless it is no longer wanted when its turn comes. */
  scene: (design: string, wanted: () => boolean) => Promise<DesignScene | undefined>;
}

export type DesignSceneState = "idle" | "loading" | "ready" | "connecting" | "unsupported" | "unanswered" | "unbuilt" | "failed";

/** One design's scene as the gallery shows it: drawn again when it changes, the one drawn before shown until then. */
export function useDesignScene(options: DesignSceneOptions) {
  const state = ref<DesignSceneState>("idle");
  const srcdoc = ref<string>();
  // The revision drawn, or being drawn.
  let drawn: string | undefined;
  let drawing = 0;

  async function draw() {
    const design = options.design();
    const revision = `${design}\0${options.revision() ?? ""}`;
    if (!options.visible() || drawn === revision) return;
    drawn = revision;
    const at = ++drawing;
    if (!srcdoc.value) state.value = "loading";
    try {
      const next = await options.scene(design, () => at === drawing && options.visible());
      if (at !== drawing) return;
      // Not drawn for now: the scene drawn before stays, and the next chance draws it again.
      if (!next || ("unavailable" in next && ["connecting", "unanswered"].includes(next.unavailable))) {
        drawn = undefined;
        if (!next || srcdoc.value) return;
      }
      srcdoc.value = "srcdoc" in next ? next.srcdoc : undefined;
      state.value = "srcdoc" in next ? "ready" : next.unavailable;
    } catch (e) {
      if (at !== drawing) return;
      console.warn("[site-builder] A design's scene is not drawn", e);
      drawn = undefined;
      if (!srcdoc.value) state.value = "failed";
    }
  }

  // a scene that is gone gives up its turn
  onScopeDispose(() => drawing++);

  watch([options.visible, options.design], () => void draw(), { immediate: true });
  // An edited look shows once the edits pause, not on every step of a color picker.
  watchDebounced(options.revision, () => void draw(), { debounce: 400 });

  return { state, srcdoc };
}
