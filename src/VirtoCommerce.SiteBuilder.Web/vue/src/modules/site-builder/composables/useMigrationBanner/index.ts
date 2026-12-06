import { onScopeDispose, toValue, watch, type MaybeRefOrGetter } from "vue";
import { useI18n } from "vue-i18n";
import { useBlade, usePermissions } from "@vc-shell/framework";
import { PERMISSIONS } from "../../../designer/permissions";
import { hasPagesToMove, migrationResult, type MigrationRun } from "../../migration";
import { readMigration } from "../useMigration/api";
import { followMigration, migrationChanged } from "../useMigration/follower";

/** The server checks both, and asking for several at once would accept any of them. */
export function useMigrationAccess() {
  const { hasAccess } = usePermissions();
  return () => hasAccess(PERMISSIONS.update) && hasAccess(PERMISSIONS.publish);
}

function bannerMessage(run?: MigrationRun | null) {
  if (!run) return "BANNER";
  return migrationResult(run) === "checked" ? "BANNER_FOUND" : "BANNER_UNFINISHED";
}

/** Points from a page list to the store's migration while the store has pages to move. */
export function useMigrationBanner(storeId: MaybeRefOrGetter<string | null | undefined>) {
  const { t } = useI18n({ useScope: "global" });
  const { addBanner, removeBanner, openBlade } = useBlade();
  const mayRun = useMigrationAccess();
  let banner: string | undefined;
  let latest = 0;
  let followed: ReturnType<typeof followMigration> | undefined;

  function remove() {
    if (banner) removeBanner(banner);
    banner = undefined;
  }

  async function refresh() {
    const request = ++latest;
    const store = toValue(storeId);
    if (!store || !followed) return;
    const status = await readMigration(store).catch(() => undefined);
    // A failed read tells nothing new: the banner stays as it was.
    if (request !== latest || !status) return;
    const { run } = status;
    followed.observe(run);
    remove();
    if (!hasPagesToMove(status)) return;
    banner = addBanner({
      variant: "info",
      message: t(`SITE_BUILDER.MIGRATION.${bannerMessage(run)}`),
      action: {
        label: t("SITE_BUILDER.MIGRATION.TITLE"),
        handler: () => openBlade({ name: "SiteBuilderMigration", param: store, onClose: refresh }),
      },
    });
  }

  watch(
    () => toValue(storeId),
    (store) => {
      remove();
      followed?.leave();
      followed = store && mayRun() ? followMigration(store, "banner") : undefined;
    },
    { immediate: true },
  );
  watch([() => toValue(storeId), migrationChanged], refresh, { immediate: true });
  onScopeDispose(() => {
    latest++;
    followed?.leave();
    remove();
  });
}
