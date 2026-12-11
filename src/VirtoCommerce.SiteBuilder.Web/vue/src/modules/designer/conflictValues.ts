import { isRecord } from "./json";
import { humanize } from "./schema";
import type { Field, Item } from "./types";

/** One value a section, a block in it or a page setting has on each side of a refused save, as the dialog shows it. */
export interface ValueChange {
  label: string;
  mine: string;
  theirs: string;
  /** Colors drawn beside the values: a palette color on each side that has one. */
  swatches?: { mine?: string; theirs?: string };
}

/** The words a shown value is made of where it is not text itself. */
export interface ValueWords {
  empty: string;
  on: string;
  off: string;
  items: (count: number) => string;
  visibility: string;
  hidden: string;
  shown: string;
  /** A block one side has and the other does not. */
  absent: string;
  present: string;
}

export interface ItemSchemas {
  fields: (item: Item, kind: "section" | "block") => Field[];
  title: (item: Item) => string;
}

const MAX_TEXT = 80;
// Kept by the item itself, not by a field: blocks are compared one by one, `hidden` as the visibility.
const NOT_FIELDS = new Set(["id", "type", "blocks", "hidden", "__group"]);
const ENTITIES: Record<string, string> = { amp: "&", lt: "<", gt: ">", quot: '"', "#39": "'", nbsp: " " };

const clip = (text: string) => (text.length > MAX_TEXT ? `${text.slice(0, MAX_TEXT - 1).trimEnd()}…` : text);

/** Text without its markup: what the storefront shows of it. */
export function plainText(text: string): string {
  return text
    .replace(/<[^>]*>/g, " ")
    .replace(/&(amp|lt|gt|quot|#39|nbsp);/g, (_, name: string) => ENTITIES[name])
    // Markdown marks only: emphasis and code around words, a heading's or a quote's mark at the start of a line.
    .replace(/\*\*|__|`/g, "")
    .replace(/(^|\n)\s*(#{1,6}|>)\s+/g, "$1")
    .replace(/\s+/g, " ")
    .trim();
}

const isEmpty = (value: unknown) => value === undefined || value === null || value === "" || (Array.isArray(value) && !value.length);

const same = (a: unknown, b: unknown) => (isEmpty(a) && isEmpty(b)) || JSON.stringify(a) === JSON.stringify(b);

function textOf(value: Record<string, unknown>): string | undefined {
  const strings = Object.values(value).filter((x): x is string => typeof x === "string" && !!x.trim());
  if (typeof value.markdown === "string" || typeof value.html === "string") return (value.markdown as string) || (value.html as string) || "";
  // Translations: every value is a language's text.
  if (strings.length && strings.length === Object.keys(value).length) return strings[0];
  for (const key of ["title", "name", "label", "text"]) if (typeof value[key] === "string") return value[key] as string;
  return strings.length ? strings.join(", ") : undefined;
}

/** A value as the dialog shows it: text without markup, cut short; an option by its label. */
export function shownValue(value: unknown, field: Field | undefined, words: ValueWords): string {
  if (isEmpty(value)) return words.empty;
  const option = field?.options?.find((x) => same(x.value, value));
  if (option) return clip(option.label);
  if (typeof value === "boolean") return value ? words.on : words.off;
  if (typeof value === "number") return String(value);
  if (typeof value === "string") return clip(plainText(value)) || words.empty;
  if (Array.isArray(value)) {
    return value.every((x) => typeof x === "string") ? clip(plainText(value.join(", "))) : words.items(value.length);
  }
  if (isRecord(value)) {
    const text = textOf(value);
    return text === undefined ? words.items(Object.keys(value).length) : clip(plainText(text)) || words.empty;
  }
  return clip(String(value));
}

function fieldChanges(mine: Item, theirs: Item, fields: Field[], words: ValueWords, prefix: string): ValueChange[] {
  const byId = new Map(fields.filter((x) => x.id).map((x) => [x.id!, x]));
  const keys = [...byId.keys(), ...[...Object.keys(theirs), ...Object.keys(mine)].filter((x) => !NOT_FIELDS.has(x) && !byId.has(x))];
  const changes: ValueChange[] = [];
  for (const key of new Set(keys)) {
    if (same(mine[key], theirs[key])) continue;
    const field = byId.get(key);
    changes.push({ label: prefix + (field?.label || field?.title || humanize(key)), mine: shownValue(mine[key], field, words), theirs: shownValue(theirs[key], field, words) });
  }
  if (!!mine.hidden !== !!theirs.hidden) {
    const shown = (item: Item) => (item.hidden ? words.hidden : words.shown);
    changes.push({ label: prefix + words.visibility, mine: shown(mine), theirs: shown(theirs) });
  }
  return changes;
}

/**
 * What differs between my version of a section and theirs: its settings, its visibility and its blocks, each block named by its title.
 * A section only one side has tells nothing here: the row already says it was added or removed.
 */
export function sectionChanges(mine: Item | undefined, theirs: Item | undefined, schemas: ItemSchemas, words: ValueWords): ValueChange[] {
  if (!mine || !theirs) return [];
  const changes = fieldChanges(mine, theirs, schemas.fields(theirs, "section"), words, "");
  const mineBlocks = new Map((mine.blocks ?? []).map((x) => [x.id, x]));
  const theirBlocks = new Map((theirs.blocks ?? []).map((x) => [x.id, x]));
  for (const id of new Set([...theirBlocks.keys(), ...mineBlocks.keys()])) {
    const a = mineBlocks.get(id);
    const b = theirBlocks.get(id);
    if (a && b) changes.push(...fieldChanges(a, b, schemas.fields(b, "block"), words, `${schemas.title(b)} › `));
    else changes.push({ label: schemas.title((a ?? b)!), mine: a ? words.present : words.absent, theirs: b ? words.present : words.absent });
  }
  return changes;
}

/** A page setting on each side, or nothing when both show the same. */
export function settingChange(label: string, mine: unknown, theirs: unknown, words: ValueWords): ValueChange[] {
  return same(mine, theirs) ? [] : [{ label, mine: shownValue(mine, undefined, words), theirs: shownValue(theirs, undefined, words) }];
}

/** How a property of a theme file without sections is shown: a palette color, a brand image, a page type's template rules or a style. */
export type PropertyKind = "color" | "image" | "rules" | "style";

/** A property of such a file by the id the merge gives it: a key of an object of plain values is the object's name, '/' and the key. */
export function propertyValue(file: Record<string, unknown> | undefined, id: string): unknown {
  const slash = id.indexOf("/");
  if (slash < 0) return file?.[id];
  const map = file?.[id.slice(0, slash)];
  return isRecord(map) ? map[id.slice(slash + 1)] : undefined;
}

const COLOR = /^(#[0-9a-f]{3,8}|(rgb|hsl)a?\([^)]*\))$/i;
const colorOf = (value: unknown) => (typeof value === "string" && COLOR.test(value.trim()) ? value.trim() : undefined);

// An image by its file name: the rest of the URL is the same for every asset.
const fileName = (value: unknown) => (typeof value === "string" ? decodeURIComponent(value.split(/[?#]/)[0].split("/").pop() ?? "") : value);

/** A page type's rules by the templates they pick, in their order; a rule switched off is left out. */
function templatesOf(value: unknown, templateName: (key: string) => string): unknown {
  if (!Array.isArray(value)) return value;
  return value.filter((x) => isRecord(x) && !x.disabled && typeof x.template === "string").map((x) => templateName((x as { template: string }).template));
}

/** A property of a theme file without sections on each side, or nothing when both are the same. */
export function propertyChange(label: string, kind: PropertyKind, mine: unknown, theirs: unknown, words: ValueWords, templateName: (key: string) => string = (x) => x): ValueChange[] {
  if (same(mine, theirs)) return [];
  const shown = (value: unknown) => {
    if (kind === "image") return shownValue(fileName(value), undefined, words);
    if (kind === "rules") {
      const templates = templatesOf(value, templateName);
      return Array.isArray(templates) && !templates.length ? words.empty : shownValue(templates, undefined, words);
    }
    // the fonts by their families
    if (kind === "style" && Array.isArray(value)) return shownValue(value.map((x) => (isRecord(x) && typeof x.family === "string" ? x.family : x)), undefined, words);
    return shownValue(value, undefined, words);
  };
  const change: ValueChange = { label, mine: shown(mine), theirs: shown(theirs) };
  if (kind === "color") change.swatches = { mine: colorOf(mine), theirs: colorOf(theirs) };
  return [change];
}
