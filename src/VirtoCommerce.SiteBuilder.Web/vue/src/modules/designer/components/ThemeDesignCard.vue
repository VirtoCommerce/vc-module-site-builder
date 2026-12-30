<template>
  <li
    ref="root"
    class="pd-design-card"
    :class="{
      'pd-design-card--open': card.open,
      'pd-design-card--broken': card.broken,
    }"
    :data-design-card="card.name"
  >
    <!-- the picture opens the design for a pointer; the name's button does for the keyboard -->
    <div
      class="pd-design-card__picture"
      @click="open"
    >
      <DesignScene
        v-if="scenes && !card.broken"
        :design="card.name"
        :scene="scenes.scene"
        :revision="scenes.revision(card.name)"
      />
      <div
        v-else
        class="pd-design-card__no-picture"
      >
        <span
          v-if="card.broken"
          :id="`${id}-broken`"
          data-design-broken
        >
          {{ $t("SITE_BUILDER.DESIGNER.THEME.DESIGN.BROKEN_MARK") }}
        </span>
      </div>
      <ul
        v-if="card.markers.length"
        :id="`${id}-markers`"
        class="pd-design-card__markers"
      >
        <li
          v-for="marker in card.markers"
          :key="marker"
          class="pd-design-card__marker"
          :class="`pd-design-card__marker--${marker}`"
          :title="$t(MARKERS[marker].label)"
          :data-design-marker="marker"
        >
          <VcIcon
            :icon="MARKERS[marker].icon"
            size="xs"
          />
          <span class="tw-sr-only">{{ $t(MARKERS[marker].label) }}</span>
        </li>
      </ul>
    </div>
    <div class="pd-design-card__row">
      <button
        type="button"
        class="pd-design-card__open"
        :title="card.own ? card.label : `${card.label} (${$t('SITE_BUILDER.DESIGNER.THEME.DESIGN.BUILT_IN')})`"
        :aria-pressed="card.open"
        :aria-describedby="describedBy"
        :disabled="card.broken"
        :data-design-open="card.name"
        @click="open"
      >
        <span class="pd-design-card__name">{{ card.label }}</span>
      </button>
      <span
        v-if="!card.own"
        :id="`${id}-kind`"
        class="tw-sr-only"
      >
        {{ $t("SITE_BUILDER.DESIGNER.THEME.DESIGN.BUILT_IN") }}
      </span>
      <VcDropdown
        v-else-if="design.maySave && !renaming"
        v-model="menuShown"
        class="pd-design-card__menu"
        :items="actions"
        :is-item-disabled="(x: OwnAction) => x.id === 'copy' && design.full.value"
        :aria-label="moreLabel"
        floating
        close-on-select
        placement="bottom-end"
        @item-click="(x: OwnAction) => act(x.id)"
        @close="(reason: string) => reason === 'escape' && focusMore()"
      >
        <template #trigger="{ isActive, toggle, panelId }">
          <VcButton
            variant="ghost"
            size="icon-sm"
            icon="lucide-ellipsis"
            :aria-label="moreLabel"
            aria-haspopup="menu"
            :aria-expanded="isActive"
            :aria-controls="isActive ? panelId : undefined"
            :disabled="design.acting.value"
            data-design-more
            @click="toggle"
          />
        </template>
        <template #item="{ item }">
          <span
            class="pd-design-card__action"
            :class="{
              'pd-design-card__action--danger': item.id === 'delete',
              'pd-design-card__action--disabled': item.id === 'copy' && design.full.value,
            }"
            :data-design-action="item.id"
          >
            <VcIcon
              :icon="item.icon"
              size="s"
            />
            {{ $t(item.label) }}
          </span>
        </template>
      </VcDropdown>
    </div>

    <div
      v-if="renaming"
      class="pd-design-card__rename"
      @keydown.esc.stop="(e: KeyboardEvent) => !e.isComposing && closeRename()"
    >
      <VcInput
        v-model="newTitle"
        :label="$t('SITE_BUILDER.DESIGNER.THEME.DESIGN.NAME')"
        :maxlength="TITLE_MAX_LENGTH"
        size="small"
        data-design-title
        @keydown.enter="(e: KeyboardEvent) => !e.isComposing && rename()"
      />
      <div class="pd-design-card__actions">
        <VcButton
          size="icon-sm"
          icon="lucide-check"
          :title="$t('SITE_BUILDER.DESIGNER.THEME.DESIGN.SAVE_NAME')"
          :aria-label="$t('SITE_BUILDER.DESIGNER.THEME.DESIGN.SAVE_NAME')"
          :disabled="!canRename"
          :loading="design.acting.value"
          data-design-rename-save
          @click="rename()"
        />
        <VcButton
          size="icon-sm"
          variant="secondary"
          icon="lucide-x"
          :title="$t('SITE_BUILDER.DESIGNER.THEME.DESIGN.CANCEL')"
          :aria-label="$t('SITE_BUILDER.DESIGNER.THEME.DESIGN.CANCEL')"
          data-design-rename-cancel
          @click="closeRename()"
        />
      </div>
    </div>
  </li>
</template>

<script setup lang="ts">
import { computed, nextTick, ref, useId } from "vue";
import { useI18n } from "vue-i18n";
import { usePopup } from "@vc-shell/framework";
import { VcButton, VcDropdown, VcIcon, VcInput } from "@vc-shell/framework/ui";
import { TITLE_MAX_LENGTH } from "../themeDesign";
import DesignScene from "./DesignScene.vue";
import type { DesignCard, DesignMarker } from "../themeDesign";
import type { ThemeDesignState } from "../useThemeDesign";
import type { DesignScenes } from "../useDesignScenes";

const props = defineProps<{
  card: DesignCard;
  design: ThemeDesignState;
  /** Draws the design's small scene; without it the design shows by name only. */
  scenes?: DesignScenes;
}>();

const emit = defineEmits<{
  open: [];
  /** The owner confirmed the deletion of the design. */
  remove: [];
}>();

const COPY_TITLE = "SITE_BUILDER.DESIGNER.THEME.DESIGN.COPY_TITLE";

const MARKERS: Record<DesignMarker, { icon: string; label: string }> = {
  store: { icon: "lucide-store", label: "SITE_BUILDER.DESIGNER.THEME.DESIGN.STORE_DESIGN" },
  live: { icon: "lucide-globe", label: "SITE_BUILDER.DESIGNER.THEME.DESIGN.LIVE" },
  changes: { icon: "lucide-pencil", label: "SITE_BUILDER.DESIGNER.THEME.DESIGN.UNPUBLISHED" },
};

interface OwnAction {
  id: "copy" | "rename" | "reset" | "delete";
  icon: string;
  label: string;
}
const ownActions: OwnAction[] = [
  { id: "copy", icon: "lucide-copy", label: "SITE_BUILDER.DESIGNER.THEME.DESIGN.DUPLICATE" },
  { id: "rename", icon: "lucide-pencil", label: "SITE_BUILDER.DESIGNER.THEME.DESIGN.RENAME" },
  { id: "delete", icon: "lucide-trash-2", label: "SITE_BUILDER.DESIGNER.THEME.DESIGN.DELETE" },
];
// a damaged design's files cannot be read, so there is nothing to copy or save
const brokenActions = ownActions.filter((x) => x.id === "delete");
const RESET: OwnAction = { id: "reset", icon: "lucide-undo-2", label: "SITE_BUILDER.DESIGNER.THEME.DESIGN.RESET_LOOK" };
const actions = computed(() => {
  if (!props.card.broken) return ownActions;
  return props.card.isLive ? [RESET, ...brokenActions] : brokenActions;
});

const { t } = useI18n({ useScope: "global" });
const { showConfirmation } = usePopup();

const id = useId();
const root = ref<HTMLElement>();
const menuShown = ref(false);

function open() {
  if (!props.card.broken) emit("open");
}

const moreLabel = computed(() => `${t("SITE_BUILDER.DESIGNER.MORE")}: ${props.card.label}`);

function focusMore() {
  root.value?.querySelector<HTMLElement>("[data-design-more]")?.focus();
}

const describedBy = computed(() => {
  const { own, broken, markers } = props.card;
  const parts = [...(own ? [] : ["kind"]), ...(broken ? ["broken"] : []), ...(markers.length ? ["markers"] : [])];
  return parts.length ? parts.map((x) => `${id}-${x}`).join(" ") : undefined;
});

const renaming = ref(false);
const newTitle = ref("");
const canRename = computed(() => {
  const value = newTitle.value.trim();
  return !!value && value.length <= TITLE_MAX_LENGTH && !props.design.acting.value;
});

async function rename() {
  if (!canRename.value) return;
  if (await props.design.rename(props.card.name, newTitle.value.trim())) await closeRename();
}

async function openRename() {
  renaming.value = true;
  newTitle.value = props.card.label;
  await nextTick();
  const input = root.value?.querySelector<HTMLInputElement>(".pd-design-card__rename input");
  input?.focus();
  input?.select();
}

// the menu's button is away while the name is edited
async function closeRename() {
  renaming.value = false;
  await nextTick();
  focusMore();
}

// the copy's title in the owner's language, the copied one's cut to leave room for the mark of a copy
function copyTitle(original: string): string {
  const room = Math.max(TITLE_MAX_LENGTH - t(COPY_TITLE, { title: "" }).length, 0);
  // an emoji the cut would halve is left out whole
  const cut = () => original.slice(0, room).replace(/[\uD800-\uDBFF]$/, "").trimEnd();
  return t(COPY_TITLE, { title: original.length > room ? cut() : original });
}

async function act(action: OwnAction["id"]) {
  const { name, label, canUndoDelete } = props.card;
  // the menu goes with its focus
  focusMore();
  if (action === "copy") {
    await props.design.copy(name, copyTitle(label));
  } else if (action === "rename") {
    await openRename();
  } else if (action === "reset") {
    if (await showConfirmation(t("SITE_BUILDER.DESIGNER.THEME.DESIGN.CONFIRM_RESET_LOOK", { name: label }))) await props.design.resetBroken(name);
  } else {
    const question = canUndoDelete ? "SITE_BUILDER.DESIGNER.THEME.DESIGN.CONFIRM_DELETE" : "SITE_BUILDER.DESIGNER.THEME.DESIGN.CONFIRM_DELETE_PERMANENT";
    if (await showConfirmation(t(question, { name: label }))) emit("remove");
  }
}
</script>

<style lang="scss" scoped>
.pd-design-card {
  display: flex;
  flex-direction: column;
  gap: 2px;
  min-width: 0;
  padding: 4px;
  border: 1px solid var(--neutrals-200);
  border-radius: 8px;

  &--open {
    border-color: var(--primary-500);
    box-shadow: inset 0 0 0 1px var(--primary-500);
  }

  &--broken {
    border-style: dashed;
  }

  &__picture {
    position: relative;
    cursor: pointer;

    .pd-design-card--broken & {
      cursor: default;
    }
  }

  // as large as a scene
  &__no-picture {
    display: flex;
    align-items: center;
    justify-content: center;
    aspect-ratio: 3 / 2;
    border-radius: 4px;
    background: var(--neutrals-100);
    color: var(--danger-700);
    font-size: 12px;
  }

  &__row {
    position: relative;
    display: flex;
    align-items: center;
    min-height: 24px;
  }

  &__open {
    flex: 1;
    min-width: 0;
    padding: 0;
    padding-inline-start: 4px;
    border: 0;
    border-radius: 4px;
    background: transparent;
    color: var(--neutrals-900);
    line-height: 24px;
    text-align: start;
    cursor: pointer;

    &:disabled {
      color: var(--neutrals-500);
      cursor: default;
    }
  }

  &__name {
    display: block;
    min-width: 0;
    overflow: hidden;
    font-size: 12px;
    font-weight: 500;
    text-overflow: ellipsis;
    white-space: nowrap;
  }

  // VcDropdown fills its row by default
  &__menu {
    flex: none;
    width: auto;
    height: auto;
  }

  &__action {
    display: flex;
    align-items: center;
    gap: 8px;

    &--danger {
      color: var(--danger-500);
    }

    &--disabled {
      color: var(--neutrals-400);
    }
  }

  &__markers {
    position: absolute;
    top: 4px;
    inset-inline-end: 4px;
    display: flex;
    gap: 2px;
    margin: 0;
    padding: 0;
    list-style: none;
  }

  &__marker {
    position: relative;
    display: flex;
    box-sizing: border-box;
    align-items: center;
    justify-content: center;
    width: 18px;
    height: 18px;
    border: 1px solid currentcolor;
    border-radius: 50%;

    &--store {
      background: var(--primary-50);
      color: var(--primary-700);
    }

    &--live {
      background: var(--success-50);
      color: var(--success-700);
    }

    &--changes {
      background: var(--warning-50);
      color: var(--warning-700);
    }
  }

  &__rename {
    display: flex;
    flex-direction: column;
    gap: 4px;
  }

  &__actions {
    display: flex;
    flex-wrap: wrap;
    gap: 4px;
  }
}
</style>
