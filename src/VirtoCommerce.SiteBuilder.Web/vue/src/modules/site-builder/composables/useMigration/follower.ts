import { ref } from "vue";
import { ApiError } from "../../../designer/api";
import { isActive, type MigrationRun } from "../../migration";
import { notifyPagesChanged } from "../useSiteBuilderList";
import { readMigration } from "./api";

/** Slower than the blade: it only waits for the end of a run that no open blade follows. */
const FOLLOW_INTERVAL = 10_000;
const MAX_FOLLOW_INTERVAL = 60_000;

/** Counts the runs seen to start or finish, so that what is shown elsewhere is read again. */
export const migrationChanged = ref(0);

interface Followed {
  run?: MigrationRun | null;
  blades: number;
  banners: number;
  failures: number;
  timer?: ReturnType<typeof setTimeout>;
}

// One per store, kept while a blade or a page list's banner looks at it.
const stores = new Map<string, Followed>();

function schedule(entry: Followed, store: string) {
  clearTimeout(entry.timer);
  entry.timer = undefined;
  // An open blade polls by itself; with no banner, nothing shown waits for the end.
  if (entry.blades || !entry.banners || !isActive(entry.run)) return;
  entry.timer = setTimeout(() => void follow(entry, store), Math.min(FOLLOW_INTERVAL * 2 ** entry.failures, MAX_FOLLOW_INTERVAL));
}

async function follow(entry: Followed, store: string) {
  try {
    const status = await readMigration(store);
    entry.failures = 0;
    observe(entry, store, status.run);
  } catch (e) {
    if (stores.get(store) !== entry) return;
    // A refusal will be the answer again; anything else may pass, such as a restart of the platform.
    if (e instanceof ApiError && e.status < 500) entry.run = undefined;
    else entry.failures++;
    schedule(entry, store);
  }
}

function observe(entry: Followed, store: string, run: MigrationRun | null | undefined) {
  if (stores.get(store) !== entry) return;
  const before = entry.run;
  // A late answer from before the run ended.
  if (before && run && before.id === run.id && !isActive(before) && isActive(run)) return;
  entry.run = run;
  schedule(entry, store);
  if (!before || !run || (before.id === run.id && before.state === run.state)) return;
  migrationChanged.value++;
  // A run that ended between two reads is known only by the next one taking its place.
  const ended = [before.id !== run.id && isActive(before) ? before : undefined, isActive(run) ? undefined : run];
  if (ended.some((x) => x && x.action !== "Check")) notifyPagesChanged();
}

/**
 * Shares what is known of a store's run between its blade and its page lists' banners. Whoever sees a run start or
 * end first tells the rest once; while no blade is open, one slow follower per store waits for the end of a run.
 */
export function followMigration(store: string, by: "blade" | "banner") {
  const entry = stores.get(store) ?? { blades: 0, banners: 0, failures: 0 };
  stores.set(store, entry);
  const count = by === "blade" ? "blades" : "banners";
  entry[count]++;
  schedule(entry, store);
  let left = false;
  return {
    observe: (run: MigrationRun | null | undefined) => {
      if (!left) observe(entry, store, run);
    },
    leave() {
      if (left) return;
      left = true;
      entry[count]--;
      if (entry.blades || entry.banners) schedule(entry, store);
      else {
        clearTimeout(entry.timer);
        stores.delete(store);
      }
    },
  };
}
