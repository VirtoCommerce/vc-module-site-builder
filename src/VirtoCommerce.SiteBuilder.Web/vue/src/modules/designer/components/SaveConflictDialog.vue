<template>
  <VcPopup
    :model-value="true"
    :title="$t('SITE_BUILDER.DESIGNER.SAVE_CONFLICT.TITLE')"
    @close="emit('close')"
  >
    <template #content>
      <div class="pd-conflict">
        <p>{{ $t("SITE_BUILDER.DESIGNER.SAVE_CONFLICT.INTRO") }}</p>
        <p
          v-if="!mergeable"
          role="alert"
          class="pd-conflict__note"
        >
          {{ $t("SITE_BUILDER.DESIGNER.SAVE_CONFLICT.NO_DETAILS") }}
        </p>
        <p
          v-if="savedAgain"
          role="status"
          class="pd-conflict__note"
          data-test="conflict-saved-again"
        >
          {{ $t("SITE_BUILDER.DESIGNER.SAVE_CONFLICT.SAVED_AGAIN") }}
        </p>

        <section v-if="rows.conflicts.length">
          <h4>{{ $t("SITE_BUILDER.DESIGNER.SAVE_CONFLICT.BOTH") }}</h4>
          <ul class="pd-conflict__list">
            <li
              v-for="row in rows.conflicts"
              :key="pickKey(row)"
              class="pd-conflict__row"
              data-test="conflict-row"
            >
              <span class="pd-conflict__label">{{ describe(row) }}</span>
              <span
                class="pd-conflict__sides"
                role="radiogroup"
                :aria-label="describe(row)"
              >
                <label>
                  <input
                    type="radio"
                    :name="pickKey(row)"
                    value="mine"
                    :checked="picks[pickKey(row)] === 'mine'"
                    @change="pick(row, 'mine')"
                  />
                  {{ $t("SITE_BUILDER.DESIGNER.SAVE_CONFLICT.KEEP_MINE", { action: actionText(row.change.mine) }) }}
                </label>
                <label>
                  <input
                    type="radio"
                    :name="pickKey(row)"
                    value="theirs"
                    :checked="picks[pickKey(row)] === 'theirs'"
                    :disabled="removedByThem(row)"
                    @change="pick(row, 'theirs')"
                  />
                  {{ $t("SITE_BUILDER.DESIGNER.SAVE_CONFLICT.KEEP_THEIRS", { action: actionText(row.change.theirs) }) }}
                </label>
              </span>
            </li>
          </ul>
        </section>

        <section v-if="rows.mine.length">
          <h4>{{ $t("SITE_BUILDER.DESIGNER.SAVE_CONFLICT.MINE_ONLY") }}</h4>
          <ul class="pd-conflict__list">
            <li
              v-for="row in rows.mine"
              :key="pickKey(row)"
            >
              {{ describe(row) }} — {{ actionText(row.change.mine) }}
            </li>
          </ul>
        </section>

        <section v-if="rows.theirs.length">
          <h4>{{ $t("SITE_BUILDER.DESIGNER.SAVE_CONFLICT.THEIRS_ONLY") }}</h4>
          <ul class="pd-conflict__list">
            <li
              v-for="row in rows.theirs"
              :key="pickKey(row)"
            >
              {{ describe(row) }} — {{ actionText(row.change.theirs) }}
            </li>
          </ul>
        </section>

        <p class="pd-conflict__hint">{{ $t("SITE_BUILDER.DESIGNER.SAVE_CONFLICT.RELOAD_NOTE") }}</p>
      </div>
    </template>

    <template #footer>
      <div class="tw-flex tw-flex-wrap tw-justify-end tw-gap-3">
        <VcButton
          variant="secondary"
          :disabled="busy"
          @click="emit('close')"
        >
          {{ $t("SITE_BUILDER.DESIGNER.SAVE_CONFLICT.CANCEL") }}
        </VcButton>
        <VcButton
          variant="secondary"
          :disabled="busy"
          data-test="conflict-reload"
          @click="emit('reload')"
        >
          {{ $t("SITE_BUILDER.DESIGNER.SAVE_CONFLICT.RELOAD") }}
        </VcButton>
        <VcButton
          variant="danger"
          :disabled="busy"
          data-test="conflict-overwrite"
          @click="emit('overwrite')"
        >
          {{ $t("SITE_BUILDER.DESIGNER.SAVE_CONFLICT.OVERWRITE") }}
        </VcButton>
        <VcButton
          :disabled="busy || !mergeable || !allPicked(conflict, picks)"
          data-test="conflict-merge"
          @click="emit('merge', { ...picks })"
        >
          {{ $t("SITE_BUILDER.DESIGNER.SAVE_CONFLICT.MERGE") }}
        </VcButton>
      </div>
    </template>
  </VcPopup>
</template>

<script setup lang="ts">
import { computed, ref, watch } from "vue";
import { useI18n } from "vue-i18n";
import { VcButton, VcPopup } from "@vc-shell/framework/ui";
import type { MergeSide } from "../designerSave";
import { allPicked, canMerge, conflictRows, conflictVersions, pickKey, rowName, type ConflictPicks, type ConflictRow, type MergeChange, type SaveConflict } from "../saveConflict";

const props = defineProps<{
  conflict: SaveConflict;
  /** The name of the part a row names: a section's title, a setting's name. */
  partLabel: (row: ConflictRow) => string;
  /** The name of the page or of a theme file, by "page" or the file's path. */
  objectLabel: (object: string) => string;
  busy?: boolean;
}>();
const emit = defineEmits<{ merge: [picks: ConflictPicks]; overwrite: []; reload: []; close: [] }>();

const { t } = useI18n({ useScope: "global" });
const rows = computed(() => conflictRows(props.conflict));
const mergeable = computed(() => canMerge(props.conflict));
const picks = ref<ConflictPicks>({});
const savedAgain = ref(false);
const versionOf = (conflict: SaveConflict, object: string) => {
  const versions = conflictVersions(conflict);
  return object === "page" ? versions.page : versions.themeFiles[object];
};
// Picks made against an older version of theirs are not sent at a newer one; an object told again at the same version keeps them.
watch(
  () => props.conflict,
  (conflict, previous) => {
    const kept = new Set(rows.value.conflicts.filter((row) => versionOf(conflict, row.object) === versionOf(previous, row.object)).map(pickKey));
    picks.value = Object.fromEntries(Object.entries(picks.value).filter(([key]) => kept.has(key)));
    savedAgain.value = JSON.stringify(conflictVersions(conflict)) !== JSON.stringify(conflictVersions(previous));
  },
);

// Their removal is taken by loading their version: a Save cannot delete the file.
const removedByThem = (row: ConflictRow) => row.change.kind === "document" && row.change.theirs === "removed";

const pick = (row: ConflictRow, side: MergeSide) => (picks.value = { ...picks.value, [pickKey(row)]: side });

const actionText = (action: MergeChange["mine"]) => (action ? t(`SITE_BUILDER.DESIGNER.SAVE_CONFLICT.ACTIONS.${action.toUpperCase()}`) : "");

const describe = (row: ConflictRow) => rowName(props.conflict, row, props);
</script>

<style lang="scss" scoped>
.pd-conflict {
  display: flex;
  flex-direction: column;
  gap: 12px;
  max-width: 640px;

  p {
    margin: 0;
    color: var(--neutrals-600);
  }

  h4 {
    margin: 0 0 6px;
    font-weight: 600;
  }

  &__note {
    padding: 10px 12px;
    border-radius: 6px;
    background: var(--warning-50);
    color: var(--warning-700) !important;
  }

  &__list {
    display: flex;
    flex-direction: column;
    gap: 6px;
    margin: 0;
    padding-left: 18px;
  }

  &__row {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    justify-content: space-between;
    gap: 8px;
  }

  &__sides {
    display: flex;
    gap: 12px;

    label {
      display: flex;
      align-items: center;
      gap: 4px;
      cursor: pointer;
    }

    input {
      accent-color: var(--primary-500);
    }
  }

  &__hint {
    font-size: 12px;
  }
}
</style>
