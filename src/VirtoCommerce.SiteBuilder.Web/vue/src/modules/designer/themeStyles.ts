import { isRecord, isText, mergeKeys, same } from "./json";
import { humanize } from "./schema";

export interface StyleToken {
  type: string;
  /** basic: a field of the designer; advanced: for agents. */
  level: string;
}

export type StyleTokens = Record<string, StyleToken>;

export interface GoogleFont {
  source: "google";
  family: string;
  weights?: number[];
  italic?: boolean;
}

export interface FileFont {
  source: "file";
  family: string;
  files: { url: string; weight?: number; style?: string }[];
}

export type ThemeFont = GoogleFont | FileFont;

export interface ThemeStyles {
  fonts?: ThemeFont[];
  tokens?: Record<string, string>;
  shadow?: string;
}

/** As the server's: a value or a font past these limits is refused on save. */
export const MAX_FONTS = 4;
export const MAX_FONT_FILES = 8;
export const FONT_FILE_TYPES = [".woff2", ".woff", ".ttf", ".otf"];
export const FONT_WEIGHTS = [100, 200, 300, 400, 500, 600, 700, 800, 900];
export const FONT_FAMILY = /^[A-Za-z0-9](?:[A-Za-z0-9 ]{0,62}[A-Za-z0-9])?$/;
export const SHADOWS = ["none", "strong"] as const;

export const STYLE_CHOICES: Readonly<Record<string, readonly string[]>> = {
  weight: FONT_WEIGHTS.map(String),
  "font-style": ["normal", "italic"],
  "text-transform": ["none", "uppercase", "lowercase", "capitalize"],
};

const PX_IN_REM = 16;
const RANGES: Readonly<Record<string, { min: number; max: number }>> = {
  length: { min: 0, max: 64 },
  size: { min: 8, max: 160 },
  width: { min: 640, max: 2560 },
};

export const styleRange = (type: string): { min: number; max: number } | undefined => RANGES[type];

/** As the server's: letter spacing is 0, or from -0.2em to 0.2em. */
export const MAX_LETTER_SPACING_EM = 0.2;

export const readStyleTokens = (value: unknown): StyleTokens =>
  isRecord(value) ? (Object.fromEntries(Object.entries(value).filter(([, x]) => isRecord(x) && isText(x.type) && isText(x.level))) as unknown as StyleTokens) : {};

export const basicTokens = (tokens: StyleTokens): string[] => Object.keys(tokens).filter((token) => tokens[token].level === "basic");

const isFont = (x: unknown): x is ThemeFont => isRecord(x) && isText(x.family) && (x.source !== "file" || (Array.isArray(x.files) && x.files.every(isRecord)));

/** Values of the server's shapes are kept, also those the designer has no field for; others are left out. */
export function readStyles(file: unknown): ThemeStyles {
  if (!isRecord(file)) return {};
  const { fonts, tokens, shadow } = file;
  return {
    ...(Array.isArray(fonts) ? { fonts: fonts.filter(isFont) } : {}),
    ...(isRecord(tokens) ? { tokens: Object.fromEntries(Object.entries(tokens).filter(([, value]) => isText(value))) as Record<string, string> } : {}),
    ...(isText(shadow) ? { shadow } : {}),
  };
}

export const stylesFile = ({ fonts, tokens, ...rest }: ThemeStyles): ThemeStyles => ({
  ...(fonts?.length ? { fonts } : {}),
  ...(tokens && Object.keys(tokens).length ? { tokens } : {}),
  ...rest,
});

/** A token's name: the designer's own, or, for a token newer than this designer, its name as words. */
export const styleTokenLabel = (token: string, label: (key: string) => string | undefined): string =>
  label(`SITE_BUILDER.DESIGNER.THEME.STYLE_TOKENS.${token}`) ?? humanize(token.replace(/^vc_/, ""));

/** A value that is not an option, such as a font removed since, comes first as it is, so that its field shows it rather than nothing. */
export const withCurrentOption = (options: { value: string; label: string }[] | undefined, current?: string) =>
  options && current && !options.some((x) => x.value === current) ? [{ value: current, label: current }, ...options] : options;

export const otherTokenCount = (styles: ThemeStyles, tokens: StyleTokens): number =>
  Object.keys(styles.tokens ?? {}).filter((token) => tokens[token] && tokens[token].level !== "basic").length;

export function setStyleToken(styles: ThemeStyles, token: string, value: string | null): ThemeStyles {
  const { [token]: _old, ...tokens } = styles.tokens ?? {};
  return { ...styles, tokens: value ? { ...styles.tokens, [token]: value } : tokens };
}

export function setShadow({ shadow: _old, ...styles }: ThemeStyles, shadow: string | null): ThemeStyles {
  return shadow ? { ...styles, shadow } : styles;
}

interface Face {
  weight?: number;
  style?: string;
}

export const sameFace = (a: Face, b: Face) => (a.weight ?? 400) === (b.weight ?? 400) && (a.style ?? "normal") === (b.style ?? "normal");

/** A file of a weight and style the font has replaces that file: the storefront would load both for one face. */
export function addFont(styles: ThemeStyles, font: ThemeFont): ThemeStyles {
  const fonts = styles.fonts ?? [];
  const at = fonts.findIndex((x) => x.family === font.family);
  if (at < 0) return fonts.length < MAX_FONTS ? { ...styles, fonts: [...fonts, font] } : styles;
  const old = fonts[at];
  const added =
    old.source === "file" && font.source === "file" ? { ...old, files: [...old.files.filter((x) => !font.files.some((file) => sameFace(x, file))), ...font.files] } : font;
  if (added.source === "file" && added.files.length > MAX_FONT_FILES) return styles;
  return { ...styles, fonts: fonts.map((x, i) => (i === at ? added : x)) };
}

/** A token that names a font the theme lacks is refused on save, so it goes with the font. */
export function removeFont(styles: ThemeStyles, family: string, tokens: StyleTokens): ThemeStyles {
  return {
    ...styles,
    fonts: styles.fonts?.filter((x) => x.family !== family),
    tokens: Object.fromEntries(Object.entries(styles.tokens ?? {}).filter(([token, value]) => tokens[token]?.type !== "font" || value !== family)),
  };
}

const fontsByFamily = ({ fonts }: ThemeStyles) => Object.fromEntries((fonts ?? []).map((x) => [x.family, x]));

/** Both sides' changes over `base`, by the token and the font; a font one side removed stays while a token of the other names it. */
export function mergeStyles(base: ThemeStyles, mine: ThemeStyles, theirs: ThemeStyles): ThemeStyles {
  if (same(base, mine)) return theirs;
  const tokens = mergeKeys(base.tokens, mine.tokens, theirs.tokens);
  const named = new Set(Object.values(tokens));
  const fonts = mergeKeys(fontsByFamily(base), fontsByFamily(mine), fontsByFamily(theirs));
  for (const font of [...(mine.fonts ?? []), ...(theirs.fonts ?? [])]) {
    if (named.has(font.family)) fonts[font.family] ??= font;
  }
  const shadow = mine.shadow === base.shadow ? theirs.shadow : mine.shadow;
  return {
    ...(theirs.fonts || Object.keys(fonts).length ? { fonts: Object.values(fonts) } : {}),
    ...(theirs.tokens || Object.keys(tokens).length ? { tokens } : {}),
    ...(shadow ? { shadow } : {}),
  };
}

export function normalizeStyleValue(type: string, value: string): string {
  const text = value.trim();
  const unit = type === "letter-spacing" ? "em" : styleRange(type) && "px";
  const number = unit === "em" ? /^-?\d+(\.\d+)?$/ : /^\d+(\.\d+)?$/;
  if (!unit || !number.test(text)) return text;
  return Number(text) === 0 ? "0" : `${text}${unit}`;
}

export function styleValueError(type: string, value: string): boolean {
  if (type === "letter-spacing") {
    if (value === "0") return false;
    const [, number] = /^(-?\d{1,4}(?:\.\d{1,4})?)em$/.exec(value) ?? [];
    return !number || Math.abs(Number(number)) > MAX_LETTER_SPACING_EM;
  }
  const range = styleRange(type);
  if (!range) return false;
  if (value === "0") return range.min > 0;
  const [, number, unit] = /^(\d{1,4}(?:\.\d{1,4})?)(px|rem)$/.exec(value) ?? [];
  if (!number) return true;
  const px = Number(number) * (unit === "rem" ? PX_IN_REM : 1);
  return px < range.min || px > range.max;
}
