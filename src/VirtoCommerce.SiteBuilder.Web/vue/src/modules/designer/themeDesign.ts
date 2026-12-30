import { byCodeUnit, isRecord, isText, parseJson, same } from "./json";
import { readColors, type Palette, type ThemeLook } from "./themeLook";
import { themeErrors } from "./themePublication";
import { readStyles, stylesFile, type ThemeStyles } from "./themeStyles";
import { sha256, type ColorScheme, type ThemeSourcesMessage } from "./previewMessages";

/** The server's limit of a design's name. */
export const TITLE_MAX_LENGTH = 60;

/** What the design's CSS was built from and with, as the server keeps it beside the CSS. */
export interface ThemeDesignBuild {
  sourcesHash: string;
  builtWith: string;
}

/** The sources of the theme's design as the designer reads them: their drafts, else what is live. */
export interface ThemeDesign {
  /** Unset when the theme has no design. */
  name?: string;
  /** The name the owner gave the design when the designer created it, as "Acme"; `name` is its slug, as "sb-acme". */
  title?: string;
  /** The design's folder by path, as "designs/sb-acme/index.scss". */
  files: Record<string, string>;
  /** Empty when the theme has no design. */
  sourcesHash: string;
  /** Unset before the CSS is first built. */
  build?: ThemeDesignBuild;
  /** The CSS is missing or was built from other sources. */
  stale: boolean;
  /** A publication put the design live, so it can go back to how it was published. */
  isLive?: boolean;
}

/**
 * - building: the preview builds the CSS, or the server checks it.
 * - failed: the sources did not compile, the CSS breaks the rules or the server refused it.
 * - stale: the CSS is missing or older than the sources.
 * - rebuild: the CSS was built by another version of the storefront than the one previewed, so a publication refuses it.
 * - unsupported: the storefront previewed builds no designs.
 * - unread: the sources could not be read.
 */
export type ThemeDesignStatus = "building" | "failed" | "stale" | "rebuild" | "built" | "unsupported" | "unread";

/** One own design of the theme as the list of designs gives it. */
export interface ThemeDesignSummary {
  /** Its slug, as "sb-acme", which never changes. */
  name: string;
  title?: string;
  /** Deleted until the next theme publication removes it. */
  deleted: boolean;
  /** Its CSS is missing or older than its sources. */
  stale: boolean;
  /** What its CSS is built from, which a write of it is checked against. */
  sourcesHash: string;
  /** Customers have a published version of it, which its draft can go back to. */
  isLive: boolean;
  /** broken: its files are cut short, so it can only be deleted or go back to its published version. */
  status: "new" | "changed" | "published" | "deleted" | "broken";
  /** Once deleted, it can be brought back until the next theme publication. */
  canUndoDelete: boolean;
}

/** The theme's designs: what the store shows by the drafts and live, how many own designs it keeps, and the own ones. */
export interface ThemeDesignList {
  /** A built-in design's name or an own design's slug; unset: the storefront's default. `deleted`: the own one chosen and deleted since. */
  choice: { draft?: string; live?: string; deleted?: string };
  limit: number;
  designs: ThemeDesignSummary[];
}

/** store: the store shows it by the drafts; live: customers see it; changes: it has unpublished changes. */
export type DesignMarker = "store" | "live" | "changes";

/** A design as the gallery shows it. */
export interface DesignCard {
  name: string;
  label: string;
  own: boolean;
  open: boolean;
  /** Its files are cut short, so it can only be deleted or go back to its published version. */
  broken: boolean;
  /** It has a published version. */
  isLive: boolean;
  /** Its deletion can be undone, as the server says. */
  canUndoDelete: boolean;
  markers: DesignMarker[];
}

/** The deleted designs the store shows by its choice or live, in whose place a publication shows another. */
export const replacedDesigns = (list: ThemeDesignList | undefined): string[] =>
  (list?.designs ?? []).filter((x) => x.deleted && (x.name === list?.choice.deleted || x.name === list?.choice.live)).map((x) => x.name);

export const themeDesignUrl = (
  part: "design" | "design/sources" | "design/css" | "design/choice" | "design/restore" | "design/reset" | "designs",
  storeId: string,
  query: Record<string, string> = {},
) => `/api/site-builder/theme/${part}?${new URLSearchParams({ storeId, ...query })}`;

/** The own design's name, by its slug: a theme design's names start with "sb-", a built-in design's never do. */
export const isOwnDesign = (name: string | undefined) => !!name?.startsWith("sb-");

/** The files of an own design's folder that hold its look: its light and dark presets and its fonts and basic styles. */
export const designLookPaths = (theme: string) => ({
  light: `assets/presets/${theme}.json`,
  dark: `assets/presets/${theme}.dark.json`,
  styles: `designs/${theme}/styles.json`,
});

/** What an own design's folder holds of the look the Theme tab edits: its presets and its styles; the brand stays the store's. */
export type DesignLook = Pick<ThemeLook, "light" | "dark" | "styles">;

export type SchemeColors = Pick<DesignLook, ColorScheme>;

const SCHEMES: ColorScheme[] = ["light", "dark"];

/** The look in an own design's folder; a design without a dark preset has no dark colors in its palette. */
export function readDesignLook(theme: string, files: Record<string, string>): { palette: Palette; styles: ThemeStyles } {
  const paths = designLookPaths(theme);
  const dark = parseJson(files[paths.dark]);
  return {
    palette: { light: readColors(parseJson(files[paths.light])), ...(isRecord(dark) ? { dark: readColors(dark) } : {}) },
    styles: readStyles(parseJson(files[paths.styles])),
  };
}

/** The same as the Theme tab edits it: without a dark preset, its dark colors are none. */
export function editableDesignLook(theme: string, files: Record<string, string>): DesignLook {
  const { palette, styles } = readDesignLook(theme, files);
  return { light: palette.light, dark: palette.dark ?? {}, styles };
}

const byPath = (files: Record<string, string>) => Object.entries(files).sort(([a], [b]) => byCodeUnit(a, b));

export const sameFiles = (a: Record<string, string>, b: Record<string, string>) => same(byPath(a), byPath(b));

export const sameColors = (a: Record<string, string>, b: Record<string, string>) => {
  const tokens = Object.keys(a);
  return tokens.length === Object.keys(b).length && tokens.every((token) => a[token].toLowerCase() === b[token]?.toLowerCase());
};

export const sameSchemes = (a: SchemeColors, b: SchemeColors) => SCHEMES.every((x) => sameColors(a[x], b[x]));

// Undone edits may leave the tokens in another order, or an empty list of them.
const stylesKey = (styles: ThemeStyles) => {
  const { tokens = {}, ...rest } = stylesFile(styles);
  return [rest, byPath(tokens)];
};
export const sameStyles = (a: ThemeStyles, b: ThemeStyles) => same(stylesKey(a), stylesKey(b));

export const sameLook = (a: DesignLook, b: DesignLook) => sameSchemes(a, b) && sameStyles(a.styles, b.styles);

/** The keys of a preset that are no colors, which the look does not have. */
function otherKeys(preset: unknown): Record<string, unknown> {
  const colors = readColors(preset);
  return isRecord(preset) ? Object.fromEntries(Object.entries(preset).filter(([key]) => !(key in colors))) : {};
}

/** The own design's folder with its look as edited: only the files whose part changed are written again, keeping a preset's keys that are no colors. */
export function designFiles(current: { theme: string; files: Record<string, string>; saved: DesignLook }, edited: DesignLook): Record<string, string> {
  const paths = designLookPaths(current.theme);
  const files = { ...current.files };
  for (const scheme of SCHEMES) {
    if (same(edited[scheme], current.saved[scheme])) continue;
    files[paths[scheme]] = JSON.stringify({ ...otherKeys(parseJson(current.files[paths[scheme]])), ...edited[scheme] }, null, 2);
  }
  if (!same(edited.styles, current.saved.styles)) files[paths.styles] = JSON.stringify(stylesFile(edited.styles), null, 2);
  return files;
}

/** The hash of a folder as the server and the preview take it: SHA-256 of each path and content, ordered by path, so a build answers it. */
export const designSourcesHash = (files: Record<string, string>): Promise<string> =>
  sha256(
    Object.keys(files)
      .sort(byCodeUnit)
      .map((path) => `${path}\0${files[path]}\0`)
      .join(""),
  );

/** How the designer names a design by its name alone: a built-in one as "Soft", an own one by its slug. */
export function designLabel(name: string): string {
  if (isOwnDesign(name)) return name;
  return name
    .split("-")
    .map((x) => x.charAt(0).toUpperCase() + x.slice(1))
    .join(" ");
}

/** The storefront's built-in designs in their order, by its catalog's `theme.designs`; empty when it names none. */
export function catalogDesigns(catalog: unknown): string[] {
  const theme = isRecord(catalog) && isRecord(catalog.theme) ? catalog.theme : undefined;
  const designs: unknown[] = theme && Array.isArray(theme.designs) ? theme.designs : [];
  return [...new Set(designs.filter((x): x is string => isText(x) && /^[a-z0-9]+(?:-[a-z0-9]+)*$/.test(x) && !x.startsWith("sb-")))];
}

export function parseThemeDesignBuild(value: unknown): ThemeDesignBuild | undefined {
  return isRecord(value) && isText(value.sourcesHash) && typeof value.builtWith === "string"
    ? { sourcesHash: value.sourcesHash, builtWith: value.builtWith }
    : undefined;
}

export function parseThemeDesign(body: unknown): ThemeDesign {
  const value: Record<string, unknown> = isRecord(body) ? body : {};
  const files = isRecord(value.files) ? Object.fromEntries(Object.entries(value.files).filter((x): x is [string, string] => typeof x[1] === "string")) : {};
  const build = parseThemeDesignBuild(value.build);
  return {
    ...(isText(value.name) ? { name: value.name } : {}),
    ...(isText(value.title) ? { title: value.title } : {}),
    files,
    sourcesHash: typeof value.sourcesHash === "string" ? value.sourcesHash : "",
    ...(build ? { build } : {}),
    stale: value.stale === true,
    ...(value.isLive === true ? { isLive: true } : {}),
  };
}

const designStatuses = new Set<string>(["new", "changed", "published", "deleted", "broken"]);

function parseThemeDesignSummary(value: unknown): ThemeDesignSummary | undefined {
  if (!isRecord(value) || !isText(value.name) || !isOwnDesign(value.name)) return undefined;
  const status = typeof value.status === "string" && designStatuses.has(value.status) ? (value.status as ThemeDesignSummary["status"]) : "new";
  return {
    name: value.name,
    ...(isText(value.title) ? { title: value.title } : {}),
    deleted: value.deleted === true,
    stale: value.stale === true,
    sourcesHash: typeof value.sourcesHash === "string" ? value.sourcesHash : "",
    status,
    isLive: value.isLive === true,
    canUndoDelete: value.canUndoDelete === true,
  };
}

export function parseThemeDesignList(body: unknown): ThemeDesignList {
  const value: Record<string, unknown> = isRecord(body) ? body : {};
  const choice = isRecord(value.choice) ? value.choice : {};
  const designs = Array.isArray(value.designs) ? value.designs : [];
  return {
    choice: {
      ...(isText(choice.draft) ? { draft: choice.draft } : {}),
      ...(isText(choice.live) ? { live: choice.live } : {}),
      ...(isText(choice.deleted) ? { deleted: choice.deleted } : {}),
    },
    limit: typeof value.limit === "number" && value.limit > 0 ? value.limit : 0,
    designs: designs.map(parseThemeDesignSummary).filter((x): x is ThemeDesignSummary => !!x),
  };
}

export const themeSourcesMessage = (design: ThemeDesign | undefined): ThemeSourcesMessage | undefined =>
  design?.name && Object.keys(design.files).length ? { type: "themeSources", theme: design.name, files: design.files } : undefined;

/** Why the server refused the CSS: its violations (400), or the sources changed since they were built (409). */
export function cssRefusal(status: number, body: string): string[] {
  if (status !== 409) return themeErrors(status, body);
  try {
    const value = JSON.parse(body) as { error?: unknown };
    return typeof value.error === "string" && value.error ? [value.error] : [];
  } catch {
    return [];
  }
}
