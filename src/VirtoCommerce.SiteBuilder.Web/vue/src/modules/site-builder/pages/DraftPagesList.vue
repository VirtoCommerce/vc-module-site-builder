<template>
  <VcBlade
    width="50%"
    :title="bladeTitle"
    :toolbar-items="bladeToolbar"
  >
    <PagesList
      ref="pagesListRef"
      :lifecycle="[PageLifecycleFilters.Draft]"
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
  name: "DraftPagesList",
  url: "/site-builder-draft",
  isWorkspace: true,
  menuItem: {
    title: "SITE_BUILDER.MENU.DRAFT_TITLE",
    icon: "lucide-file-text",
    priority: 10,
  },
});

const { t } = useI18n({ useScope: "global" });

const pagesListRef = useTemplateRef<ExposedPagesList>("pagesListRef");
const bladeTitle = computed(() => t("SITE_BUILDER.PAGES.LIST.DRAFT_TITLE"));

const bladeToolbar = usePagesListToolbar(PageLifecycleFilters.Draft, pagesListRef);
useMigrationBanner(useUrlParams().storeId);
</script>
