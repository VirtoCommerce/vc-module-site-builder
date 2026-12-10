import type { MergeSide } from "./designerSave";
import { isRecord } from "./json";

/** One part changed since the version both sides started from, as the server's merge tells it. */
export interface MergeChange {
  /** "section:hero1", "setting:seoInfo", "property:primary", "order" or "document". */
  key: string;
  kind: "section" | "setting" | "order" | "property" | "document";
  id?: string;
  type?: string;
  mine?: "added" | "changed" | "removed" | "moved";
  theirs?: "added" | "changed" | "removed" | "moved";
  conflict: boolean;
}

/** The page (its group id) or a theme file (its path), as stored now. */
export interface ConflictObject {
  id: string;
  eTag: string;
  content?: string;
  /** Absent when the save sent no base content to compare with. */
  changes?: MergeChange[];
}

export interface SaveConflict {
  error?: string;
  page?: ConflictObject;
  themeFiles: ConflictObject[];
}

/** A Save refused because someone else saved the page or a theme file since it was read. */
export class SaveConflictError extends Error {
  constructor(readonly conflict: SaveConflict) {
    super(conflict.error || "Saved by someone else meanwhile.");
  }
}

const text = (x: unknown) => (typeof x === "string" ? x : undefined);
const ACTIONS = new Set(["added", "changed", "removed", "moved"]);
const KINDS = new Set(["section", "setting", "order", "property", "document"]);

function parseChange(raw: unknown): MergeChange | undefined {
  if (!isRecord(raw) || !text(raw.key) || !KINDS.has(raw.kind as string)) return undefined;
  const action = (x: unknown) => (ACTIONS.has(x as string) ? (x as MergeChange["mine"]) : undefined);
  return {
    key: raw.key as string,
    kind: raw.kind as MergeChange["kind"],
    ...(text(raw.id) ? { id: raw.id as string } : {}),
    ...(text(raw.type) ? { type: raw.type as string } : {}),
    ...(action(raw.mine) ? { mine: action(raw.mine) } : {}),
    ...(action(raw.theirs) ? { theirs: action(raw.theirs) } : {}),
    conflict: raw.conflict === true,
  };
}

function parseObject(raw: unknown): ConflictObject | undefined {
  if (!isRecord(raw) || !text(raw.id) || typeof raw.eTag !== "string") return undefined;
  return {
    id: raw.id as string,
    eTag: raw.eTag,
    ...(text(raw.content) !== undefined ? { content: raw.content as string } : {}),
    ...(Array.isArray(raw.changes) ? { changes: raw.changes.map(parseChange).filter((x): x is MergeChange => !!x) } : {}),
  };
}

/** The body of a 412 from designer/save; `undefined` for one that tells only an error. */
export function parseSaveConflict(body: string): SaveConflict | undefined {
  let raw: unknown;
  try {
    raw = JSON.parse(body);
  } catch {
    return undefined;
  }
  if (!isRecord(raw)) return undefined;
  const page = parseObject(raw.page);
  const themeFiles = Array.isArray(raw.themeFiles) ? raw.themeFiles.map(parseObject).filter((x): x is ConflictObject => !!x) : [];
  if (!page && !themeFiles.length) return undefined;
  return { ...(text(raw.error) ? { error: raw.error as string } : {}), ...(page ? { page } : {}), themeFiles };
}

/** The page is merged by the server only when every stale object sent the base it started from. */
export const canMerge = (conflict: SaveConflict) => [conflict.page, ...conflict.themeFiles].every((x) => !x || !!x.changes);

/** One row of the dialog: a part of the page or of a theme file, with what each side did, and whether a side has to be picked. */
export interface ConflictRow {
  /** `page` or the path of the theme file. */
  object: string;
  change: MergeChange;
}

export function conflictRows(conflict: SaveConflict): { conflicts: ConflictRow[]; mine: ConflictRow[]; theirs: ConflictRow[] } {
  const rows = [
    ...(conflict.page?.changes ?? []).map((change) => ({ object: "page", change })),
    ...conflict.themeFiles.flatMap((file) => (file.changes ?? []).map((change) => ({ object: file.id, change }))),
  ];
  return {
    conflicts: rows.filter((x) => x.change.conflict),
    mine: rows.filter((x) => !x.change.conflict && !!x.change.mine),
    theirs: rows.filter((x) => !x.change.conflict && !x.change.mine && !!x.change.theirs),
  };
}

/** The picks of the dialog, by row, as each object's resolutions for the merge save. */
export type ConflictPicks = Record<string, MergeSide>;

export const pickKey = (row: ConflictRow) => `${row.object}\n${row.change.key}`;

export function resolutionsOf(picks: ConflictPicks, object: string): Record<string, MergeSide> | undefined {
  const prefix = `${object}\n`;
  const entries = Object.entries(picks)
    .filter(([key]) => key.startsWith(prefix))
    .map(([key, side]) => [key.slice(prefix.length), side] as const);
  return entries.length ? Object.fromEntries(entries) : undefined;
}

export const allPicked = (conflict: SaveConflict, picks: ConflictPicks) => conflictRows(conflict).conflicts.every((row) => !!picks[pickKey(row)]);

/** Nothing was changed by both sides, so a merge needs no picks and is saved without asking. */
export const mergesItself = (conflict: SaveConflict) => canMerge(conflict) && !conflictRows(conflict).conflicts.length;

export interface RowLabels {
  partLabel: (row: ConflictRow) => string;
  objectLabel: (object: string) => string;
}

/** A row names its object too, unless all rows are the page's. */
export function rowName(conflict: SaveConflict, row: ConflictRow, { partLabel, objectLabel }: RowLabels): string {
  const part = partLabel(row);
  return row.object === "page" && conflict.themeFiles.every((x) => !x.changes?.length) ? part : `${objectLabel(row.object)}: ${part}`;
}

/** The versions the conflict told, as stored now: a Save over them or a merge at them sends these. */
export function conflictVersions(conflict: SaveConflict): { page?: string; themeFiles: Record<string, string> } {
  return {
    ...(conflict.page ? { page: conflict.page.eTag } : {}),
    themeFiles: Object.fromEntries(conflict.themeFiles.map((x) => [x.id, x.eTag])),
  };
}
