export const isRecord = (value: unknown): value is Record<string, unknown> => !!value && typeof value === "object" && !Array.isArray(value);

export const isText = (value: unknown): value is string => typeof value === "string" && !!value.trim();

/** The order a bare sort() gives: ids and file keys keep it, whatever the browser's locale. */
export const byCodeUnit = (a: string, b: string) => Number(a > b) - Number(a < b);

export const isTextList = (value: unknown): value is string[] => Array.isArray(value) && value.every((x) => typeof x === "string");

/** A file's JSON, or undefined for a missing or malformed file. */
export function parseJson(content: string | undefined): unknown {
  try {
    return content === undefined ? undefined : JSON.parse(content);
  } catch {
    return undefined;
  }
}

/** structuredClone refuses reactive proxies. */
export const clone = <T>(value: T): T => (value === undefined ? value : (JSON.parse(JSON.stringify(value)) as T));

export const same = (a: unknown, b: unknown) => JSON.stringify(a) === JSON.stringify(b);

/** Both sides' changes over `base`, key by key: a key added, changed or removed in `mine` is as there, every other one as in `theirs`. */
export function mergeKeys<T>(base: Record<string, T> = {}, mine: Record<string, T> = {}, theirs: Record<string, T> = {}): Record<string, T> {
  const edited = (key: string) => !same(mine[key], base[key]);
  const kept = Object.keys(theirs).filter((key) => !edited(key) || key in mine);
  const added = Object.keys(mine).filter((key) => !(key in theirs) && edited(key));
  return Object.fromEntries([...kept, ...added].map((key) => [key, edited(key) ? mine[key] : theirs[key]]));
}

/** VcTextarea's default maxlength is short: a rules file, a copied section or a markdown text is often longer. */
export const LONG_TEXT_MAX_LENGTH = "1000000";
