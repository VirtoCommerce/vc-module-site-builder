import { isRecord } from "./json";
import { PART_LABELS, THEME_FILES, THEME_PARTS } from "./history";

export interface ThemeStatus {
  publication?: number;
  drafts: string[];
  newDrafts: string[];
  /** Drafts that delete a template: the next publication removes it, and a Discard brings it back. */
  deletedDrafts?: string[];
  /** The version of each draft a publication would put live, for the server to refuse others. */
  draftVersions?: Record<string, string>;
}

const paths = (value: unknown) => (Array.isArray(value) ? value.filter((x): x is string => typeof x === "string") : []);

/** None unless every version is there to be sent: a part of them would leave drafts out of the server's check. */
const versions = (value: unknown) =>
  isRecord(value) && Object.values(value).every((x) => typeof x === "string") ? (value as Record<string, string>) : undefined;

export function parseThemeStatus(body: unknown): ThemeStatus {
  const value = (body ?? {}) as { publication?: unknown; drafts?: unknown; newDrafts?: unknown; deletedDrafts?: unknown; draftVersions?: unknown };
  const draftVersions = versions(value.draftVersions);
  return {
    publication: typeof value.publication === "number" ? value.publication : undefined,
    drafts: paths(value.drafts),
    newDrafts: paths(value.newDrafts),
    deletedDrafts: paths(value.deletedDrafts),
    ...(draftVersions && { draftVersions }),
  };
}

export const hasThemeDraft = (status: ThemeStatus | undefined, theme: string, path: string) =>
  !!status?.drafts.some((x) => `${theme}/${x}` === path);

/** A draft with no published file: the draft is the file's only copy. */
export const isNewThemeDraft = (status: ThemeStatus | undefined, theme: string, path: string) =>
  !!status?.newDrafts.some((x) => `${theme}/${x}` === path);

export function templateStatus(status: ThemeStatus | undefined, theme: string, path: string): { published: boolean; hasChanges: boolean } {
  if (!status) return { published: true, hasChanges: false };
  // before the theme's first publication the storefront shows its live files, so a file that has one is published
  return { published: !isNewThemeDraft(status, theme, path), hasChanges: hasThemeDraft(status, theme, path) };
}

export function publishThemeUrl(storeId: string, catalogHash?: string) {
  const query = new URLSearchParams({ storeId });
  if (catalogHash) query.set("catalogHash", catalogHash);
  return `/api/site-builder/theme/publish?${query}`;
}

export function publishActions(open: { template: boolean; shared: boolean; mayPublish: boolean }): { page: boolean; theme: boolean } {
  return { page: !open.shared && !open.template && open.mayPublish, theme: !open.shared && open.mayPublish };
}

export function themePublishButton(input: { status?: ThemeStatus; unsaved: boolean; busy: boolean }): {
  label: { key: string; count?: number };
  disabled: boolean;
} {
  const count = input.status?.drafts.length ?? 0;
  return {
    label: count ? { key: "SITE_BUILDER.DESIGNER.PUBLISH_THEME_COUNT", count } : { key: "SITE_BUILDER.DESIGNER.PUBLISH_THEME" },
    disabled: !count || input.unsaved || input.busy,
  };
}

export function themeErrors(status: number, body: string): string[] {
  if (status !== 400) return [];
  try {
    const value = JSON.parse(body) as { error?: unknown; errors?: unknown };
    const errors = Array.isArray(value.errors) ? value.errors.filter((x): x is string => typeof x === "string" && !!x) : [];
    if (errors.length) return errors;
    return typeof value.error === "string" && value.error ? [value.error] : [];
  } catch {
    return [];
  }
}

/** A translation key and its values. */
export interface ThemePublishLine {
  key: string;
  params?: Record<string, string | number>;
}

/** What a theme publication puts live. */
export interface ThemePublishChanges {
  /** The design the store comes to show, when the choice of it changes. */
  design?: ThemePublishLine;
  /** The own designs changed and deleted, as the owner calls them. */
  changed: string[];
  deleted: string[];
  /** Each part of the look, and the templates and other files by their count. */
  parts: ThemePublishLine[];
}

const DESIGN_CHOICE_FILE = "design/choice.json";
/** A file of an own design's folder, by the design's name: its title, its sources or its build. */
const DESIGN_FILE = /^design\/(sb-[a-z0-9]+(?:-[a-z0-9]+)*)\/(?:meta|sources|build)\.json$/;

/**
 * What the theme's drafts put live, for the confirmation of a publication.
 * @param design The design the drafts show, by the name the designer gives it, none: the storefront's default; and the own designs as read,
 * deleted ones too: one not among them goes by its folder's name.
 */
export function themePublishChanges(
  status: ThemeStatus | undefined,
  design: { shown?: string; own?: (name: string) => { label: string; deleted: boolean } | undefined },
): ThemePublishChanges {
  const drafts = new Set(status?.drafts ?? []);
  const changes: ThemePublishChanges = { changed: [], deleted: [], parts: [] };
  if (drafts.delete(DESIGN_CHOICE_FILE)) {
    changes.design = design.shown
      ? { key: "SITE_BUILDER.DESIGNER.PUBLISH_CONFIRM.DESIGN", params: { name: design.shown } }
      : { key: "SITE_BUILDER.DESIGNER.PUBLISH_CONFIRM.DESIGN_DEFAULT" };
  }
  const names = new Set<string>();
  for (const file of [...drafts]) {
    const name = DESIGN_FILE.exec(file)?.[1];
    if (!name) continue;
    drafts.delete(file);
    names.add(name);
  }
  for (const name of names) {
    const own = design.own?.(name);
    (own?.deleted ? changes.deleted : changes.changed).push(own?.label ?? name);
  }
  for (const part of THEME_PARTS) {
    // the parts' paths are the theme's, as "<theme>/config/palette.json"; the drafts' are in it
    if (drafts.delete(THEME_FILES[part]("").slice(1))) changes.parts.push({ key: PART_LABELS[part] });
  }
  const templates = [...drafts].filter((x) => x.startsWith("templates/"));
  templates.forEach((x) => drafts.delete(x));
  if (templates.length) changes.parts.push({ key: "SITE_BUILDER.DESIGNER.PUBLISH_CONFIRM.TEMPLATES", params: { count: templates.length } });
  if (drafts.size) changes.parts.push({ key: "SITE_BUILDER.DESIGNER.PUBLISH_CONFIRM.OTHER", params: { count: drafts.size } });
  return changes;
}
