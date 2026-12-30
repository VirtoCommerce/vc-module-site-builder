<template>
  <div
    ref="root"
    class="pd-design-choice"
  >
    <div class="pd-design-choice__gallery">
      <div
        v-if="storeDesign || showsDefault || candidate"
        class="pd-design-choice__bar"
        tabindex="-1"
        data-design-bar
      >
        <div role="status">
          <span
            v-if="storeDesign"
            class="pd-design-choice__line"
            :title="storeDesign"
            data-design-store
          >
            {{ storeDesign }}
          </span>
          <VcHint
            v-else-if="showsDefault"
            data-design-default
          >
            {{ $t("SITE_BUILDER.DESIGNER.THEME.DESIGN.DEFAULT") }}
          </VcHint>
        </div>
        <VcButton
          v-if="design.mayChooseDefault.value"
          size="sm"
          variant="secondary"
          class="pd-design-choice__use"
          :disabled="design.acting.value"
          data-design-use-default
          @click="use()"
        >
          <span class="pd-design-choice__use-label">{{ $t("SITE_BUILDER.DESIGNER.THEME.DESIGN.USE_DEFAULT") }}</span>
        </VcButton>
        <div
          v-if="candidate"
          class="pd-design-choice__candidate"
        >
          <span class="pd-design-choice__candidate-text">
            <span class="pd-design-choice__candidate-label">{{ $t("SITE_BUILDER.DESIGNER.HISTORY.PREVIEWING") }}</span>
            <span
              class="pd-design-choice__candidate-name"
              :title="candidate.label"
            >
              {{ candidate.label }}
            </span>
          </span>
          <VcButton
            size="sm"
            class="pd-design-choice__use"
            :aria-label="`${$t('SITE_BUILDER.DESIGNER.THEME.DESIGN.USE_FOR_STORE')}: ${candidate.label}`"
            :disabled="design.acting.value"
            data-design-use
            @click="use(candidate.name)"
          >
            <span class="pd-design-choice__use-label">{{ $t("SITE_BUILDER.DESIGNER.THEME.DESIGN.USE_FOR_STORE") }}</span>
          </VcButton>
        </div>
      </div>
      <ul
        class="pd-design-choice__cards"
        :aria-label="$t('SITE_BUILDER.DESIGNER.THEME.DESIGN.GALLERY')"
      >
        <ThemeDesignCard
          v-for="card in cards"
          :key="card.name"
          :card="card"
          :design="design"
          :scenes="scenes"
          @open="open(card.name)"
          @remove="remove(card.name)"
        />
      </ul>

      <ThemeDesignNotice
        v-model="removed"
        :design="design"
        :restore="restore"
      />

      <ThemeDesignDeleted
        v-if="hasDeleted"
        :design="design"
        :restore="restore"
      />
    </div>
    <VcHint v-if="!design.maySave">{{ $t("SITE_BUILDER.DESIGNER.THEME.DESIGN.READ_ONLY") }}</VcHint>

    <ThemeDesignCreate
      v-if="design.maySave && builtIns.length"
      :design="design"
    />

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
import { computed, nextTick, ref } from "vue";
import { useI18n } from "vue-i18n";
import { VcButton, VcHint } from "@vc-shell/framework/ui";
import { replacedDesigns } from "../themeDesign";
import ThemeDesignCard from "./ThemeDesignCard.vue";
import ThemeDesignCreate from "./ThemeDesignCreate.vue";
import ThemeDesignDeleted from "./ThemeDesignDeleted.vue";
import ThemeDesignNotice from "./ThemeDesignNotice.vue";
import type { DesignCard, ThemeDesignSummary } from "../themeDesign";
import type { ThemeDesignState } from "../useThemeDesign";
import type { DesignScenes } from "../useDesignScenes";

const props = defineProps<{
  /** The theme's designs and the one open, with the storefront's built-in designs, if it offers any. */
  design: ThemeDesignState;
  /** Draws each design's small scene; without it the designs show by name only. */
  scenes?: DesignScenes;
}>();

const emit = defineEmits<{
  /** The owner opens a design: the preview is to show it and the Theme tab to edit it. */
  open: [name: string];
}>();

const { t } = useI18n({ useScope: "global" });

const builtIns = computed(() => props.design.designs.value);
const owns = computed(() => props.design.list.value?.designs ?? []);

const cards = computed<DesignCard[]>(() => {
  const list = props.design.list.value;
  const opened = props.design.opened.value;
  const card = (name: string, own?: ThemeDesignSummary): DesignCard => {
    const store = name === list?.choice.draft;
    const broken = own?.status === "broken";
    const changed = own?.status === "new" || own?.status === "changed";
    return {
      name,
      label: props.design.label(name),
      own: !!own,
      open: name === opened,
      broken,
      isLive: !!own?.isLive,
      canUndoDelete: !!own?.canUndoDelete,
      markers: [
        ...(store ? ["store" as const] : []),
        ...(name === list?.choice.live ? ["live" as const] : []),
        ...(changed ? ["changes" as const] : []),
      ],
    };
  };
  return [
    ...builtIns.value.map((name) => card(name)),
    ...owns.value.filter((x) => !x.deleted).map((x) => card(x.name, x)),
  ];
});

const storeDesign = computed(() => {
  const store = props.design.choice.value;
  return store ? t("SITE_BUILDER.DESIGNER.THEME.DESIGN.STORE_DESIGN_NAME", { name: props.design.label(store) }) : undefined;
});
// the open design, when the store may take it in place of its own
const candidate = computed(() =>
  props.design.maySave ? cards.value.find((x) => x.open && !x.broken && x.name !== props.design.list.value?.choice.draft) : undefined,
);

// the open one opens again when its sources could not be read
function open(name: string) {
  const again = props.design.status.value === "unread";
  if (name !== props.design.opened.value || again) emit("open", name);
}

const root = ref<HTMLElement>();

// without a name, the storefront's default
async function use(name?: string) {
  if (!(await (name ? props.design.choose(name) : props.design.chooseDefault()))) return;
  await nextTick();
  // the button went with its focus
  if (document.activeElement && document.activeElement !== document.body) return;
  // the bar has nothing to say while a deleted design is live
  const next = root.value?.querySelector<HTMLElement>("[data-design-bar]") ?? root.value?.querySelector<HTMLElement>("[data-design-open]");
  next?.focus();
}

const hasDeleted = computed(() => owns.value.some((x) => x.deleted));
// the warning on a deleted design says the same
const showsDefault = computed(() => {
  const list = props.design.list.value;
  return !!list && !props.design.choice.value && !replacedDesigns(list).length;
});

// the design just deleted here, whose line offers to undo it
const removed = ref<string>();
async function remove(name: string) {
  if (!(await props.design.remove(name))) return;
  removed.value = name;
  await nextTick();
  // the focus went with the card; not to Undo, where it would keep the line
  if (document.activeElement && document.activeElement !== document.body) return;
  // a damaged design is not among the deleted ones
  const next = root.value?.querySelector<HTMLElement>("[data-design-deleted]") ?? root.value?.querySelector<HTMLElement>("[data-design-open]");
  next?.focus();
}

async function restore(name: string): Promise<boolean> {
  if (!(await props.design.restore(name))) return false;
  await nextTick();
  root.value?.querySelector<HTMLElement>(`[data-design-open="${name}"]`)?.focus();
  return true;
}
</script>

<style lang="scss" scoped>
.pd-design-choice {
  display: flex;
  flex-direction: column;
  gap: 12px;

  &__bar {
    display: flex;
    flex-direction: column;
    gap: 4px;
    margin-bottom: 8px;
    padding: 8px;
    border-radius: 8px;
    background: var(--neutrals-100);
  }

  &__line {
    display: block;
    overflow: hidden;
    color: var(--neutrals-900);
    text-overflow: ellipsis;
    white-space: nowrap;
  }

  &__candidate {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    gap: 4px 8px;
  }

  &__candidate-text {
    flex: 1 1 80px;
    min-width: 0;
  }

  &__candidate-label {
    display: block;
    color: var(--neutrals-600);
    font-size: 12px;
  }

  &__candidate-name {
    display: block;
    overflow: hidden;
    font-weight: 600;
    text-overflow: ellipsis;
    white-space: nowrap;
  }

  &__cards {
    display: grid;
    grid-template-columns: repeat(2, minmax(0, 1fr));
    gap: 8px;
    margin: 0;
    padding: 0;
    list-style: none;
  }

  &__use {
    --button-sm-height: auto;

    min-width: 0;
    min-height: 32px;
  }

  &__use-label {
    display: block;
    padding: 4px 0;
    text-align: center;
    white-space: normal;
    overflow-wrap: anywhere;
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
