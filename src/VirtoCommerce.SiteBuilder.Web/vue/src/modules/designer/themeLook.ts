import type { DesignerSaveFile } from "./designerSave";
import { THEME_FILES, type ThemePart } from "./history";
import { isRecord, isText, same } from "./json";
import type { ColorScheme, StorefrontPreset, StorefrontPresets } from "./previewMessages";
import { humanize } from "./schema";
import { stylesFile, type ThemeStyles } from "./themeStyles";

export interface Brand {
  /** The logo on light backgrounds: the header in the light theme. */
  logoUrl?: string;
  /** The logo on dark backgrounds: the footer, and the header in the dark theme. */
  secondaryLogoUrl?: string;
  faviconUrl?: string;
}

export type BrandField = keyof Brand;

export const BRAND_FIELDS: BrandField[] = ["logoUrl", "secondaryLogoUrl", "faviconUrl"];

export const BRAND_LABELS: Record<BrandField, { label: string; hint: string }> = {
  logoUrl: { label: "SITE_BUILDER.DESIGNER.THEME.LOGO", hint: "SITE_BUILDER.DESIGNER.THEME.LOGO_HINT" },
  secondaryLogoUrl: { label: "SITE_BUILDER.DESIGNER.THEME.SECONDARY_LOGO", hint: "SITE_BUILDER.DESIGNER.THEME.SECONDARY_LOGO_HINT" },
  faviconUrl: { label: "SITE_BUILDER.DESIGNER.THEME.FAVICON", hint: "SITE_BUILDER.DESIGNER.THEME.FAVICON_HINT" },
};

/** A token left out keeps the storefront preset's color. */
export interface Palette {
  light: Record<string, string>;
  /** Without it, the storefront has no dark theme. */
  dark?: Record<string, string>;
}

export interface ThemeLook {
  brand: Brand;
  light: Record<string, string>;
  dark: Record<string, string>;
  styles: ThemeStyles;
}

export type LookPart = keyof ThemeLook;

export const LOOK_FILES: Readonly<Record<LookPart, ThemePart>> = { brand: "brand", light: "palette", dark: "darkPalette", styles: "styles" };

const LOOK_PARTS = Object.keys(LOOK_FILES) as LookPart[];

const SETTINGS_LOGOS: Record<BrandField, string> = {
  logoUrl: "logo_image",
  secondaryLogoUrl: "logo_inverted_image",
  faviconUrl: "favicon_image",
};

export function currentSettings(data: unknown): Record<string, unknown> {
  if (!isRecord(data)) return {};
  const current = typeof data.current === "string" && isRecord(data.presets) ? data.presets[data.current] : data.current;
  if (!isRecord(current)) return {};
  return typeof data.current === "string" && isRecord(current.settings) ? current.settings : current;
}

export function readBrand(file: unknown, settingsData?: unknown): Brand {
  const source = isRecord(file) ? file : undefined;
  const settings = source ? {} : currentSettings(settingsData);
  return Object.fromEntries(
    BRAND_FIELDS.map((field) => [field, source ? source[field] : settings[SETTINGS_LOGOS[field]]]).filter(([, value]) => isText(value)),
  ) as Brand;
}

export const readColors = (file: unknown): Record<string, string> =>
  isRecord(file) ? (Object.fromEntries(Object.entries(file).filter(([, value]) => isText(value))) as Record<string, string>) : {};

const COLOR_REFERENCE = /^var\(\s*--([\w-]+)\s*\)$/;

/**
 * A preset's colors with each `var(--color-...)` replaced by the color it names in `scope`: a saved palette holds plain colors only. One that
 * names no color there is left out.
 */
export function plainColors(colors: Record<string, string>, scope: Record<string, string> = colors): Record<string, string> {
  const resolve = (value: string | undefined, seen: string[] = []): string | undefined => {
    const token = value?.trim().match(COLOR_REFERENCE)?.[1].replace(/-/g, "_");
    if (!token) return value;
    return seen.includes(token) ? undefined : resolve(scope[token], [...seen, token]);
  };
  return readColors(Object.fromEntries(Object.entries(colors).map(([token, value]) => [token, resolve(value)])));
}

/** Whether the Theme tab shows a scheme's color token. */
export type ShownToken = (scheme: ColorScheme, token: string) => boolean;

/** A preset's colors of the tokens shown. The storefront sets the dark colors over the light ones, so a dark color may name a light one. */
export function presetColors(scheme: ColorScheme, { light, dark = {} }: StorefrontPreset, shownToken: ShownToken): Record<string, string> {
  const colors = scheme === "dark" ? plainColors(dark, { ...light, ...dark }) : plainColors(light);
  return Object.fromEntries(Object.entries(colors).filter(([token]) => shownToken(scheme, token)));
}

/** Whether the look's colors are the preset's, as far as it sets them. */
export function hasPreset(look: Pick<ThemeLook, ColorScheme>, preset: StorefrontPreset, shownToken: ShownToken): boolean {
  const matches = (scheme: ColorScheme, colors: Record<string, string>) =>
    Object.entries(colors).every(([token, color]) => look[scheme][token]?.toLowerCase() === color.toLowerCase());
  const light = presetColors("light", preset, shownToken);
  return Object.keys(light).length > 0 && matches("light", light) && matches("dark", presetColors("dark", preset, shownToken));
}

/**
 * The one preset the look's colors are, by its name: the storefront's active one when several look the same. A built-in design without a
 * palette shows the active one; `own`: the look is an own design's.
 */
export function presetShown(
  look: Pick<ThemeLook, ColorScheme>,
  { presets, active }: StorefrontPresets,
  shownToken: ShownToken,
  own: boolean,
): string | undefined {
  if (!own && !Object.keys(look.light).length && !Object.keys(look.dark).length) return active;
  const names = presets.filter((x) => hasPreset(look, x, shownToken)).map((x) => x.name);
  return names.find((x) => x === active) ?? names[0];
}

export const brandFile = (brand: Brand): Brand =>
  Object.fromEntries(BRAND_FIELDS.map((field) => [field, brand[field]?.trim()]).filter(([, value]) => !!value)) as Brand;

export function lookFileContent(look: ThemeLook, part: LookPart) {
  if (part === "brand") return brandFile(look.brand);
  return part === "styles" ? stylesFile(look.styles) : look[part];
}

export function lookFiles(theme: string, look: ThemeLook, saved: ThemeLook): { part: LookPart; file: Omit<DesignerSaveFile, "eTag"> }[] {
  return LOOK_PARTS.filter((part) => !same(lookFileContent(look, part), lookFileContent(saved, part))).map((part) => ({
    part,
    file: { path: THEME_FILES[LOOK_FILES[part]](theme), content: lookFileContent(look, part) },
  }));
}

/**
 * An empty brand is left out so that the published one shows, unless it is the theme's own. A palette without light
 * colors and styles without a value are null, because a publication then keeps none.
 */
export function lookDraft(look: ThemeLook, emptyBrand = false): { brand?: Brand; palette: Palette | null; styles: ThemeStyles | null } {
  const brand = brandFile(look.brand);
  const hasLight = Object.keys(look.light).length > 0;
  const hasDark = Object.keys(look.dark).length > 0;
  const styles = stylesFile(look.styles);
  return {
    ...(Object.keys(brand).length || emptyBrand ? { brand } : {}),
    palette: hasLight ? { light: look.light, ...(hasDark ? { dark: look.dark } : {}) } : null,
    styles: Object.keys(styles).length ? styles : null,
  };
}

export interface PaletteRow {
  token: string;
  value?: string;
  known: boolean;
}

export interface PaletteFamily {
  family: string;
  rows: PaletteRow[];
}

const COLOR_PREFIX = /^color_/;
const SHADE = /_(\d+)$/;

export const tokenFamily = (token: string) => (SHADE.test(token) ? token.replace(COLOR_PREFIX, "").replace(SHADE, "") : "");

export const tokenLabel = (token: string): string => humanize(token.replace(COLOR_PREFIX, "")) || token;

export function paletteFamilies(tokens: string[], values: Record<string, string>): PaletteFamily[] {
  const rows: PaletteRow[] = [
    ...tokens.map((token) => ({ token, value: values[token], known: true })),
    ...Object.keys(values)
      .filter((token) => !tokens.includes(token))
      .map((token) => ({ token, value: values[token], known: false })),
  ];
  const families = new Map<string, PaletteRow[]>();
  for (const row of rows) {
    const family = tokenFamily(row.token);
    families.set(family, [...(families.get(family) ?? []), row]);
  }
  return [...families].sort(([a], [b]) => Number(!a) - Number(!b)).map(([family, familyRows]) => ({ family, rows: familyRows }));
}

export interface TokenOption {
  value: string;
  label: string;
  color?: string;
  unknown?: boolean;
}

export function tokenOptions(tokens: string[], colors: Record<string, string>, current?: unknown): TokenOption[] {
  const options: TokenOption[] = tokens.map((token) => ({ value: token, label: tokenLabel(token), ...(colors[token] ? { color: colors[token] } : {}) }));
  if (isText(current) && !tokens.includes(current)) options.unshift({ value: current, label: current, unknown: true });
  return options;
}
