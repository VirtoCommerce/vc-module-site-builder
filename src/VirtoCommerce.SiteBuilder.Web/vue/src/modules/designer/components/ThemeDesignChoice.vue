<template>
  <div class="pd-design-choice">
    <div
      role="radiogroup"
      class="pd-design-choice__options"
      :aria-label="$t('SITE_BUILDER.DESIGNER.THEME.DESIGN.CHOICE')"
    >
      <div
        v-for="option in options"
        :key="option.name"
        class="pd-design-choice__card"
      >
        <DesignScene
          v-if="scenes"
          :design="option.name"
          :scene="scenes.scene"
          :revision="scenes.revision(option.name)"
        />
        <button
          type="button"
          role="radio"
          class="pd-design-choice__option"
          :class="{ 'pd-design-choice__option--on': option.name === shown }"
          :aria-checked="option.name === shown"
          :disabled="!design.maySave || design.acting.value"
          :data-design-option="option.name"
          @click="choose(option.name)"
        >
          <span class="pd-design-choice__name">{{ option.label }}</span>
          <span class="pd-design-choice__kind">
            {{ $t(option.own ? "SITE_BUILDER.DESIGNER.THEME.DESIGN.OWN" : "SITE_BUILDER.DESIGNER.THEME.DESIGN.BUILT_IN") }}
          </span>
        </button>
      </div>
    </div>
    <VcHint
      v-if="current && !shown"
      data-design-default
    >
      {{ $t("SITE_BUILDER.DESIGNER.THEME.DESIGN.DEFAULT") }}
    </VcHint>
    <VcHint v-if="!design.maySave">{{ $t("SITE_BUILDER.DESIGNER.THEME.DESIGN.READ_ONLY") }}</VcHint>

    <div
      v-if="current?.theme"
      class="pd-design-choice__actions"
    >
      <VcButton
        v-if="design.maySave"
        size="sm"
        variant="secondary"
        icon="lucide-trash-2"
        :disabled="design.acting.value"
        data-design-delete
        @click="remove"
      >
        {{ $t("SITE_BUILDER.DESIGNER.THEME.DESIGN.DELETE") }}
      </VcButton>
    </div>
    <template v-else-if="design.maySave">
      <div
        v-if="current?.deleted"
        class="pd-design-choice__box"
        data-design-deleted
      >
        <VcHint>{{ $t("SITE_BUILDER.DESIGNER.THEME.DESIGN.DELETED", { name: current.deleted.title ?? current.deleted.theme }) }}</VcHint>
        <div class="pd-design-choice__actions">
          <VcButton
            size="sm"
            variant="secondary"
            icon="lucide-undo-2"
            :disabled="design.acting.value"
            data-design-restore
            @click="design.restore()"
          >
            {{ $t("SITE_BUILDER.DESIGNER.THEME.DESIGN.BRING_BACK") }}
          </VcButton>
        </div>
      </div>
      <div
        class="pd-design-choice__box"
        data-design-create
      >
        <span class="pd-design-choice__subtitle">{{ $t("SITE_BUILDER.DESIGNER.THEME.DESIGN.CREATE_TITLE") }}</span>
        <VcHint>{{ $t("SITE_BUILDER.DESIGNER.THEME.DESIGN.CREATE_HINT") }}</VcHint>
        <VcSelect
          v-model="base"
          :label="$t('SITE_BUILDER.DESIGNER.THEME.DESIGN.BASE')"
          :options="baseOptions"
          option-value="value"
          option-label="label"
          size="small"
          emit-value
        />
        <VcInput
          v-model="title"
          :label="$t('SITE_BUILDER.DESIGNER.THEME.DESIGN.NAME')"
          :placeholder="$t('SITE_BUILDER.DESIGNER.THEME.DESIGN.NAME_PLACEHOLDER')"
          maxlength="60"
          size="small"
          data-design-name
        />
        <div class="pd-design-choice__actions">
          <VcButton
            size="sm"
            icon="lucide-plus"
            :disabled="!canCreate"
            :loading="design.acting.value"
            @click="create"
          >
            {{ $t("SITE_BUILDER.DESIGNER.THEME.DESIGN.CREATE") }}
          </VcButton>
        </div>
      </div>
    </template>

    <ul
      v-if="design.actionErrors.value"
      class="pd-design-choice__errors"
      role="alert"
    >
      <li
        v-for="(error, index) in design.actionErrors.value.length ? design.actionErrors.value : [$t('SITE_BUILDER.DESIGNER.THEME.DESIGN.ACTION_FAILED')]"
        :key="index"
      >
        {{ error }}
      </li>
    </ul>
  </div>
</template>

<script setup lang="ts">
import { computed, ref, watch } from "vue";
import { useI18n } from "vue-i18n";
import { usePopup } from "@vc-shell/framework";
import { VcButton, VcHint, VcInput, VcSelect } from "@vc-shell/framework/ui";
import { designLabel, effectiveDesign, isOwnDesign } from "../themeDesign";
import DesignScene from "./DesignScene.vue";
import type { ThemeDesignState } from "../useThemeDesign";
import type { DesignScenes } from "../useDesignScenes";

const props = defineProps<{
  /** The theme's design, whose storefront offers built-in designs to choose from. */
  design: ThemeDesignState;
  /** Draws each design's small scene; without it the designs show by name only. */
  scenes?: DesignScenes;
}>();

// as the server's limit of a design's name
const TITLE_MAX_LENGTH = 60;

const { t } = useI18n({ useScope: "global" });
const { showConfirmation } = usePopup();

const current = computed(() => props.design.design.value);
const designs = computed(() => props.design.designs.value);
// none: the storefront's default shows, which may be any of its designs
const shown = computed(() => effectiveDesign(current.value));

const options = computed(() => [
  ...designs.value.map((name) => ({ name, label: designLabel(name), own: false })),
  ...(current.value?.theme ? [{ name: current.value.theme, label: designLabel(current.value.theme, current.value), own: true }] : []),
]);

const baseOptions = computed(() => designs.value.map((name) => ({ value: name, label: designLabel(name) })));
const base = ref<string>();
const title = ref<string>();
// a new design starts from the built-in one the store shows, unless the owner picked another
watch(
  [shown, designs],
  () => {
    if (base.value && designs.value.includes(base.value)) return;
    base.value = shown.value && !isOwnDesign(shown.value) && designs.value.includes(shown.value) ? shown.value : designs.value[0];
  },
  { immediate: true },
);
const trimmed = computed(() => title.value?.trim() ?? "");
const canCreate = computed(() => !!base.value && !!trimmed.value && trimmed.value.length <= TITLE_MAX_LENGTH && !props.design.acting.value);

function choose(name: string) {
  if (name !== shown.value) void props.design.choose(name);
}

async function create() {
  if (!canCreate.value || !base.value) return;
  if (await props.design.create(base.value, trimmed.value)) title.value = undefined;
}

async function remove() {
  const theme = current.value?.theme;
  if (!theme) return;
  const name = designLabel(theme, current.value);
  if (!(await showConfirmation(t("SITE_BUILDER.DESIGNER.THEME.DESIGN.CONFIRM_DELETE", { name })))) return;
  await props.design.remove();
}
</script>

<style lang="scss" scoped>
.pd-design-choice {
  display: flex;
  flex-direction: column;
  gap: 12px;

  &__options {
    display: flex;
    flex-direction: column;
    gap: 8px;
  }

  &__card {
    display: flex;
    flex-direction: column;
    gap: 4px;
  }

  &__option {
    display: flex;
    align-items: center;
    gap: 8px;
    padding: 8px 10px;
    border: 1px solid var(--neutrals-200);
    border-radius: 8px;
    background: transparent;
    color: var(--neutrals-900);
    text-align: start;
    cursor: pointer;

    &:disabled {
      cursor: default;
    }

    &--on {
      border-color: var(--primary-500);
      box-shadow: inset 0 0 0 1px var(--primary-500);
    }
  }

  &__name {
    flex: 1;
    min-width: 0;
    font-weight: 600;
    overflow-wrap: anywhere;
  }

  &__kind {
    color: var(--neutrals-500);
    font-size: 12px;
  }

  &__box {
    display: flex;
    flex-direction: column;
    gap: 8px;
    padding: 8px;
    border: 1px solid var(--neutrals-200);
    border-radius: 8px;
  }

  &__subtitle {
    font-weight: 600;
    color: var(--neutrals-900);
  }

  &__actions {
    display: flex;
    gap: 8px;
  }

  &__errors {
    display: flex;
    flex-direction: column;
    gap: 4px;
    margin: 0;
    padding: 0;
    color: var(--danger-600);
    font-size: 13px;
    list-style: none;
    overflow-wrap: anywhere;
  }
}
</style>
