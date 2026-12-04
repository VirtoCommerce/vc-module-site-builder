<template>
  <ul
    ref="list"
    class="pd-tree__list"
  >
    <li
      v-for="section in sections"
      :key="section.id"
      class="pd-tree__item"
    >
      <div
        class="pd-tree__row"
        :class="{
          'pd-tree__row--selected': isSelected(section.id),
          'pd-tree__row--hovered': designer.hovered.value === section.id,
          'pd-tree__row--hidden': section.hidden,
        }"
        role="button"
        tabindex="0"
        @click="select({ kind: 'section', id: section.id })"
        @keydown.enter.self="select({ kind: 'section', id: section.id })"
        @mouseenter="emit('hover', section.id)"
        @mouseleave="emit('hover', null)"
      >
        <input
          v-if="selecting"
          type="checkbox"
          class="pd-tree__check"
          :checked="designer.checked.value.includes(section.id)"
          :aria-label="sectionName(section)"
          @click.stop
          @change="designer.toggleChecked(section.id)"
        />
        <span
          v-else
          class="pd-tree__handle"
          :title="$t('SITE_BUILDER.DESIGNER.DRAG')"
        >
          <VcIcon
            icon="lucide-grip-vertical"
            size="s"
          />
        </span>
        <button
          v-if="canHoldBlocks(section)"
          type="button"
          class="pd-tree__toggle"
          :aria-expanded="expanded.has(section.id)"
          :aria-label="$t('SITE_BUILDER.DESIGNER.BLOCKS')"
          @click.stop="toggle(section.id)"
        >
          <VcIcon
            icon="lucide-chevron-right"
            size="xs"
            :class="{ 'pd-tree__chevron--open': expanded.has(section.id) }"
          />
        </button>
        <VcIcon
          :icon="isComponentRef(section) ? 'lucide-link' : iconOf(designer.sectionSchema(section.type))"
          size="s"
          class="pd-tree__icon"
        />
        <span
          class="pd-tree__name"
          :title="sectionName(section)"
          >{{ sectionName(section) }}</span
        >
        <span
          v-if="gapOf(section)"
          class="pd-tree__badge pd-tree__badge--with-icon"
          :class="gapOf(section) === 'missing' ? 'pd-tree__badge--missing' : 'pd-tree__badge--warning'"
          :title="gapHint(section)"
        >
          <VcIcon
            :icon="GAP_BADGES[gapOf(section)!].icon"
            size="xs"
          />
          <span class="pd-tree__badge-label">{{ $t(GAP_BADGES[gapOf(section)!].label) }}</span>
          <span class="tw-sr-only">{{ gapHint(section) }}</span>
        </span>
        <span
          v-if="isComponentRef(section)"
          class="pd-tree__badge"
          :class="{ 'pd-tree__badge--missing': designer.components.get(section.componentRef) === null }"
          >{{ $t(designer.components.get(section.componentRef) === null ? "SITE_BUILDER.DESIGNER.MISSING" : "SITE_BUILDER.DESIGNER.SHARED") }}</span
        >
        <button
          v-else
          type="button"
          class="pd-tree__eye"
          :disabled="designer.isMainShown(section.id) || typeLocked(section)"
          :aria-label="$t(section.hidden ? 'SITE_BUILDER.DESIGNER.SHOW' : 'SITE_BUILDER.DESIGNER.HIDE')"
          :title="
            typeLocked(section)
              ? $t('SITE_BUILDER.DESIGNER.NOT_IN_STOREFRONT_LOCKED')
              : $t(designer.isMainShown(section.id) ? 'SITE_BUILDER.DESIGNER.MAIN_SECTION.LOCKED' : section.hidden ? 'SITE_BUILDER.DESIGNER.SHOW' : 'SITE_BUILDER.DESIGNER.HIDE')
          "
          @click.stop="designer.toggleHidden({ kind: 'section', id: section.id })"
        >
          <VcIcon
            :icon="section.hidden ? 'lucide-eye-off' : 'lucide-eye'"
            size="s"
          />
        </button>
      </div>

      <ul
        v-if="canHoldBlocks(section) && expanded.has(section.id)"
        class="pd-tree__blocks"
      >
        <li
          v-for="block in section.blocks ?? []"
          :key="block.id"
        >
          <div
            class="pd-tree__row pd-tree__row--block"
            :class="{
              'pd-tree__row--selected': isSelected(block.id),
              'pd-tree__row--hidden': block.hidden,
            }"
            role="button"
            tabindex="0"
            @click="select({ kind: 'block', sectionId: section.id, id: block.id })"
            @keydown.enter.self="select({ kind: 'block', sectionId: section.id, id: block.id })"
          >
            <VcIcon
              :icon="iconOf(designer.blockSchema(block.type))"
              size="s"
              class="pd-tree__icon"
            />
            <span class="pd-tree__name">{{ itemTitle(block, designer.blockSchema(block.type), designer.languages.value.default) }}</span>
            <button
              type="button"
              class="pd-tree__eye"
              :aria-label="$t('SITE_BUILDER.DESIGNER.REMOVE_BLOCK')"
              :title="$t('SITE_BUILDER.DESIGNER.REMOVE_BLOCK')"
              @click.stop="designer.remove({ kind: 'block', sectionId: section.id, id: block.id })"
            >
              <VcIcon
                icon="lucide-trash-2"
                size="s"
              />
            </button>
            <button
              type="button"
              class="pd-tree__eye"
              :disabled="blockTypeLocked(section, block)"
              :aria-label="$t(block.hidden ? 'SITE_BUILDER.DESIGNER.SHOW' : 'SITE_BUILDER.DESIGNER.HIDE')"
              :title="blockTypeLocked(section, block) ? $t('SITE_BUILDER.DESIGNER.NOT_IN_STOREFRONT_LOCKED') : undefined"
              @click.stop="designer.toggleHidden({ kind: 'block', sectionId: section.id, id: block.id })"
            >
              <VcIcon
                :icon="block.hidden ? 'lucide-eye-off' : 'lucide-eye'"
                size="s"
              />
            </button>
          </div>
        </li>
        <li>
          <VcDropdown
            :model-value="blockMenu === section.id"
            :items="blockTypes(section)"
            :floating="true"
            placement="bottom-start"
            @update:model-value="(open: boolean) => (blockMenu = open ? section.id : undefined)"
            @item-click="(x: { type: string }) => addBlock(section.id, x.type)"
          >
            <template #trigger="{ isActive, toggle: open }">
              <button
                type="button"
                class="pd-tree__add pd-tree__add--block"
                :aria-expanded="isActive"
                @click="open"
              >
                <VcIcon
                  icon="lucide-circle-plus"
                  size="s"
                />
                {{ $t("SITE_BUILDER.DESIGNER.ADD_BLOCK") }}
              </button>
            </template>
            <template #item="{ item }">
              <span class="pd-tree__menu-item">
                <VcIcon
                  :icon="iconOf(item.schema)"
                  size="s"
                />
                {{ item.schema.name ?? item.type }}
              </span>
            </template>
          </VcDropdown>
        </li>
      </ul>
    </li>
  </ul>
</template>

<script setup lang="ts">
import { nextTick, reactive, ref, useTemplateRef, watch } from "vue";
import { useI18n } from "vue-i18n";
import { useSortable } from "@vueuse/integrations/useSortable";
import { VcDropdown, VcIcon } from "@vc-shell/framework/ui";
import type { Item, Selection } from "../types";
import type { Designer } from "../useDesigner";
import { iconOf, itemTitle } from "../schema";
import { isComponentRef } from "../document";
import type { SectionGap } from "../customSections";

const props = defineProps<{
  designer: Designer;
  sections: Item[];
  offset: number;
  selecting?: boolean;
}>();
const emit = defineEmits<{ hover: [sectionId: string | null] }>();

const { t } = useI18n({ useScope: "global" });
const blockMenu = ref<string>();
const expanded = reactive(new Set<string>());

const sectionName = (section: Item) =>
  isComponentRef(section)
    ? (props.designer.components.get(section.componentRef)?.name ?? t("SITE_BUILDER.DESIGNER.SHARED_COMPONENT"))
    : itemTitle(section, props.designer.sectionSchema(section.type), props.designer.languages.value.default);
// A narrow tree shows only the icon, so each gap has its own.
const GAP_BADGES: Record<SectionGap, { icon: string; label: string; hint: string }> = {
  missing: { icon: "lucide-circle-x", label: "SITE_BUILDER.DESIGNER.CUSTOM_SECTION_MISSING", hint: "SITE_BUILDER.DESIGNER.CUSTOM_SECTION_MISSING_HINT" },
  unpublished: { icon: "lucide-clock", label: "SITE_BUILDER.DESIGNER.CUSTOM_SECTION_UNPUBLISHED", hint: "SITE_BUILDER.DESIGNER.CUSTOM_SECTION_UNPUBLISHED_HINT" },
  notInStorefront: { icon: "lucide-unplug", label: "SITE_BUILDER.DESIGNER.SECTION_NOT_IN_STOREFRONT", hint: "SITE_BUILDER.DESIGNER.SECTION_NOT_IN_STOREFRONT_HINT" },
};
// The storefront shows nothing for such a section, while the preview shows a draft's type.
const gapOf = (section: Item) => (isComponentRef(section) ? undefined : props.designer.sectionGap(section.type));
const gapHint = (section: Item) =>
  t(GAP_BADGES[gapOf(section)!].hint, {
    name: props.designer.sectionSchema(section.type)?.name ?? section.type,
  });
const typeLocked = (section: Item) => props.designer.inThemeFile(section) && props.designer.isSectionNotInStorefront(section);
const blockTypeLocked = (section: Item, block: Pick<Item, "type">) => props.designer.inThemeFile(section) && props.designer.isBlockNotInStorefront(block);
const isSelected = (id: string) => {
  const sel = props.designer.selection.value;
  return !!sel && sel.kind !== "page" && sel.id === id;
};
const canHoldBlocks = (section: Item) => !isComponentRef(section) && !!props.designer.sectionSchema(section.type)?.blocks?.length;
const blockTypes = (section: Item) =>
  (props.designer.sectionSchema(section.type)?.blocks ?? [])
    .map((type) => ({ type, schema: props.designer.blockSchema(type) ?? { name: type } }))
    .filter((x) => !x.schema.hidden && !blockTypeLocked(section, x));

// The menu stays open on its own and would cover the rows below.
function addBlock(sectionId: string, type: string) {
  blockMenu.value = undefined;
  props.designer.addBlock(sectionId, type);
}

function toggle(id: string) {
  if (expanded.has(id)) expanded.delete(id);
  else expanded.add(id);
}

function select(sel: Selection) {
  props.designer.selection.value = sel;
}

watch(
  () => props.designer.selection.value,
  (sel) => {
    if (sel?.kind === "block" && props.sections.some((x) => x.id === sel.sectionId)) expanded.add(sel.sectionId);
  },
);

// Sortable moves the DOM but the document is the source of truth, so put the DOM back and move the data.
const list = useTemplateRef<HTMLElement>("list");
useSortable(list, [], {
  handle: ".pd-tree__handle",
  animation: 150,
  onUpdate: (e: { oldIndex?: number; newIndex?: number; item: HTMLElement; from: HTMLElement }) => {
    if (e.oldIndex == null || e.newIndex == null) return;
    const { oldIndex, newIndex, item, from } = e;
    from.removeChild(item);
    from.insertBefore(item, from.children[oldIndex] ?? null);
    nextTick(() => props.designer.moveSection(props.offset + oldIndex, props.offset + newIndex));
  },
});
</script>
