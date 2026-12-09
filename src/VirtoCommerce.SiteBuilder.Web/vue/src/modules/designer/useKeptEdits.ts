import { onScopeDispose, watch } from "vue";
import { debounce } from "lodash-es";

/**
 * One document's unsaved edits and the versions they were made against: restored, they save against those versions, as they
 * would have before the session ended.
 */
export interface EditsSource<T = unknown> {
  /** Where the edits are kept, by store and document; none while the document loads, cannot be edited, or is not this designer's. */
  key: () => string | undefined;
  dirty: () => boolean;
  take: () => T;
  give(edits: T): void;
}

export interface KeptEdits {
  source: EditsSource;
  key: string;
  savedAt: Date;
  value: unknown;
}

const PREFIX = "vc-page-designer-unsaved-edits";
// The shape of a kept value: one kept in another format is not offered.
const FORMAT = 1;

function read(storage: Storage, key: string): { savedAt: Date; value: unknown } | undefined {
  try {
    const kept = JSON.parse(storage.getItem(key) ?? "null") as { format?: unknown; savedAt?: unknown; value?: unknown } | null;
    if (!kept || kept.format !== FORMAT || !("value" in kept) || typeof kept.savedAt !== "string") return undefined;
    const savedAt = new Date(kept.savedAt);
    return Number.isNaN(savedAt.getTime()) ? undefined : { savedAt, value: kept.value };
  } catch {
    return undefined;
  }
}

function keep(storage: Storage, key: string, value: unknown) {
  try {
    storage.setItem(key, JSON.stringify({ format: FORMAT, savedAt: new Date().toISOString(), value }));
  } catch {
    // A full storage keeps the last edits it took.
  }
}

/**
 * Keeps the unsaved edits of the open documents in the tab's session storage, per user, so that a session that ends
 * (the shell signs out on a 401) does not take them: once the user is back, `found` returns them to offer.
 */
export function useKeptEdits(userId: () => string | undefined, sources: EditsSource[], storage: Storage = sessionStorage) {
  // Kept edits are offered before anything is written over them: until then nothing is kept under their key.
  const offered = new Set<string>();
  const asked = new Set<string>();
  let givenUp = false;
  const userPrefix = () => {
    const user = userId();
    return user ? `${PREFIX}/${user}/` : undefined;
  };
  const keyOf = (source: EditsSource) => {
    const prefix = userPrefix();
    const key = source.key();
    return prefix && key ? prefix + key : undefined;
  };

  // A document that loads after the kept edits were looked for, with none kept, is kept from its first edit.
  function keptFromNow(key: string) {
    if (offered.has(key)) return true;
    if (asked.has(key) || read(storage, key)) return false;
    offered.add(key);
    return true;
  }

  function persist() {
    for (const source of sources) {
      const key = keyOf(source);
      if (!key || !keptFromNow(key)) continue;
      if (source.dirty()) keep(storage, key, source.take());
      else storage.removeItem(key);
    }
  }
  const persistSoon = debounce(persist, 300);
  watch(
    () => JSON.stringify(sources.map((source) => [keyOf(source), source.dirty() ? source.take() : null])),
    () => {
      givenUp = false;
      persistSoon();
    },
  );
  onScopeDispose(() => (givenUp ? drop() : persistSoon.flush()));

  // The tab is this user's now: another user's unsaved edits do not stay in it.
  function forgetOtherUsers() {
    const mine = userPrefix();
    if (!mine) return;
    const others: string[] = [];
    for (let i = 0; i < storage.length; i++) {
      const key = storage.key(i);
      if (key?.startsWith(`${PREFIX}/`) && !key.startsWith(mine)) others.push(key);
    }
    others.forEach((key) => storage.removeItem(key));
  }

  /** The edits kept for the documents now open, each returned once; a document with none is kept from now on. */
  function found(): KeptEdits[] {
    forgetOtherUsers();
    const kept: KeptEdits[] = [];
    for (const source of sources) {
      const key = keyOf(source);
      if (!key || offered.has(key) || asked.has(key)) continue;
      const edits = read(storage, key);
      if (edits) {
        asked.add(key);
        kept.push({ source, key, ...edits });
      } else offered.add(key);
    }
    return kept;
  }

  function restore(kept: KeptEdits[]) {
    for (const edits of kept) {
      offered.add(edits.key);
      try {
        edits.source.give(edits.value);
      } catch {
        storage.removeItem(edits.key);
      }
    }
    flush();
  }

  function discard(kept: KeptEdits[]) {
    for (const edits of kept) {
      offered.add(edits.key);
      storage.removeItem(edits.key);
    }
  }

  /** The choice is put off: the kept edits stay as they are, and are offered again when their document opens again. */
  function postpone(kept: KeptEdits[]) {
    for (const edits of kept) asked.delete(edits.key);
  }

  /** Written now, so that a save that fails, or ends the session, leaves what it sent kept. */
  function flush() {
    persistSoon.cancel();
    persist();
  }

  /** The keys of the open documents' kept edits, only those already offered. */
  function held(): string[] {
    return sources.map(keyOf).filter((key): key is string => !!key && offered.has(key));
  }

  /** The edits are given up, so they are not kept any more: by default those of the documents open now. */
  function drop(keys = held()) {
    persistSoon.cancel();
    keys.forEach((key) => storage.removeItem(key));
  }

  /**
   * The edits are given up as the designer closes: their kept copies go when it does. An edit made first keeps them again, as another blade
   * may refuse the close and leave the designer open.
   */
  function giveUp() {
    persistSoon.cancel();
    givenUp = true;
  }

  return { found, restore, discard, postpone, flush, held, drop, giveUp };
}
