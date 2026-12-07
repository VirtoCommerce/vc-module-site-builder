<template>
  <VcDropdown
    v-model="menuOpen"
    class="pd-add-block"
    :items="types"
    :aria-label="$t('SITE_BUILDER.DESIGNER.ADD_BLOCK')"
    floating
    close-on-select
    placement="bottom-start"
    @item-click="add"
  >
    <template #trigger="trigger">
      <slot v-bind="trigger" />
    </template>
    <template #item="{ item }">
      <span class="pd-add-block__item">
        <VcIcon
          :icon="iconOf(item.schema)"
          size="s"
        />
        {{ item.schema.name ?? item.type }}
      </span>
    </template>
  </VcDropdown>
</template>

<script setup lang="ts">
import { computed, ref } from "vue";
import { VcDropdown, VcIcon } from "@vc-shell/framework/ui";
import type { Item } from "../types";
import type { Designer } from "../useDesigner";
import { iconOf } from "../schema";

const props = defineProps<{ designer: Designer; section: Item }>();
defineSlots<{
  default(props: { isActive: boolean; toggle: () => void; open: () => void; close: () => void; panelId: string }): unknown;
}>();

const menuOpen = ref(false);
const types = computed(() => props.designer.blockTypes(props.section));

function add(item: { type: string }) {
  props.designer.addBlock(props.section.id, item.type);
}
</script>

<style lang="scss" scoped>
.pd-add-block__item {
  display: flex;
  align-items: center;
  gap: 8px;
}
</style>
