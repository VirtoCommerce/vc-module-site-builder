import { isRecord, isText } from "./json";
import { themeErrors } from "./themePublication";
import type { ThemeSourcesMessage } from "./previewMessages";

/** What the design's CSS was built from and with, as the server keeps it beside the CSS. */
export interface ThemeDesignBuild {
  sourcesHash: string;
  builtWith: string;
}

/** The sources of the theme's design as the designer reads them: their drafts, else what is live. */
export interface ThemeDesign {
  /** Unset when the theme has no design. */
  theme?: string;
  /** The name the owner gave the design when the designer created it, as "Acme"; `theme` is its slug, as "sb-acme". */
  title?: string;
  /** The built-in design the own one was created from, as "soft". */
  base?: string;
  /**
   * The design the store is to show, its draft over what is live: a built-in design of the storefront, as "soft", or the own design by its
   * name. Unset: the own design when there is one, else the storefront's default.
   */
  choice?: string;
  /** The own design deleted since the last theme publication, which can be brought back until the next one. */
  deleted?: { theme: string; title?: string };
  /** The design's folder by path, as "designs/sb-acme/index.scss". */
  files: Record<string, string>;
  /** Empty when the theme has no design. */
  sourcesHash: string;
  /** Unset before the CSS is first built. */
  build?: ThemeDesignBuild;
  /** The CSS is missing or was built from other sources. */
  stale: boolean;
}

/**
 * - building: the preview builds the CSS, or the server checks it.
 * - failed: the sources did not compile, the CSS breaks the rules or the server refused it.
 * - stale: the CSS is missing or older than the sources.
 * - rebuild: the CSS was built by another version of the storefront than the one previewed, so a publication refuses it.
 * - unsupported: the storefront previewed builds no designs.
 */
export type ThemeDesignStatus = "building" | "failed" | "stale" | "rebuild" | "built" | "unsupported";

export const themeDesignUrl = (part: "sources" | "css" | "design" | "design/choice" | "design/restore", storeId: string, query: Record<string, string> = {}) =>
  `/api/site-builder/theme/${part}?${new URLSearchParams({ storeId, ...query })}`;

/** The own design's name, by its slug: a theme design's names start with "sb-", a built-in design's never do. */
export const isOwnDesign = (name: string | undefined) => !!name?.startsWith("sb-");

/**
 * The design the store shows by the drafts: the chosen one, else the own design, else none, which is the storefront's default. A choice of an
 * own design that is not the theme's (deleted since) is none as well.
 */
export function effectiveDesign(design: ThemeDesign | undefined): string | undefined {
  const choice = design?.choice;
  if (choice && !isOwnDesign(choice)) return choice;
  return design?.theme;
}

/** The built-in design the store shows by the drafts, for the preview's draft theme; undefined for the own design or the default. */
export function builtInDesign(design: ThemeDesign | undefined): string | undefined {
  const name = effectiveDesign(design);
  return name && !isOwnDesign(name) ? name : undefined;
}

/** How the designer names a design: the own one by the name the owner gave it, a built-in one by its name, as "Soft". */
export function designLabel(name: string, design?: ThemeDesign): string {
  if (isOwnDesign(name)) return name === design?.theme && design.title ? design.title : name;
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
  const deleted = isRecord(value.deleted) && isText(value.deleted.theme) ? { theme: value.deleted.theme, title: value.deleted.title } : undefined;
  return {
    ...(isText(value.theme) ? { theme: value.theme } : {}),
    ...(isText(value.title) ? { title: value.title } : {}),
    ...(isText(value.base) ? { base: value.base } : {}),
    ...(isText(value.choice) ? { choice: value.choice } : {}),
    ...(deleted ? { deleted: { theme: deleted.theme, ...(isText(deleted.title) ? { title: deleted.title } : {}) } } : {}),
    files,
    sourcesHash: typeof value.sourcesHash === "string" ? value.sourcesHash : "",
    ...(build ? { build } : {}),
    stale: value.stale === true,
  };
}

export const themeSourcesMessage = (design: ThemeDesign | undefined): ThemeSourcesMessage | undefined =>
  design?.theme && Object.keys(design.files).length ? { type: "themeSources", theme: design.theme, files: design.files } : undefined;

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
