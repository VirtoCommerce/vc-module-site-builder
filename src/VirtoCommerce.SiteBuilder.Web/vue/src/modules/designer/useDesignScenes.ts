import { shallowReactive, shallowRef, watch } from "vue";
import { loadThemeDesign, loadThemeDesignCss } from "./api";
import { basePreset, ownDesignLook, sceneDocument, sceneLookRequest } from "./designScene";
import { isOwnDesign } from "./themeDesign";
import type { DesignerMessage, SceneKit, SceneLook, SceneLookMessage, StorefrontPresets } from "./previewMessages";
import type { Palette } from "./themeLook";
import type { ThemeStyles } from "./themeStyles";

/** How long the preview has to answer a scene's request. */
export const SCENE_ANSWER_MS = 10_000;
/** How many scenes are drawn at once: each one's document carries the storefront's whole CSS. */
const SCENES_AT_ONCE = 2;

/**
 * - connecting: the preview is not connected yet.
 * - unsupported: the storefront previewed draws no scenes.
 * - unanswered: the preview did not answer in time, which says nothing about the scene drawn before.
 * - unbuilt: the own design has no CSS yet, so a scene would not show it.
 */
export type DesignScene = { srcdoc: string } | { unavailable: "connecting" | "unsupported" | "unanswered" | "unbuilt" };

export interface DesignScenesOptions {
  storeId: () => string | undefined;
  /** The preview draws scenes; undefined until it is connected. */
  draws: () => boolean | undefined;
  /** The previewed storefront's version: a kit of another one is asked again. */
  frontendVersion: () => string | undefined;
  send: (message: DesignerMessage) => void;
  /** The store's palette and styles, unsaved edits included, which the built-in designs show. */
  storeLook: () => { palette: Palette | null; styles: ThemeStyles | null };
  /** The previewed storefront's presets, which the designer asks for: a built-in design's palette goes over the active one, an own design's over `default`. */
  presets: () => StorefrontPresets | undefined;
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
  const looks = new Map<string, (look?: SceneLook) => void>();
  /** The look a design's scene stopped waiting for, for the scene to be drawn again with it rather than wait as long once more. */
  const late = shallowReactive(new Map<string, { request: string; look: SceneLook }>());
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
      if (!draws) {
        kitAsked = undefined;
        late.clear();
      }
      // The document asked for these looks is gone.
      if (draws === undefined) [...looks.values()].forEach((answer) => answer());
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

  /** What `read` gives once it gives something, or undefined when the preview has not answered in time. */
  function waitFor<T>(read: () => T | undefined): Promise<T | undefined> {
    const now = read();
    if (now !== undefined) return Promise.resolve(now);
    return new Promise((resolve) => {
      const stop = watch(read, (value) => {
        if (value !== undefined) answer(value);
      });
      const timer = setTimeout(() => answer(undefined), SCENE_ANSWER_MS);
      function answer(value: T | undefined) {
        clearTimeout(timer);
        stop();
        resolve(value);
      }
    });
  }

  function waitForKit(): Promise<SceneKit | undefined> {
    askKit();
    return waitFor(() => (kitIsCurrent() ? kit.value : undefined));
  }

  function askLook(design: string, request: Omit<SceneLookMessage, "type" | "id">): Promise<SceneLook | undefined> {
    if (!options.draws()) return Promise.resolve(undefined);
    const key = JSON.stringify(request);
    const known = late.get(design);
    if (known?.request === key) return Promise.resolve(known.look);
    const id = `scene-${++next}`;
    return new Promise((resolve) => {
      const timer = setTimeout(() => {
        looks.set(id, (look) => {
          looks.delete(id);
          if (look) late.set(design, { request: key, look });
        });
        resolve(undefined);
      }, SCENE_ANSWER_MS);
      looks.set(id, (look) => {
        clearTimeout(timer);
        looks.delete(id);
        resolve(look);
      });
      options.send({ type: "sceneLook", id, ...request });
    });
  }

  async function ownDesign(storeId: string, theme: string): Promise<{ files: Record<string, string>; css?: string }> {
    const open = options.openFolder?.(theme);
    const [files, css] = await Promise.all([open ?? loadThemeDesign(storeId, theme).then((x) => x.files), loadThemeDesignCss(storeId, theme)]);
    return { files, css };
  }

  /**
   * The design's scene as of now, drawn once fewer than SCENES_AT_ONCE are; undefined when it is no longer `wanted` by then. The server's
   * failures reject.
   */
  async function scene(design: string, wanted: () => boolean = () => true): Promise<DesignScene | undefined> {
    if (drawing < SCENES_AT_ONCE) drawing++;
    // the one that finishes hands its turn on
    else await new Promise<void>((resolve) => queued.push(resolve));
    try {
      return wanted() ? await draw(design) : undefined;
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
    const presets = await waitFor(options.presets);
    if (!presets) return { unavailable: "unanswered" };
    const ownLook = own && ownDesignLook(design, own.files);
    const { palette, styles } = ownLook ?? options.storeLook();
    const preset = basePreset(presets, design);
    const request = sceneLookRequest(preset, palette, styles, ownLook?.fonts);
    const [current, look] = await Promise.all([waitForKit(), askLook(design, request)]);
    if (!current || !look) return { unavailable: "unanswered" };
    return {
      srcdoc: sceneDocument({
        kit: current,
        design,
        designCss: own?.css,
        look,
        preset: preset?.name,
        base: options.storefrontUrl(),
        // without dark colors the storefront stays light, and its light ones do not apply under .dark
        dark: !!request.darkPreset && options.dark?.(),
      }),
    };
  }

  /** Changes when the design's scene would look different or the preview could draw it now, so a shown one is drawn again. */
  const revision = (design: string): string =>
    JSON.stringify([
      isOwnDesign(design) ? (options.ownRevision?.(design) ?? "") : options.storeLook(),
      basePreset(options.presets(), design)?.name ?? null,
      !!options.dark?.(),
      options.draws() ?? null,
      kitIsCurrent(),
      late.get(design)?.look.id ?? null,
    ]);

  return { onKit, onLook, scene, revision };
}

export type DesignScenes = ReturnType<typeof useDesignScenes>;
