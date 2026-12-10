<template>
  <div
    ref="root"
    class="migration-documents"
  >
    <VcButtonGroup
      class="migration-documents__filter"
      attached
      size="sm"
      role="group"
      :aria-label="$t('SITE_BUILDER.MIGRATION.DOCUMENTS.OUTCOME')"
    >
      <VcButton
        v-for="option in filters"
        :key="option.title"
        variant="secondary"
        :selected="outcome === option.outcome"
        :aria-pressed="outcome === option.outcome"
        @click="filter(option.outcome)"
      >
        {{ option.title }}
      </VcButton>
    </VcButtonGroup>

    <template v-if="failed">
      <VcBanner
        variant="danger"
        icon="lucide-triangle-alert"
      >
        {{ $t("SITE_BUILDER.MIGRATION.DOCUMENTS.LOAD_FAILED") }}
      </VcBanner>
      <VcButton
        class="migration-documents__retry"
        variant="secondary"
        size="sm"
        icon="lucide-refresh-cw"
        @click="retry"
      >
        {{ $t("SITE_BUILDER.DESIGNER.RULES.RETRY") }}
      </VcButton>
    </template>

    <VcDataTable
      v-else
      :key="String(narrow)"
      :items="rows"
      data-key="key"
      :loading="loading"
      :total-count="totalCount"
      :pagination="pagination"
      :column-switcher="false"
      :empty-state="{ icon: 'lucide-file-text', title: $t('SITE_BUILDER.MIGRATION.DOCUMENTS.EMPTY') }"
      @row-click="open($event.data)"
      @pagination-click="pagination.goToPage"
    >
      <VcColumn
        id="name"
        :title="$t('SITE_BUILDER.PAGES.LIST.TABLE.HEADER.NAME')"
        :always-visible="true"
        :line-clamp="0"
        mobile-role="title"
      >
        <template #body="{ data }">
          <span class="migration-documents__name">
            <span>{{ data.name || data.path }}</span>
            <small v-if="data.name && data.path">{{ data.path }}</small>
            <template v-if="narrow">
              <small>{{ [data.language, versionText(data)].filter(Boolean).join(" · ") }}</small>
              <VcStatus :variant="VARIANTS[data.outcome as MigrationOutcome] ?? 'info'">
                {{ outcomeText(data) }}
              </VcStatus>
              <span>{{ details(data) }}</span>
            </template>
          </span>
        </template>
      </VcColumn>
      <VcColumn
        v-if="!narrow"
        id="language"
        field="language"
        :title="$t('SITE_BUILDER.PAGES.LIST.TABLE.HEADER.CULTURE_NAME')"
        width="12%"
      />
      <VcColumn
        v-if="!narrow"
        id="version"
        :title="$t('SITE_BUILDER.MIGRATION.DOCUMENTS.VERSION')"
        width="14%"
      >
        <template #body="{ data }">
          {{ versionText(data) }}
        </template>
      </VcColumn>
      <VcColumn
        v-if="!narrow"
        id="outcome"
        :title="$t('SITE_BUILDER.MIGRATION.DOCUMENTS.OUTCOME')"
        :always-visible="true"
        width="16%"
      >
        <template #body="{ data }">
          <VcStatus :variant="VARIANTS[data.outcome as MigrationOutcome] ?? 'info'">
            {{ outcomeText(data) }}
          </VcStatus>
        </template>
      </VcColumn>
      <VcColumn
        v-if="!narrow"
        id="details"
        :title="$t('SITE_BUILDER.MIGRATION.DOCUMENTS.DETAILS')"
        :always-visible="true"
        :line-clamp="0"
        width="34%"
      >
        <template #body="{ data }">
          {{ details(data) }}
        </template>
      </VcColumn>
    </VcDataTable>
  </div>
</template>

<script lang="ts" setup>
import { computed, useTemplateRef } from "vue";
import { useElementSize } from "@vueuse/core";
import { useI18n } from "vue-i18n";
import { focusIfLoose, useBlade } from "@vc-shell/framework";
import { VcBanner, VcButton, VcButtonGroup, VcColumn, VcDataTable, VcStatus } from "@vc-shell/framework/ui";
import { addedSectionsKey, outcomeKey, reasonKey, type MigrationDocument, type MigrationOutcome, type MigrationRun } from "../migration";
import { useMigrationDocuments } from "../composables/useMigrationDocuments";

const props = defineProps<{ storeId: string; run: MigrationRun }>();

const VARIANTS: Record<MigrationOutcome, "success" | "info" | "warning" | "danger"> = {
  Changed: "success",
  Unchanged: "info",
  Skipped: "warning",
  Failed: "danger",
};

/** Next to the page list the blade is as narrow as a phone, where the table's columns cannot be read. */
const NARROW_WIDTH = 640;

const { t } = useI18n({ useScope: "global" });
const root = useTemplateRef<HTMLElement>("root");
const { width } = useElementSize(root);
const narrow = computed(() => width.value > 0 && width.value < NARROW_WIDTH);
const { openBlade } = useBlade();
const { rows, totalCount, outcome, loading, failed, pagination, load, filter } = useMigrationDocuments(
  () => props.storeId,
  () => props.run.id,
);

const filters = computed((): { title: string; outcome?: MigrationOutcome }[] => [
  { title: t("SITE_BUILDER.MIGRATION.DOCUMENTS.ALL") },
  ...(["Failed", "Skipped", "Changed", "Unchanged"] as const).map((x) => ({
    title: t(`SITE_BUILDER.MIGRATION.OUTCOME.${outcomeKey(x, props.run.action)}`),
    outcome: x,
  })),
]);

const versionText = (document: MigrationDocument) => t(`SITE_BUILDER.STATUS.${document.version.toUpperCase()}`);
const outcomeText = (document: MigrationDocument) => t(`SITE_BUILDER.MIGRATION.OUTCOME.${outcomeKey(document.outcome, props.run.action)}`);

function details(document: MigrationDocument): string {
  const added =
    document.outcome === "Changed" && props.run.action !== "Rollback" ? t(`SITE_BUILDER.MIGRATION.DOCUMENTS.${addedSectionsKey(document)}`) : undefined;
  const reason = document.reason ? t(`SITE_BUILDER.MIGRATION.REASON.${reasonKey(document.reason)}`, { code: document.reason }) : undefined;
  return [added, reason].filter(Boolean).join(" ");
}

function open(document: MigrationDocument) {
  if (document.kind !== "DatabasePage" || !document.id || document.reason === "document-gone") return;
  openBlade({ name: "SiteBuilderPageDetails", param: document.id, options: { storeId: props.storeId } });
}

async function retry(event: Event) {
  const list = (event.currentTarget as HTMLElement).closest<HTMLElement>(".migration-documents");
  await load();
  focusIfLoose(() => list?.querySelector<HTMLElement>("button"));
}
</script>

<style lang="scss" scoped>
.migration-documents {
  display: flex;
  flex-direction: column;
  gap: 12px;

  &__filter {
    flex-wrap: wrap;
    align-self: flex-start;
  }

  &__retry {
    align-self: flex-start;
  }

  &__name {
    display: flex;
    flex-direction: column;
    align-items: flex-start;
    gap: 2px;
    min-width: 0;
    overflow-wrap: anywhere;
    white-space: normal;

    small {
      color: var(--neutrals-500);
    }
  }
}
</style>
