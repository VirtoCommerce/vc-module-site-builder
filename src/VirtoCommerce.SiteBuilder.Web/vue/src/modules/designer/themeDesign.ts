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
 * - unread: the sources could not be read.
 */
export type ThemeDesignStatus = "building" | "failed" | "stale" | "rebuild" | "built" | "unsupported" | "unread";

export const themeDesignUrl = (part: "sources" | "css", storeId: string) => `/api/site-builder/theme/${part}?${new URLSearchParams({ storeId })}`;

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
    ...(isText(value.theme) ? { theme: value.theme } : {}),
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
