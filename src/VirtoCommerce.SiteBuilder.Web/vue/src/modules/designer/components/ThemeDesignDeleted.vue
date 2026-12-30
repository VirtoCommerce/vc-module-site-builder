<template>
  <div class="pd-design-deleted">
    <button
      type="button"
      class="pd-design-deleted__toggle"
      :aria-expanded="shown"
      :aria-controls="`${id}-list`"
      :aria-describedby="warnings.length ? `${id}-warnings` : undefined"
      data-design-deleted
      @click="shown = !shown"
    >
      <VcIcon
        v-if="warnings.length"
        icon="lucide-triangle-alert"
        size="s"
        class="pd-design-deleted__alert"
      />
      <span class="pd-design-deleted__title">
        {{ $t("SITE_BUILDER.DESIGNER.THEME.DESIGN.DELETED_LIST", { count: deleted.length }) }}
      </span>
      <VcIcon
        icon="lucide-chevron-down"
        size="s"
        class="pd-design-deleted__chevron"
      />
    </button>
    <div
      v-if="warnings.length"
      :id="`${id}-warnings`"
      class="pd-design-deleted__warnings"
      data-design-warnings
    >
      <p
        v-for="warning in warnings"
        :key="warning"
        class="pd-design-deleted__warning"
      >
        {{ warning }}
      </p>
    </div>
    <ul
      v-show="shown"
      :id="`${id}-list`"
      class="pd-design-deleted__list"
    >
      <li
        v-for="item in deleted"
        :key="item.name"
        class="pd-design-deleted__item"
        :data-design-deleted-item="item.name"
      >
        <span
          class="pd-design-deleted__name"
          :title="item.label"
        >
          {{ item.label }}
        </span>
        <VcButton
          v-if="design.maySave"
          size="sm"
          variant="secondary"
          :aria-label="`${$t('SITE_BUILDER.DESIGNER.THEME.DESIGN.RESTORE')}: ${item.label}`"
          :disabled="design.acting.value"
          data-design-restore
          @click="restore(item.name)"
        >
          {{ $t("SITE_BUILDER.DESIGNER.THEME.DESIGN.RESTORE") }}
        </VcButton>
      </li>
    </ul>
  </div>
</template>

<script setup lang="ts">
import { computed, ref, useId } from "vue";
import { useI18n } from "vue-i18n";
import { VcButton, VcIcon } from "@vc-shell/framework/ui";
import { replacedDesigns } from "../themeDesign";
import type { ThemeDesignState } from "../useThemeDesign";

const props = defineProps<{
  design: ThemeDesignState;
  /** Brings a deleted design back. */
  restore: (name: string) => Promise<boolean>;
}>();

const { t } = useI18n({ useScope: "global" });

const id = useId();
const shown = ref(false);

const deleted = computed(() =>
  (props.design.list.value?.designs ?? []).filter((x) => x.deleted).map((x) => ({ name: x.name, label: props.design.label(x.name) })),
);

const warnings = computed(() => {
  const store = props.design.choice.value;
  return replacedDesigns(props.design.list.value).map((replaced) => {
    const name = props.design.label(replaced);
    return store
      ? t("SITE_BUILDER.DESIGNER.THEME.DESIGN.DELETED_WARNING", { name, store: props.design.label(store) })
      : t("SITE_BUILDER.DESIGNER.THEME.DESIGN.DELETED_WARNING_DEFAULT", { name });
  });
});
</script>

<style lang="scss" scoped>
.pd-design-deleted {
  margin-top: 8px;

  &__toggle {
    display: flex;
    align-items: center;
    gap: 8px;
    width: 100%;
    min-height: 32px;
    padding: 4px;
    border: 0;
    border-radius: 4px;
    background: transparent;
    color: var(--neutrals-900);
    text-align: start;
    cursor: pointer;
  }

  &__title {
    min-width: 0;
    font-weight: 600;
    overflow-wrap: anywhere;
  }

  &__chevron {
    margin-inline-start: auto;
    color: var(--neutrals-500);

    .pd-design-deleted__toggle[aria-expanded="true"] & {
      transform: rotate(180deg);
    }
  }

  &__alert {
    color: var(--warning-600);
  }

  &__warnings {
    display: flex;
    flex-direction: column;
    gap: 4px;
    padding: 4px 8px;
    border-radius: 8px;
    background: var(--warning-50);
    color: var(--warning-700);
    font-size: 12px;
    overflow-wrap: anywhere;
  }

  &__warning {
    margin: 0;
  }

  &__list {
    display: flex;
    flex-direction: column;
    gap: 4px;
    // seven rows and half of the eighth, which shows that there are more
    max-height: 242px;
    margin: 0;
    padding: 4px;
    overflow-y: auto;
    list-style: none;

    // styled, the bar stays in sight where the system hides an idle one
    &::-webkit-scrollbar {
      width: 6px;
    }

    &::-webkit-scrollbar-track {
      border-radius: 3px;
      background: var(--neutrals-100);
    }

    &::-webkit-scrollbar-thumb {
      border-radius: 3px;
      background: var(--neutrals-400);
    }

    @supports not selector(::-webkit-scrollbar) {
      scrollbar-width: thin;
    }
  }

  &__item {
    display: flex;
    flex-shrink: 0;
    align-items: center;
    justify-content: space-between;
    gap: 8px;
    height: 28px;
  }

  &__name {
    min-width: 0;
    overflow: hidden;
    text-overflow: ellipsis;
    white-space: nowrap;
  }
}
</style>
