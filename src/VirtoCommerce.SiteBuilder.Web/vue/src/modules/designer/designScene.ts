import { isRecord, isTextList, parseJson } from "./json";
import { isOwnDesign, designLookPaths } from "./themeDesign";
import { readColors, type Palette } from "./themeLook";
import { readStyles, type ThemeStyles } from "./themeStyles";
import type { SceneKit, SceneLook, SceneLookMessage, StorefrontPreset, StorefrontPresets } from "./previewMessages";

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

const fontFamily = (name: string) => name.trim().replace(/^["']|["']$/g, "").toLowerCase();

/** The font style sheets the look's CSS neither holds nor imports: the answer does not name them, and an older storefront leaves them all out. */
export function fontsToLink(fonts: string[], css: string): string[] {
  const held = new Set([...css.matchAll(/@font-face\s*\{[^}]*?font-family\s*:\s*([^;}]+)/gi)].map(([, name]) => fontFamily(name)));
  const imported = new Set([...css.matchAll(/@import\s+url\(\s*["']?([^"')]+)["']?\s*\)/gi)].map(([, href]) => href));
  return fonts.filter(isWebUrl).filter((font) => {
    const { href, searchParams } = new URL(font);
    const families = searchParams.getAll("family").map((x) => fontFamily(x.split(":")[0]));
    return !imported.has(href) && !(families.length && families.every((x) => held.has(x)));
  });
}

export interface SceneParts {
  kit: SceneKit;
  /** A built-in design's name or an own design's slug. */
  design: string;
  /** The own design's CSS as last built; a built-in design's comes with the kit. */
  designCss?: string;
  look: SceneLook;
  /** The preset a built-in design shows over, whose rules the kit's CSS scopes to its name; an own design's preset has the design's name. */
  preset?: string;
  /** An own design's fonts, from its design.json, linked unless the look's CSS holds them; a built-in one's come with the kit. */
  fonts?: string[];
  /** The storefront's address, which the kit's relative URLs resolve against. */
  base?: string;
  dark?: boolean;
}

/** The scene's document: the kit's markup, styled by the storefront's CSS, the design's own and its look, as the storefront would. */
export function sceneDocument({ kit, design, designCss, look, preset, fonts, base, dark }: SceneParts): string {
  const css = isOwnDesign(design) ? (designCss ?? "") : (kit.designs[design] ?? "");
  const presetName = isOwnDesign(design) ? design : preset;
  const presetAttribute = presetName ? ` data-preset="${attribute(presetName)}"` : "";
  return [
    "<!DOCTYPE html>",
    `<html lang="en" data-design="${attribute(design)}"${presetAttribute}${dark ? ' class="dark"' : ""}>`,
    "<head>",
    '<meta charset="utf-8">',
    base && isWebUrl(base) ? `<base href="${attribute(base)}">` : "",
    // The document has the platform page's cross-origin embedder policy: a style sheet of another origin loads over CORS; one that fails
    // leaves the scene in fallback fonts.
    ...[...kit.cssHrefs, ...(isOwnDesign(design) ? fontsToLink(fonts ?? [], look.css) : (kit.designFonts[design] ?? [])), ...look.fonts].filter(isWebUrl).map((href) => `<link rel="stylesheet" crossorigin="anonymous" href="${attribute(href)}">`),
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

/** An own design's design.json, which names its fonts. */
const designFile = (theme: string) => `designs/${theme}/design.json`;

/** The files of an own design's folder that make its look in a scene: its presets, fonts and basic styles. */
export function sceneLookFiles(theme: string, files: Record<string, string>): Record<string, string> {
  const paths = [...Object.values(designLookPaths(theme)), designFile(theme)];
  return Object.fromEntries(paths.filter((path) => path in files).map((path) => [path, files[path]]));
}

/** The preset a design's palette goes over: the storefront's active one for the store's palette, its default one for an own design's. */
export function basePreset(presets: StorefrontPresets | undefined, design: string): StorefrontPreset | undefined {
  const list = presets?.presets ?? [];
  const active = isOwnDesign(design) ? undefined : presets?.active;
  return list.find((x) => x.name === active) ?? list.find((x) => x.name === "default") ?? list[0];
}

/** A design's look as the storefront makes it: its palette over the base preset; a palette without dark colors has no dark scheme. */
export function sceneLookRequest(
  base: StorefrontPreset | undefined,
  palette: Palette | null | undefined,
  styles: ThemeStyles | null | undefined,
  fonts?: string[],
): Omit<SceneLookMessage, "type" | "id"> {
  const dark = palette ? palette.dark && { ...base?.dark, ...palette.dark } : base?.dark;
  return { preset: { ...base?.light, ...palette?.light }, ...(dark ? { darkPreset: dark } : {}), ...(styles ? { styles } : {}), ...(fonts?.length ? { fonts } : {}) };
}

/** An own design's look from its folder: its presets, its styles.json and the fonts of its design.json. */
export function ownDesignLook(theme: string, files: Record<string, string>): { palette: Palette; styles: ThemeStyles; fonts: string[] } {
  const paths = designLookPaths(theme);
  const dark = parseJson(files[paths.dark]);
  const fonts = parseJson(files[designFile(theme)]);
  return {
    palette: { light: readColors(parseJson(files[paths.light])), ...(isRecord(dark) ? { dark: readColors(dark) } : {}) },
    styles: readStyles(parseJson(files[paths.styles])),
    fonts: isRecord(fonts) && isTextList(fonts.fonts) ? fonts.fonts : [],
  };
}
