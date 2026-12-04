import { computed, onScopeDispose, readonly, ref, toValue, watch, type MaybeRefOrGetter } from "vue";
import { useI18n } from "vue-i18n";
import { usePopup } from "@vc-shell/framework";
import { ApiError } from "../../../designer/api";
import { reasonOf } from "../../../widgets/siteGit";
import { allowedActions, isActive, type MigrationAction, type MigrationRun, type MigrationStatus } from "../../migration";
import { notifyPagesChanged } from "../useSiteBuilderList";
import { checkRollback, readMigration, startMigration, startRollback } from "./api";

const POLL_INTERVAL = 2_000;
const MAX_POLL_INTERVAL = 30_000;

interface Notice {
  variant: "info" | "warning" | "danger";
  text: string;
  /** Set when the action may have started although its answer was lost: a run other than this one withdraws the notice. */
  lastRun?: { id?: string };
}

/** Counts the runs seen to start or finish, so that what is shown elsewhere is read again. */
export const migrationChanged = ref(0);
let announced: string | undefined;

/** Tells the rest of the module once that a run started or finished, whether its blade or a page list saw it first. */
export function announceRun(run: MigrationRun) {
  const key = `${run.id}/${run.state}`;
  if (key === announced) return;
  announced = key;
  migrationChanged.value++;
  if (run.action !== "Check" && !isActive(run)) notifyPagesChanged();
}

/** The state of a store's migration as the server keeps it, polled while a run is active, and the actions on it. */
export function useMigration(storeId: MaybeRefOrGetter<string | undefined>) {
  const { t } = useI18n({ useScope: "global" });
  const { showConfirmation } = usePopup();

  const status = ref<MigrationStatus>();
  const loading = ref(false);
  const loadError = ref<string>();
  const connectionLost = ref(false);
  const acting = ref(false);
  const notice = ref<Notice>();

  let timer: ReturnType<typeof setTimeout> | undefined;
  let failures = 0;
  // An answer that is not to the latest read, or that belongs to a store left meanwhile, is dropped.
  let latestRead = 0;
  let session = 0;

  const run = computed(() => status.value?.run ?? undefined);
  const actions = computed(() => {
    const allowed = allowedActions(status.value);
    const free = !acting.value && !loading.value;
    return { Check: free && allowed.Check, Move: free && allowed.Move, Rollback: free && allowed.Rollback };
  });

  function poll() {
    clearTimeout(timer);
    timer = setTimeout(read, Math.min(POLL_INTERVAL * 2 ** failures, MAX_POLL_INTERVAL));
  }

  function show(next: MigrationStatus) {
    const before = status.value;
    status.value = next;
    if (notice.value?.lastRun && next.run?.id !== notice.value.lastRun.id) notice.value = undefined;
    if (before && next.run && (before.run?.id !== next.run.id || before.run.state !== next.run.state)) announceRun(next.run);
    if (isActive(next.run)) poll();
  }

  async function read() {
    clearTimeout(timer);
    const id = ++latestRead;
    const store = toValue(storeId);
    if (!store) {
      loading.value = false;
      return;
    }
    try {
      const next = await readMigration(store);
      if (id !== latestRead) return;
      failures = 0;
      connectionLost.value = false;
      loadError.value = undefined;
      show(next);
    } catch (e) {
      if (id !== latestRead) return;
      const forbidden = e instanceof ApiError && e.status === 403;
      // A refusal, such as of a store deleted meanwhile, is not a lost connection: it will be the answer again.
      const refused = e instanceof ApiError && e.status < 500;
      if (status.value && !refused) {
        connectionLost.value = true;
        failures++;
        poll();
      } else {
        status.value = undefined;
        connectionLost.value = false;
        loadError.value = errorText(e) ?? t(forbidden ? "PERMISSION_MESSAGES.ACCESS_RESTRICTED" : "SITE_BUILDER.MIGRATION.LOAD_FAILED");
      }
    }
    loading.value = false;
  }

  async function load() {
    loading.value = true;
    await read();
  }

  const errorText = (e: unknown) => (e instanceof ApiError ? reasonOf(e.body) : undefined);

  function statusText(e: unknown) {
    if (!(e instanceof ApiError)) return undefined;
    return e.status === 403 ? t("PERMISSION_MESSAGES.ACCESS_RESTRICTED") : String(e.status);
  }

  function notStarted(e: unknown): Notice {
    const refused = e instanceof ApiError && e.status < 500;
    if (refused && e.status === 409) return { variant: "warning", text: t("SITE_BUILDER.MIGRATION.OTHER_RUN") };
    const error = errorText(e) ?? statusText(e);
    return {
      variant: "danger",
      text: error ? t("SITE_BUILDER.MIGRATION.NOT_STARTED", { error }) : t("SITE_BUILDER.MIGRATION.NO_CONNECTION"),
      lastRun: refused ? undefined : { id: run.value?.id },
    };
  }

  async function act(action: MigrationAction, start: (store: string) => Promise<MigrationRun>, confirmation?: (store: string) => Promise<string | undefined>) {
    const store = toValue(storeId);
    if (!store || !actions.value[action]) return;
    const started = session;
    const left = () => started !== session;
    acting.value = true;
    notice.value = undefined;
    try {
      if (confirmation) {
        const message = await confirmation(store);
        if (left() || !message || !(await showConfirmation(message)) || left()) return;
      }
      const next = await start(store);
      if (left() || !status.value) return;
      latestRead++;
      failures = 0;
      connectionLost.value = false;
      show({ ...status.value, run: next });
    } catch (e) {
      if (left()) return;
      notice.value = notStarted(e);
      void read();
    } finally {
      if (!left()) acting.value = false;
    }
  }

  const check = () => act("Check", (store) => startMigration(store, true));

  const move = () =>
    act(
      "Move",
      (store) => startMigration(store, false),
      async () => t("SITE_BUILDER.MIGRATION.CONFIRM_MOVE", { published: run.value?.totals.changedPublished ?? 0 }),
    );

  const rollback = () =>
    act("Rollback", startRollback, async (store) => {
      const { totals } = await checkRollback(store);
      if (totals.changed) {
        return t("SITE_BUILDER.MIGRATION.CONFIRM_ROLLBACK", {
          changed: totals.changed,
          published: totals.changedPublished,
          left: totals.skipped + totals.failed,
        });
      }
      notice.value = { variant: "info", text: t("SITE_BUILDER.MIGRATION.NOTHING_TO_ROLL_BACK") };
      return undefined;
    });

  function leave() {
    session++;
    latestRead++;
    clearTimeout(timer);
  }

  watch(
    () => toValue(storeId),
    () => {
      leave();
      failures = 0;
      status.value = undefined;
      loadError.value = undefined;
      connectionLost.value = false;
      acting.value = false;
      notice.value = undefined;
      void load();
    },
    { immediate: true },
  );
  onScopeDispose(leave);

  return {
    status: readonly(status),
    run,
    loading: readonly(loading),
    loadError: readonly(loadError),
    connectionLost: readonly(connectionLost),
    notice: readonly(notice),
    actions,
    load,
    check,
    move,
    rollback,
  };
}
