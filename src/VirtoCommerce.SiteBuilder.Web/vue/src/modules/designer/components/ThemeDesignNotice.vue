<template>
  <div
    :class="{ 'pd-design-notice': notice }"
    :data-design-notice="notice ? '' : undefined"
    data-design-notices
    @mouseenter="hold('pointer', true)"
    @mouseleave="hold('pointer', false)"
    @focusin="hold('focus', true)"
    @focusout="hold('focus', false)"
  >
    <!-- always there, so that a screen reader hears the line put into it -->
    <span
      role="status"
      class="pd-design-notice__text"
    >
      {{ notice ? $t("SITE_BUILDER.DESIGNER.THEME.DESIGN.DELETED_NOTICE", { name: notice }) : "" }}
    </span>
    <VcButton
      v-if="removed && notice"
      size="sm"
      variant="secondary"
      :disabled="design.acting.value"
      data-design-undo
      @click="undo(removed)"
    >
      {{ $t("SITE_BUILDER.DESIGNER.UNDO") }}
    </VcButton>
  </div>
</template>

<script setup lang="ts">
import { computed, onBeforeUnmount, watch } from "vue";
import { VcButton } from "@vc-shell/framework/ui";
import type { ThemeDesignState } from "../useThemeDesign";

const props = defineProps<{
  design: ThemeDesignState;
  /** Brings a deleted design back; false when that was refused. */
  restore: (name: string) => Promise<boolean>;
}>();

/** The design just deleted, whose line shows until its time is up. */
const removed = defineModel<string>();

// how long the line stays with its Undo
const NOTICE_MS = 8000;

const notice = computed(() => {
  const name = removed.value;
  return name && props.design.list.value?.designs.some((x) => x.name === name && x.deleted) ? props.design.label(name) : undefined;
});
const holds = new Set<"pointer" | "focus">();
let timer: ReturnType<typeof setTimeout> | undefined;

function startTimer() {
  clearTimeout(timer);
  if (removed.value && !holds.size) timer = setTimeout(() => (removed.value = undefined), NOTICE_MS);
}

// the line waits for as long as the pointer or the focus is on it
function hold(by: "pointer" | "focus", on: boolean) {
  if (on) holds.add(by);
  else holds.delete(by);
  startTimer();
}

watch([removed, () => !!notice.value], ([, shown], [, wasShown]) => {
  // brought back elsewhere, as from the list of the deleted ones
  if (wasShown && !shown) removed.value = undefined;
  holds.clear();
  startTimer();
});
onBeforeUnmount(() => clearTimeout(timer));

async function undo(name: string) {
  clearTimeout(timer);
  if (await props.restore(name)) removed.value = undefined;
  else startTimer();
}
</script>

<style lang="scss" scoped>
.pd-design-notice {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  justify-content: space-between;
  gap: 4px 8px;
  margin-top: 8px;
  padding: 4px 8px;
  border-radius: 8px;
  background: var(--neutrals-100);

  &__text {
    min-width: 0;
    font-weight: 600;
    overflow-wrap: anywhere;
  }
}
</style>
