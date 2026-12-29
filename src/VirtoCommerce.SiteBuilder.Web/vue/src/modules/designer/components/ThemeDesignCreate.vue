<template>
  <div
    class="pd-design-create"
    data-design-create
  >
    <span class="pd-design-create__subtitle">{{ $t("SITE_BUILDER.DESIGNER.THEME.DESIGN.CREATE_TITLE") }}</span>
    <VcHint v-if="design.full.value">{{ $t("SITE_BUILDER.DESIGNER.THEME.DESIGN.LIMIT_REACHED", { limit: design.list.value?.limit }) }}</VcHint>
    <template v-else>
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
        :maxlength="TITLE_MAX_LENGTH"
        size="small"
        data-design-name
        @keydown.enter="(e: KeyboardEvent) => !e.isComposing && create()"
      />
      <div class="pd-design-create__actions">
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
    </template>
  </div>
</template>

<script setup lang="ts">
import { computed, ref, watch } from "vue";
import { VcButton, VcHint, VcInput, VcSelect } from "@vc-shell/framework/ui";
import { TITLE_MAX_LENGTH, designLabel, isOwnDesign } from "../themeDesign";
import type { ThemeDesignState } from "../useThemeDesign";

const props = defineProps<{ design: ThemeDesignState }>();

const baseOptions = computed(() => props.design.designs.value.map((name) => ({ value: name, label: designLabel(name) })));
const base = ref<string>();
const title = ref<string>();
// a new design starts from the built-in one open or the store shows, unless the owner picked another
watch(
  [() => props.design.opened.value, () => props.design.designs.value],
  ([opened]) => {
    if (base.value && props.design.designs.value.includes(base.value)) return;
    const shown = [opened, props.design.choice.value].find((x) => !!x && !isOwnDesign(x) && props.design.designs.value.includes(x));
    base.value = shown ?? props.design.designs.value[0];
  },
  { immediate: true },
);
const trimmed = computed(() => title.value?.trim() ?? "");
const canCreate = computed(() => !!base.value && !!trimmed.value && trimmed.value.length <= TITLE_MAX_LENGTH && !props.design.acting.value);

async function create() {
  if (!canCreate.value || !base.value) return;
  if (await props.design.create(base.value, trimmed.value)) title.value = undefined;
}
</script>

<style lang="scss" scoped>
.pd-design-create {
  display: flex;
  flex-direction: column;
  gap: 8px;
  padding: 8px;
  border: 1px solid var(--neutrals-200);
  border-radius: 8px;

  &__subtitle {
    font-weight: 600;
    color: var(--neutrals-900);
  }

  &__actions {
    display: flex;
    flex-wrap: wrap;
    gap: 4px;
  }
}
</style>
