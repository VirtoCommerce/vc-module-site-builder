import { isRecord, isText } from "./json";

export interface StyleToken {
  type: string;
  /** basic: a field of the designer; advanced: for agents. */
  level: string;
}

/** The style tokens the storefront takes, as it announces them. */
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
export const FONT_FILE_TYPES = [".woff2", ".woff", ".ttf", ".otf"];
export const FONT_WEIGHTS = [100, 200, 300, 400, 500, 600, 700, 800, 900];
export const FONT_FAMILY = /^[A-Za-z0-9][A-Za-z0-9 ]{0,63}$/;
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

export const readStyleTokens = (value: unknown): StyleTokens =>
  isRecord(value) ? (Object.fromEntries(Object.entries(value).filter(([, x]) => isRecord(x) && isText(x.type) && isText(x.level))) as unknown as StyleTokens) : {};

export const basicTokens = (tokens: StyleTokens): string[] => Object.keys(tokens).filter((token) => tokens[token].level === "basic");

const isFont = (x: unknown): x is ThemeFont => isRecord(x) && isText(x.family) && (x.source !== "file" || (Array.isArray(x.files) && x.files.every(isRecord)));

/** What an agent or a person set is kept whole, also what the designer has no field for. */
export function readStyles(file: unknown): ThemeStyles {
  if (!isRecord(file)) return {};
  const { fonts, tokens, ...rest } = file;
  return {
    ...rest,
    ...(Array.isArray(fonts) ? { fonts: fonts.filter(isFont) } : {}),
    ...(isRecord(tokens) ? { tokens: Object.fromEntries(Object.entries(tokens).filter(([, value]) => isText(value))) as Record<string, string> } : {}),
  };
}

export const stylesFile = ({ fonts, tokens, ...rest }: ThemeStyles): ThemeStyles => ({
  ...(fonts?.length ? { fonts } : {}),
  ...(tokens && Object.keys(tokens).length ? { tokens } : {}),
  ...rest,
});

export const otherTokenCount = (styles: ThemeStyles, tokens: StyleTokens): number =>
  Object.keys(styles.tokens ?? {}).filter((token) => tokens[token] && tokens[token].level !== "basic").length;

export function setStyleToken(styles: ThemeStyles, token: string, value: string | null): ThemeStyles {
  const { [token]: _old, ...tokens } = styles.tokens ?? {};
  return { ...styles, tokens: value ? { ...styles.tokens, [token]: value } : tokens };
}

export function setShadow({ shadow: _old, ...styles }: ThemeStyles, shadow: string | null): ThemeStyles {
  return shadow ? { ...styles, shadow } : styles;
}

export function addFont(styles: ThemeStyles, font: ThemeFont): ThemeStyles {
  const fonts = styles.fonts ?? [];
  const at = fonts.findIndex((x) => x.family === font.family);
  if (at < 0) return fonts.length < MAX_FONTS ? { ...styles, fonts: [...fonts, font] } : styles;
  const old = fonts[at];
  const added = old.source === "file" && font.source === "file" ? { ...old, files: [...old.files, ...font.files] } : font;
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

export function normalizeStyleValue(type: string, value: string): string {
  const text = value.trim();
  if (!styleRange(type) || !/^\d+(\.\d+)?$/.test(text)) return text;
  return Number(text) === 0 ? "0" : `${text}px`;
}

export function styleValueError(type: string, value: string): boolean {
  const range = styleRange(type);
  if (!range) return false;
  if (value === "0") return range.min > 0;
  const [, number, unit] = /^(\d{1,4}(?:\.\d{1,4})?)(px|rem)$/.exec(value) ?? [];
  if (!number) return true;
  const px = Number(number) * (unit === "rem" ? PX_IN_REM : 1);
  return px < range.min || px > range.max;
}
