<template>
  <div
    ref="bar"
    class="pd-design-viewing"
    :class="{ 'pd-design-viewing--empty': !text }"
    :tabindex="text ? -1 : undefined"
    :data-design-viewing="text ? '' : undefined"
    @blur="using = false"
  >
    <!-- always there, so that a screen reader hears the line put into it -->
    <span role="status">{{ text }}</span>
    <VcButton
      v-if="viewing && design.maySave"
      size="xs"
      :disabled="design.acting.value"
      @click="use"
    >
      {{ $t("SITE_BUILDER.DESIGNER.THEME.DESIGN.USE_FOR_STORE") }}
    </VcButton>
  </div>
</template>

<script setup lang="ts">
import { computed, nextTick, ref } from "vue";
import { useI18n } from "vue-i18n";
import { notification } from "@vc-shell/framework";
import { VcButton } from "@vc-shell/framework/ui";
import type { ThemeDesignState } from "../useThemeDesign";

const props = defineProps<{
  design: ThemeDesignState;
  /** The preview shows a version of the history, not a design. */
  versionShown?: boolean;
}>();

const { t } = useI18n({ useScope: "global" });

// The design open is not the one the store shows: the preview is not what a publication puts live.
const viewing = computed(() => {
  const opened = props.design.opened.value;
  const choice = props.design.choice.value;
  if (props.versionShown || !props.design.list.value || !opened || opened === choice) return undefined;
  return choice
    ? t("SITE_BUILDER.DESIGNER.THEME.DESIGN.VIEWING", { name: props.design.label(opened), store: props.design.label(choice) })
    : t("SITE_BUILDER.DESIGNER.THEME.DESIGN.VIEWING_DEFAULT", { name: props.design.label(opened) });
});

// The button goes once the store takes the design: the bar stays to say so and hold the focus, until that moves on.
const using = ref(false);
const bar = ref<HTMLElement>();
const used = computed(() => {
  const choice = props.design.choice.value;
  return using.value && !viewing.value && choice ? t("SITE_BUILDER.DESIGNER.THEME.DESIGN.STORE_DESIGN_NAME", { name: props.design.label(choice) }) : undefined;
});
const text = computed(() => viewing.value ?? used.value);

async function use() {
  const opened = props.design.opened.value;
  if (!opened) return;
  using.value = true;
  if (!(await props.design.choose(opened))) {
    using.value = false;
    // the Theme tab lists the errors, and this bar is shown without it too
    const errors = props.design.actionErrors.value;
    if (errors) notification.error(errors.join(" ") || t("SITE_BUILDER.DESIGNER.THEME.DESIGN.ACTION_FAILED"));
    return;
  }
  await nextTick();
  bar.value?.focus();
}
</script>

<style lang="scss" scoped>
// a line of its own under the canvas bar's controls, right above the preview
.pd-design-viewing {
  flex: 1 0 100%;
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: 8px;
  margin: 0;
  padding: 6px 12px;
  border-radius: 8px;
  background: var(--info-50);
  color: var(--info-700);
  font-size: 13px;

  // out of the bar's flow, where it would take a line
  &--empty {
    position: absolute;
    padding: 0;
  }
}
</style>
