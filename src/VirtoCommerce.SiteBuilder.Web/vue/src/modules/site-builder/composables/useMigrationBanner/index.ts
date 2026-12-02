import { onScopeDispose, toValue, watch, type MaybeRefOrGetter } from "vue";
import { useI18n } from "vue-i18n";
import { useBlade, usePermissions } from "@vc-shell/framework";
import { PERMISSIONS } from "../../../designer/permissions";
import { hasPagesToMove } from "../../migration";
import { migrationChanged } from "../useMigration";
import { readMigration } from "../useMigration/api";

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

  function remove() {
    if (banner) removeBanner(banner);
    banner = undefined;
  }

  async function refresh() {
    const request = ++latest;
    const store = toValue(storeId);
    const status = store && mayRun() ? await readMigration(store).catch(() => undefined) : undefined;
    if (request !== latest) return;
    remove();
    if (!store || !status || !hasPagesToMove(status)) return;
    banner = addBanner({
      variant: "info",
      message: t(status.run ? "SITE_BUILDER.MIGRATION.BANNER_FOUND" : "SITE_BUILDER.MIGRATION.BANNER"),
      action: {
        label: t("SITE_BUILDER.MIGRATION.TITLE"),
        handler: () => openBlade({ name: "SiteBuilderMigration", param: store, onClose: refresh }),
      },
    });
  }

  watch([() => toValue(storeId), migrationChanged], refresh, { immediate: true });
  onScopeDispose(() => {
    latest++;
    remove();
  });
}
