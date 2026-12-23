import { isOwnDesign, designLookPaths } from "./themeDesign";
import type { SceneKit, SceneLook } from "./previewMessages";

/** The size the scene is laid out at, so it shows the storefront's layout for that width however small the card draws it. */
export const SCENE_WIDTH = 480;
export const SCENE_HEIGHT = 320;

// Nothing in the scene may run, load another document or reach the designer; the frame runs no scripts either.
const UNSAFE_ELEMENTS = "script, iframe, frame, object, embed, link, meta, base, form, style, noscript, template";
const URL_ATTRIBUTE = /^(?:href|src|srcset|action|formaction|xlink:href)$/i;
const SCRIPT_URL = /^\s*(?:javascript|vbscript|data:text\/html)/i;

/** The kit's markup without what could run or navigate. */
export function sceneMarkup(html: string): string {
  const doc = new DOMParser().parseFromString(`<!DOCTYPE html><body>${html}</body>`, "text/html");
  doc.body.querySelectorAll(UNSAFE_ELEMENTS).forEach((element) => element.remove());
  doc.body.querySelectorAll("*").forEach((element) => {
    for (const { name, value } of [...element.attributes]) {
      if (/^on/i.test(name) || (URL_ATTRIBUTE.test(name) && SCRIPT_URL.test(value))) element.removeAttribute(name);
    }
  });
  return doc.body.innerHTML;
}

const attribute = (value: string) => value.replace(/&/g, "&amp;").replace(/"/g, "&quot;").replace(/</g, "&lt;");

// A style sheet's text cannot close its element; "<\/style" reads the same in CSS.
const styleElement = (css: string) => (css ? `<style>${css.replace(/<\/(style)/gi, "<\\/$1")}</style>` : "");

const isWebUrl = (value: string) => {
  try {
    return ["http:", "https:"].includes(new URL(value).protocol);
  } catch {
    return false;
  }
};

export interface SceneParts {
  kit: SceneKit;
  /** A built-in design's name or an own design's slug. */
  design: string;
  /** The own design's CSS as last built; a built-in design's comes with the kit. */
  designCss?: string;
  look: SceneLook;
  /** The storefront's address, which the kit's relative URLs resolve against. */
  base?: string;
  dark?: boolean;
}

/** The scene's document: the kit's markup, styled by the storefront's CSS, the design's own and its look, as the storefront would. */
export function sceneDocument({ kit, design, designCss, look, base, dark }: SceneParts): string {
  const css = isOwnDesign(design) ? (designCss ?? "") : (kit.designs[design] ?? "");
  return [
    "<!DOCTYPE html>",
    `<html lang="en" data-design="${attribute(design)}"${dark ? ' class="dark"' : ""}>`,
    "<head>",
    '<meta charset="utf-8">',
    base && isWebUrl(base) ? `<base href="${attribute(base)}">` : "",
    // The document has the platform page's cross-origin embedder policy: a style sheet of another origin loads over CORS; one that fails
    // leaves the scene in fallback fonts.
    ...[...kit.cssHrefs, ...look.fonts].filter(isWebUrl).map((href) => `<link rel="stylesheet" crossorigin="anonymous" href="${attribute(href)}">`),
    styleElement(kit.css),
    styleElement(css),
    styleElement(look.css),
    styleElement("html, body { margin: 0; overflow: hidden; pointer-events: none; }"),
    "</head>",
    `<body>${sceneMarkup(kit.html)}</body>`,
    "</html>",
  ]
    .filter(Boolean)
    .join("\n");
}

/** The files of an own design's folder that make its look in a scene: its presets, fonts and basic styles. */
export function sceneLookFiles(theme: string, files: Record<string, string>): Record<string, string> {
  const paths = [...Object.values(designLookPaths(theme)), `designs/${theme}/design.json`];
  return Object.fromEntries(paths.filter((path) => path in files).map((path) => [path, files[path]]));
}
