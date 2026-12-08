import { onScopeDispose, watch } from "vue";
import { debounce } from "lodash-es";

/** One document's unsaved edits, with the versions they were made against, so that put back they save as they would have. */
export interface DraftSource<T = unknown> {
  /** Where the edits are kept, by store and document; none while the document loads or cannot be edited. */
  key: () => string | undefined;
  dirty: () => boolean;
  take: () => T;
  give(draft: T): void;
}

export interface KeptDraft {
  source: DraftSource;
  key: string;
  savedAt: Date;
  value: unknown;
}

const PREFIX = "VirtoCommerce.SiteBuilder.DesignerDraft";

function read(storage: Storage, key: string): { savedAt: Date; value: unknown } | undefined {
  try {
    const kept = JSON.parse(storage.getItem(key) ?? "null") as { savedAt?: unknown; value?: unknown } | null;
    const savedAt = typeof kept?.savedAt === "string" ? new Date(kept.savedAt) : undefined;
    return savedAt && !Number.isNaN(savedAt.getTime()) && kept && "value" in kept ? { savedAt, value: kept.value } : undefined;
  } catch {
    return undefined;
  }
}

function keep(storage: Storage, key: string, value: unknown) {
  try {
    storage.setItem(key, JSON.stringify({ savedAt: new Date().toISOString(), value }));
  } catch {
    // A full storage keeps the last draft it took.
  }
}

/**
 * Keeps the unsaved edits of the open documents in the tab's session storage, per user, so that a session that ends
 * (the shell signs out on a 401) does not take them: once the user is back, `found` returns them to offer.
 */
export function useSessionDraft(userId: () => string | undefined, sources: DraftSource[], storage: Storage = sessionStorage) {
  // A kept draft is offered before anything is written over it: until then nothing is kept under its key.
  const offered = new Set<string>();
  const asked = new Set<string>();
  let stopped = false;
  const keyOf = (source: DraftSource) => {
    const user = userId();
    const key = source.key();
    return user && key ? `${PREFIX}/${user}/${key}` : undefined;
  };

  function persist() {
    if (stopped) return;
    for (const source of sources) {
      const key = keyOf(source);
      if (!key || !offered.has(key)) continue;
      if (source.dirty()) keep(storage, key, source.take());
      else storage.removeItem(key);
    }
  }
  const persistSoon = debounce(persist, 300);
  watch(() => JSON.stringify(sources.map((source) => [keyOf(source), source.dirty() ? source.take() : null])), persistSoon);
  onScopeDispose(() => persistSoon.flush());

  /** The drafts kept for the documents now open, each returned once; a document with none is kept from now on. */
  function found(): KeptDraft[] {
    const drafts: KeptDraft[] = [];
    for (const source of sources) {
      const key = keyOf(source);
      if (!key || offered.has(key) || asked.has(key)) continue;
      const kept = read(storage, key);
      if (!kept) offered.add(key);
      else {
        asked.add(key);
        drafts.push({ source, key, ...kept });
      }
    }
    return drafts;
  }

  function restore(drafts: KeptDraft[]) {
    for (const draft of drafts) {
      offered.add(draft.key);
      draft.source.give(draft.value);
    }
    flush();
  }

  function discard(drafts: KeptDraft[]) {
    for (const draft of drafts) {
      offered.add(draft.key);
      storage.removeItem(draft.key);
    }
  }

  /** Written now, so that a save that fails, or ends the session, leaves what it sent kept. */
  function flush() {
    persistSoon.cancel();
    persist();
  }

  /** The open documents' edits are given up, so their drafts go too; one not offered yet is not theirs. */
  function drop() {
    persistSoon.cancel();
    for (const source of sources) {
      const key = keyOf(source);
      if (key && offered.has(key)) storage.removeItem(key);
    }
  }

  /** Nothing is kept any more, as the designer closes with its edits given up. */
  function stop() {
    drop();
    stopped = true;
  }

  return { found, restore, discard, flush, drop, stop };
}
