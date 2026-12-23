import { shallowRef, watch } from "vue";
import { loadThemeDesign, loadThemeDesignCss } from "./api";
import { sceneDocument, sceneLookFiles } from "./designScene";
import { isOwnDesign } from "./themeDesign";
import type { DesignerMessage, SceneKit, SceneLook, SceneLookMessage } from "./previewMessages";
import type { Palette } from "./themeLook";
import type { ThemeStyles } from "./themeStyles";

/** How long the preview has to answer a scene's request. */
export const SCENE_ANSWER_MS = 10_000;
/** How many scenes are drawn at once: each one's document carries the storefront's whole CSS. */
export const SCENES_AT_ONCE = 2;

/**
 * - connecting: the preview is not connected yet.
 * - unsupported: the storefront previewed draws no scenes, or did not answer.
 * - unbuilt: the own design has no CSS yet, so a scene would not show it.
 */
export type DesignScene = { srcdoc: string } | { unavailable: "connecting" | "unsupported" | "unbuilt" };

export interface DesignScenesOptions {
  storeId: () => string | undefined;
  /** The preview draws scenes; undefined until it is connected. */
  draws: () => boolean | undefined;
  /** The previewed storefront's version: a kit of another one is asked again. */
  frontendVersion: () => string | undefined;
  send: (message: DesignerMessage) => void;
  /** The store's palette and styles, unsaved edits included, which the built-in designs show. */
  storeLook: () => { palette: Palette | null; styles: ThemeStyles | null };
  /** The folder of the own design the designer has open, unsaved look edits included; undefined for any other design. */
  openFolder?: (theme: string) => Record<string, string> | undefined;
  /** What an own design's scene is drawn from as of now: changes with its look or its CSS; undefined when that is not known. */
  ownRevision?: (theme: string) => string | undefined;
  storefrontUrl: () => string | undefined;
  dark?: () => boolean;
}

/**
 * Scenes of the designs: one small static page, rendered by the storefront's components and styled by the design's real CSS, its look over the
 * storefront's preset and the storefront's own CSS. The preview gives the kit once per storefront version and each design's look on request.
 */
export function useDesignScenes(options: DesignScenesOptions) {
  const kit = shallowRef<SceneKit>();
  const looks = new Map<string, (look: SceneLook | undefined) => void>();
  let kitAsked: string | undefined;
  let next = 0;
  let drawing = 0;
  const queued: (() => void)[] = [];

  const kitIsCurrent = () => !!kit.value && kit.value.builtWith === (options.frontendVersion() ?? kit.value.builtWith);

  function askKit() {
    if (!options.draws() || kitIsCurrent()) return;
    const version = options.frontendVersion() ?? "";
    if (kitAsked === version) return;
    kitAsked = version;
    options.send({ type: "sceneKit" });
  }

  // A new preview document answers again; its storefront may be another version.
  watch(
    [options.draws, options.frontendVersion],
    ([draws]) => {
      if (!draws) kitAsked = undefined;
      askKit();
    },
    { immediate: true },
  );

  function onKit(value: SceneKit) {
    kit.value = value;
  }

  function onLook(look: SceneLook) {
    looks.get(look.id)?.(look);
  }

  function waitForKit(): Promise<SceneKit | undefined> {
    if (kitIsCurrent()) return Promise.resolve(kit.value);
    askKit();
    return new Promise((resolve) => {
      const stop = watch(kit, () => {
        if (kitIsCurrent()) answer(kit.value);
      });
      const timer = setTimeout(() => answer(undefined), SCENE_ANSWER_MS);
      function answer(value: SceneKit | undefined) {
        clearTimeout(timer);
        stop();
        resolve(value);
      }
    });
  }

  function askLook(request: Omit<SceneLookMessage, "type" | "id">): Promise<SceneLook | undefined> {
    if (!options.draws()) return Promise.resolve(undefined);
    const id = `scene-${++next}`;
    return new Promise((resolve) => {
      const timer = setTimeout(() => answer(undefined), SCENE_ANSWER_MS);
      function answer(look: SceneLook | undefined) {
        clearTimeout(timer);
        looks.delete(id);
        resolve(look);
      }
      looks.set(id, answer);
      options.send({ type: "sceneLook", id, ...request });
    });
  }

  async function ownDesign(storeId: string, theme: string): Promise<{ files: Record<string, string>; css?: string }> {
    const open = options.openFolder?.(theme);
    const [files, css] = await Promise.all([open ?? loadThemeDesign(storeId, theme).then((x) => x.files), loadThemeDesignCss(storeId, theme)]);
    return { files, css };
  }

  /** The design's scene as of now, drawn once fewer than SCENES_AT_ONCE are; the server's and the preview's failures reject. */
  async function scene(design: string): Promise<DesignScene> {
    if (drawing < SCENES_AT_ONCE) drawing++;
    // the one that finishes hands its turn on
    else await new Promise<void>((resolve) => queued.push(resolve));
    try {
      return await draw(design);
    } finally {
      const turn = queued.shift();
      if (turn) turn();
      else drawing--;
    }
  }

  async function draw(design: string): Promise<DesignScene> {
    const storeId = options.storeId();
    const draws = options.draws();
    if (draws === undefined) return { unavailable: "connecting" };
    if (!storeId || !draws) return { unavailable: "unsupported" };
    const own = isOwnDesign(design) ? await ownDesign(storeId, design) : undefined;
    if (own && own.css === undefined) return { unavailable: "unbuilt" };
    const [current, look] = await Promise.all([
      waitForKit(),
      askLook(own ? { design, files: sceneLookFiles(design, own.files) } : { design, ...options.storeLook() }),
    ]);
    if (!current || !look) return { unavailable: "unsupported" };
    return {
      srcdoc: sceneDocument({ kit: current, design, designCss: own?.css, look, base: options.storefrontUrl(), dark: options.dark?.() }),
    };
  }

  /** Changes when the design's scene would look different or the preview could draw it now, so a shown one is drawn again. */
  const revision = (design: string): string =>
    JSON.stringify([isOwnDesign(design) ? (options.ownRevision?.(design) ?? "") : options.storeLook(), !!options.dark?.(), options.draws() ?? null]);

  return { kit, onKit, onLook, scene, revision };
}

export type DesignScenes = ReturnType<typeof useDesignScenes>;
