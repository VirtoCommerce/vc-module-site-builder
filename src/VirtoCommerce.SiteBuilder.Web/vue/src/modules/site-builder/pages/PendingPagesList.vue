<template>
  <VcBlade
    width="50%"
    :title="bladeTitle"
    :toolbar-items="bladeToolbar"
  >
    <PagesList
      ref="pagesListRef"
      :lifecycle="[PageLifecycleFilters.Pending]"
    />
  </VcBlade>
</template>

<script lang="ts" setup>
import { computed, useTemplateRef } from "vue";
import { useI18n } from "vue-i18n";
import { ExposedPagesList, PagesList } from "../components";
import { usePagesListToolbar } from "../composables/usePagesListToolbar";
import { useMigrationBanner } from "../composables/useMigrationBanner";
import { PageLifecycleFilters, useUrlParams } from "../composables";

import { VcBlade } from "@vc-shell/framework/ui";

defineBlade({
  name: "PendingPagesList",
  url: "/site-builder-pending",
  isWorkspace: true,
  menuItem: {
    title: "SITE_BUILDER.MENU.PENDING_TITLE",
    icon: "lucide-file-text",
    priority: 20,
  },
});

const { t } = useI18n({ useScope: "global" });

const pagesListRef = useTemplateRef<ExposedPagesList>("pagesListRef");
const bladeTitle = computed(() => t("SITE_BUILDER.PAGES.LIST.PENDING_TITLE"));

const bladeToolbar = usePagesListToolbar(PageLifecycleFilters.Pending, pagesListRef);
useMigrationBanner(useUrlParams().storeId);
</script>
