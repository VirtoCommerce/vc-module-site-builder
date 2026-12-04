import { onScopeDispose, toValue, watch, type MaybeRefOrGetter } from "vue";
import { useI18n } from "vue-i18n";
import { useBlade, usePermissions } from "@vc-shell/framework";
import { PERMISSIONS } from "../../../designer/permissions";
import { hasPagesToMove, isActive, migrationResult } from "../../migration";
import { announceRun, migrationChanged } from "../useMigration";
import { readMigration } from "../useMigration/api";

/** Slower than the blade: it only waits for the end of a run that no open blade may be following. */
const FOLLOW_INTERVAL = 10_000;

/** The server checks both, and asking for several at once would accept any of them. */
export function useMigrationAccess() {
  const { hasAccess } = usePermissions();
  return () => hasAccess(PERMISSIONS.update) && hasAccess(PERMISSIONS.publish);
}

/** Points from a page list to the store's migration while the store has pages to move. */
export function useMigrationBanner(storeId: MaybeRefOrGetter<string | null | undefined>) {
  const { t } = useI18n({ useScope: "global" });
  const { addBanner, removeBanner, openBlade } = useBlade();
  const mayRun = useMigrationAccess();
  let banner: string | undefined;
  let latest = 0;
  let timer: ReturnType<typeof setTimeout> | undefined;
  let followed: { store: string; run: string } | undefined;

  function remove() {
    if (banner) removeBanner(banner);
    banner = undefined;
  }

  async function refresh() {
    clearTimeout(timer);
    const request = ++latest;
    const store = toValue(storeId);
    const status = store && mayRun() ? await readMigration(store).catch(() => undefined) : undefined;
    if (request !== latest) return;
    remove();
    const run = status?.run;
    const changed = !!run && !!followed && followed.store === store && (followed.run !== run.id || !isActive(run));
    followed = store && run && isActive(run) ? { store, run: run.id } : undefined;
    if (followed) timer = setTimeout(refresh, FOLLOW_INTERVAL);
    if (changed) announceRun(run);
    if (!store || !status || !hasPagesToMove(status)) return;
    const message = !run ? "BANNER" : migrationResult(run) === "checked" ? "BANNER_FOUND" : "BANNER_UNFINISHED";
    banner = addBanner({
      variant: "info",
      message: t(`SITE_BUILDER.MIGRATION.${message}`),
      action: {
        label: t("SITE_BUILDER.MIGRATION.TITLE"),
        handler: () => openBlade({ name: "SiteBuilderMigration", param: store, onClose: refresh }),
      },
    });
  }

  watch([() => toValue(storeId), migrationChanged], refresh, { immediate: true });
  onScopeDispose(() => {
    latest++;
    clearTimeout(timer);
    remove();
  });
}
