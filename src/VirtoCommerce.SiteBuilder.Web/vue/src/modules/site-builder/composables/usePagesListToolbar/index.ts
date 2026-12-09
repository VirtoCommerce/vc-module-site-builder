import { computed, Ref, ShallowRef, toValue, type MaybeRefOrGetter } from "vue";
import { useI18n } from "vue-i18n";
import { IBladeToolbar, useBlade } from "@vc-shell/framework";
import { PageLifecycleFilters } from "../useSiteBuilderList";
import { ExposedPagesList } from "../../components";
import { refreshMenuBadges } from "../useSiteBuilderBadges";
import { useMigrationAccess } from "../useMigrationBanner";
import useUrlParams from "../useStoreParams";

export function usePagesListToolbar(
  status: MaybeRefOrGetter<PageLifecycleFilters | null>,
  pagesListRef: Readonly<ShallowRef<ExposedPagesList | null>>,
): Ref<IBladeToolbar[]> {
  const { t } = useI18n({ useScope: "global" });
  const { storeId, storeContextStatus } = useUrlParams();
  const { openBlade } = useBlade();
  const mayMigrate = useMigrationAccess();
  const isStoreContextReady = computed(() => storeContextStatus.value === "ready");
  const isRemoveDisabled = computed(() => {
    const items = (pagesListRef.value?.selectedItems as unknown as string[]) || [];
    return !isStoreContextReady.value || (items.length || 0) === 0;
  });

  return computed(() => {
    const items: IBladeToolbar[] = [
      {
        id: "add",
        icon: "lucide-plus",
        title: t("SITE_BUILDER.PAGES.LIST.TOOLBAR.ADD"),
        disabled: computed(() => !isStoreContextReady.value),
        clickHandler: async () => {
          await pagesListRef.value?.openAddBlade();
        },
      },
      {
        id: "refresh",
        icon: "lucide-refresh-cw",
        title: t("SITE_BUILDER.PAGES.LIST.TOOLBAR.REFRESH"),
        clickHandler: async () => {
          await pagesListRef.value?.reload();
          refreshMenuBadges();
        },
      },
      {
        id: "delete",
        icon: "lucide-trash-2",
        title: t("SITE_BUILDER.PAGES.LIST.TOOLBAR.REMOVE"),
        disabled: isRemoveDisabled,
        clickHandler: async () => {
          await pagesListRef.value?.removeSelectedPages();
        },
      },
    ];

    if (toValue(status) === PageLifecycleFilters.Draft) {
      items.push({
        id: "load",
        icon: "lucide-upload",
        title: t("SITE_BUILDER.PAGES.LIST.TOOLBAR.LOAD"),
        disabled: computed(() => !isStoreContextReady.value),
        clickHandler: async () => {
          await pagesListRef.value?.openLoadFlow();
        },
      });
    }

    if (mayMigrate()) {
      items.push({
        id: "migration",
        icon: "lucide-file-cog",
        title: t("SITE_BUILDER.MIGRATION.TITLE"),
        disabled: computed(() => !isStoreContextReady.value),
        clickHandler: () => openBlade({ name: "SiteBuilderMigration", param: storeId.value ?? undefined }),
      });
    }

    return items;
  });
}
