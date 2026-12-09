import type { PageDocument } from "./types";
import { templateKeyOf } from "./templates";
import { byCodeUnit } from "./json";
import type { ThemeStatus } from "./themePublication";

// The storefront takes the draft's templates in place of all the published ones, so a draft has every template or none.

const templateKeysOf = (paths: string[] | undefined): string[] =>
  [...new Set((paths ?? []).map((x) => templateKeyOf(x)).filter((x): x is string => !!x))].sort(byCodeUnit);

export const draftedTemplateKeys = (status: ThemeStatus | undefined): string[] => templateKeysOf(status?.drafts);

export const deletedTemplateKeys = (status: ThemeStatus | undefined): string[] => templateKeysOf(status?.deletedDrafts);

export interface ThemeFileSource<T> {
  keys: () => Promise<string[]>;
  /** The draft, else the live file. */
  read: (key: string) => Promise<T | undefined>;
  live: (key: string) => Promise<T | undefined>;
}

/**
 * Live files change only with a publication, so those without a draft are read once per publication, and as live files:
 * the status does not show a draft saved after it was read. A file that cannot be read fails the whole read, unless
 * `skipUnreadable` leaves it out until a later read.
 */
export function savedThemeFilesReader<T>(
  draftedKeys: (status: ThemeStatus) => string[],
  kept: (file: T) => T,
  { withoutDraft = false, skipUnreadable = false } = {},
) {
  let live: { scope: string; keys?: string[]; docs: Map<string, T | undefined> } | undefined;
  const at = (scope: string, status: ThemeStatus) => `${scope}#${status.publication ?? ""}`;
  /** The files a read covers, whether or not each could be read: those listed, and those drafted. */
  const keysOf = (scope: string, status: ThemeStatus): string[] | undefined =>
    live?.scope === at(scope, status) && live.keys ? [...new Set([...live.keys, ...draftedKeys(status)])] : undefined;
  async function read(scope: string, status: ThemeStatus, source: ThemeFileSource<T>): Promise<Record<string, T> | undefined> {
    const drafted = draftedKeys(status);
    if (!drafted.length && !withoutDraft) return undefined;
    if (live?.scope !== at(scope, status)) live = { scope: at(scope, status), docs: new Map() };
    const cache = live;
    cache.keys ??= await source.keys();
    const keys = [...new Set([...cache.keys, ...drafted])];
    if (!keys.length) return undefined;
    const readKey = async (key: string) => {
      if (drafted.includes(key)) return source.read(key);
      if (!cache.docs.has(key)) cache.docs.set(key, await source.live(key));
      return cache.docs.get(key);
    };
    const docs = await Promise.all(keys.map((key) => (skipUnreadable ? readKey(key).catch(() => undefined) : readKey(key))));
    const files: Record<string, T> = {};
    keys.forEach((key, i) => {
      const doc = docs[i];
      if (doc) files[key] = kept(doc);
    });
    return files;
  }

  /** Files deleted since the folder was listed, such as a draft never published that was discarded: there is no live file to read. */
  const forget = (keys: string[]) => {
    if (live?.keys) live.keys = live.keys.filter((key) => !keys.includes(key));
  };
  return Object.assign(read, { forget, keysOf });
}

/** Every template, drafted or not: the switcher shows the name each one's settings hold, a deleted one's as published. */
export const savedTemplatesReader = () =>
  savedThemeFilesReader<PageDocument>(
    (status) => {
      const deleted = deletedTemplateKeys(status);
      return draftedTemplateKeys(status).filter((key) => !deleted.includes(key));
    },
    (doc) => ({ settings: doc.settings, content: doc.content }),
    { withoutDraft: true },
  );

/** The templates the theme's publication keeps: a deleted one is gone from the draft. */
export function withoutDeleted(templates: Record<string, PageDocument>, deleted: string[]): Record<string, PageDocument> {
  return deleted.some((key) => key in templates) ? Object.fromEntries(Object.entries(templates).filter(([key]) => !deleted.includes(key))) : templates;
}

export function draftTemplates(
  saved: Record<string, PageDocument> | undefined,
  open?: { key: string; document: PageDocument },
): Record<string, PageDocument> | undefined {
  if (!saved) return undefined;
  return open ? { ...saved, [open.key]: { settings: open.document.settings, content: open.document.content } } : saved;
}
