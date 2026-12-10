<template>
  <VcBlade
    width="60%"
    :title="$t('SITE_BUILDER.MIGRATION.TITLE')"
    :subtitle="param"
    :toolbar-items="toolbar"
    :loading="loading"
  >
    <div
      ref="content"
      class="pb-migration"
      tabindex="-1"
    >
      <p
        class="tw-sr-only"
        role="status"
        aria-live="polite"
      >
        {{ announcement }}
      </p>

      <VcSkeleton
        v-if="loading && !status"
        :rows="4"
      />

      <template v-if="loadError">
        <VcBanner
          :collapsed-height="BANNER_HEIGHT"
          variant="danger"
          icon="lucide-triangle-alert"
        >
          {{ loadError }}
        </VcBanner>
        <VcButton
          class="pb-migration__retry"
          variant="secondary"
          size="sm"
          icon="lucide-refresh-cw"
          @click="tryAgain"
        >
          {{ $t("SITE_BUILDER.DESIGNER.RULES.RETRY") }}
        </VcButton>
      </template>

      <template v-if="status">
        <VcBanner
          v-if="notice"
          :collapsed-height="BANNER_HEIGHT"
          :variant="notice.variant"
          :icon="notice.variant === 'info' ? 'lucide-info' : 'lucide-triangle-alert'"
        >
          {{ notice.text }}
        </VcBanner>
        <VcBanner
          v-if="connectionLost"
          :collapsed-height="BANNER_HEIGHT"
          variant="warning"
          icon="lucide-triangle-alert"
        >
          {{ $t("SITE_BUILDER.MIGRATION.CONNECTION_LOST") }}
        </VcBanner>
        <VcBanner
          v-if="!status.canRun"
          :collapsed-height="BANNER_HEIGHT"
          variant="warning"
          icon="lucide-triangle-alert"
        >
          {{ $t("SITE_BUILDER.MIGRATION.NO_PERMISSION", { permissions: status.missingPermissions.join(", ") }) }}
        </VcBanner>
        <template v-else-if="!status.storefrontReady && !active">
          <VcBanner
            :collapsed-height="BANNER_HEIGHT"
            variant="warning"
            icon="lucide-triangle-alert"
          >
            {{ $t("SITE_BUILDER.MIGRATION.STOREFRONT_NOT_READY", { sections: status.missingSections.join(", ") }) }}
          </VcBanner>
          <VcButton
            class="pb-migration__retry"
            variant="secondary"
            size="sm"
            icon="lucide-refresh-cw"
            @click="tryAgain"
          >
            {{ $t("SITE_BUILDER.DESIGNER.RULES.RETRY") }}
          </VcButton>
        </template>

        <p
          v-if="!run"
          class="pb-migration__text"
        >
          {{ $t("SITE_BUILDER.MIGRATION.INTRO") }}
        </p>

        <template v-else>
          <VcBanner
            v-if="resultLook"
            :collapsed-height="BANNER_HEIGHT"
            :variant="resultLook.variant"
            :icon="resultLook.icon"
          >
            {{ resultText }}
            <div v-if="run.error">{{ run.error }}</div>
          </VcBanner>

          <GitCard
            icon="lucide-file-cog"
            :title="$t(`SITE_BUILDER.MIGRATION.ACTION.${run.action.toUpperCase()}`)"
            :subtitle="startedBy"
            :status="$t(`SITE_BUILDER.MIGRATION.STATE.${run.state.toUpperCase()}`)"
            :status-variant="STATES[run.state]"
          >
            <div
              v-for="row in totals"
              :key="row.title"
            >
              <dt>{{ row.title }}</dt>
              <dd>{{ row.count }}</dd>
            </div>
          </GitCard>

          <template v-if="active">
            <VcProgress
              :value="progressPercent(run)"
              :aria-label="$t(`SITE_BUILDER.MIGRATION.ACTION.${run.action.toUpperCase()}`)"
            />
            <p class="pb-migration__text">
              {{ $t("SITE_BUILDER.MIGRATION.PROGRESS", { processed: run.processedCount, total: run.totalCount }) }}
              {{ $t("SITE_BUILDER.MIGRATION.PROGRESS_HINT") }}
            </p>
          </template>

          <VcBanner
            v-if="run.hasProductTemplate"
            :collapsed-height="BANNER_HEIGHT"
            variant="info"
            icon="lucide-info"
          >
            {{ $t("SITE_BUILDER.MIGRATION.PRODUCT_TEMPLATE") }}
          </VcBanner>

          <MigrationDocuments
            v-if="!active && param"
            :store-id="param"
            :run="run"
          />
        </template>
      </template>
    </div>
  </VcBlade>
</template>

<script lang="ts" setup>
import { computed, useTemplateRef } from "vue";
import { useI18n } from "vue-i18n";
import { focusIfLoose, useBlade, type IBladeToolbar } from "@vc-shell/framework";
import { VcBanner, VcBlade, VcButton, VcProgress, VcSkeleton } from "@vc-shell/framework/ui";
import GitCard from "../site-builder/components/GitCard.vue";
import MigrationDocuments from "../site-builder/components/MigrationDocuments.vue";
import { useMigration } from "../site-builder/composables/useMigration";
import { isActive, migrationResult, outcomeKey, progressPercent, type MigrationResult, type MigrationRun } from "../site-builder/migration";

defineBlade({
  name: "SiteBuilderMigration",
  url: "/site-builder-migration",
  permissions: "builder:read",
});

const DONE = { variant: "success", icon: "lucide-circle-check" } as const;
const ATTENTION = { variant: "warning", icon: "lucide-triangle-alert" } as const;
const BROKEN = { variant: "danger", icon: "lucide-triangle-alert" } as const;
const NOTE = { variant: "info", icon: "lucide-info" } as const;
const RESULTS: Record<MigrationResult, typeof DONE | typeof ATTENTION | typeof BROKEN | typeof NOTE> = {
  nothing: DONE,
  checked: NOTE,
  checked_partly: ATTENTION,
  moved: DONE,
  moved_partly: ATTENTION,
  rolled_back: DONE,
  rolled_back_partly: ATTENTION,
  failed: BROKEN,
  interrupted: BROKEN,
};
/** Tall enough that the shell does not fold the next step on a narrow blade. */
const BANNER_HEIGHT = 400;
const STATES: Record<MigrationRun["state"], "success" | "info" | "danger"> = {
  Queued: "info",
  Running: "info",
  Completed: "success",
  Failed: "danger",
  Interrupted: "danger",
};

const { t, locale } = useI18n({ useScope: "global" });
const { param } = useBlade();
const { status, run, loading, loadError, connectionLost, acting, notice, actions, load, check, move, rollback } = useMigration(param);
const content = useTemplateRef<HTMLElement>("content");

const active = computed(() => isActive(run.value));
const result = computed(() => run.value && migrationResult(run.value));
const resultLook = computed(() => {
  if (!result.value) return undefined;
  const look = RESULTS[result.value];
  // A completed run with an error left pages out.
  return run.value?.error && look !== BROKEN ? ATTENTION : look;
});

const dateText = (date?: string | null) => (date ? new Date(date).toLocaleString(locale.value, { dateStyle: "medium", timeStyle: "short" }) : "");
const startedBy = computed(() => [run.value?.createdBy, dateText(run.value?.createdDate)].filter(Boolean).join(" · "));

const resultText = computed(() =>
  run.value && result.value
    ? t(`SITE_BUILDER.MIGRATION.RESULT.${result.value.toUpperCase()}`, {
        date: dateText(run.value.finishedDate ?? run.value.createdDate),
        processed: run.value.processedCount,
        total: run.value.totalCount,
      })
    : "",
);

// In coarse steps, so that not every poll is read out. A warning or an error is an alert by itself; an info notice is not.
// Quiet while an action waits for its answer, so that the last result is not read out again.
const announcement = computed(() => {
  if (acting.value) return "";
  if (notice.value?.variant === "info") return notice.value.text;
  if (resultLook.value) return [DONE, NOTE].some((x) => x === resultLook.value) ? resultText.value : "";
  if (!run.value) return "";
  const { action, state } = run.value;
  const percent = Math.floor(progressPercent(run.value) / 10) * 10;
  const actionText = t(`SITE_BUILDER.MIGRATION.ACTION.${action.toUpperCase()}`);
  const stateText = t(`SITE_BUILDER.MIGRATION.STATE.${state.toUpperCase()}`);
  return `${actionText}: ${stateText}, ${percent}%`;
});

const totals = computed(() => {
  if (!run.value) return [];
  const { action, totals: counts } = run.value;
  const outcome = (key: string) => t(`SITE_BUILDER.MIGRATION.OUTCOME.${key}`);
  return [
    { title: outcome(outcomeKey("Changed", action)), count: counts.changed },
    { title: t("SITE_BUILDER.MIGRATION.CHANGED_PUBLISHED"), count: counts.changedPublished },
    { title: outcome("UNCHANGED"), count: counts.unchanged },
    { title: outcome("SKIPPED"), count: counts.skipped },
    { title: outcome("FAILED"), count: counts.failed },
  ];
});

// The buttons stay while a run is active, only off, so that the focus has where to return to from a confirmation.
// Their titles never change: the shell shows the first one until the set of buttons changes.
const toolbar = computed((): IBladeToolbar[] => [
  {
    id: "check",
    title: t("SITE_BUILDER.MIGRATION.CHECK"),
    icon: "lucide-search",
    isVisible: !!status.value?.canRun,
    disabled: !actions.value.Check,
    clickHandler: check,
  },
  {
    id: "move",
    title: t("SITE_BUILDER.MIGRATION.MOVE"),
    icon: "lucide-blocks",
    isVisible: !!status.value?.canRun,
    disabled: !actions.value.Move,
    clickHandler: move,
  },
  {
    id: "rollback",
    title: t("SITE_BUILDER.MIGRATION.ROLLBACK"),
    icon: "lucide-undo-2",
    isVisible: !!status.value?.canRun,
    disabled: !actions.value.Rollback,
    clickHandler: rollback,
  },
]);

async function tryAgain() {
  await load();
  focusIfLoose(() => content.value);
}
</script>

<style lang="scss" scoped>
.pb-migration {
  display: flex;
  flex-direction: column;
  gap: 16px;
  padding: 20px;
  // The blade's content is 16px, while the shell's text, buttons and fields are 14px.
  font-size: 14px;
  line-height: 20px;

  &:focus {
    outline: none;
  }

  &__retry {
    align-self: flex-start;
  }

  &__text {
    margin: 0;
    max-width: 680px;
  }
}
</style>
