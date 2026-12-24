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
        <div
          v-if="candidate"
          class="pd-design-choice__candidate"
        >
          <span class="pd-design-choice__candidate-text">
            <span class="pd-design-choice__candidate-label">{{ $t("SITE_BUILDER.DESIGNER.HISTORY.PREVIEWING") }}</span>
            <span
              class="pd-design-choice__name pd-design-choice__name--line"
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
        <li
          v-for="card in cards"
          :key="card.name"
          class="pd-design-choice__card"
          :class="{
            'pd-design-choice__card--open': card.open,
            'pd-design-choice__card--broken': card.broken,
          }"
          :data-design-card="card.name"
        >
          <!-- the picture opens the design for a pointer; the name's button does for the keyboard -->
          <div
            class="pd-design-choice__picture"
            @click="open(card.name)"
          >
            <DesignScene
              v-if="scenes && !card.broken"
              :design="card.name"
              :scene="scenes.scene"
              :revision="scenes.revision(card.name)"
            />
            <div
              v-else
              class="pd-design-choice__no-picture"
            >
              <span
                v-if="card.broken"
                :id="`${id}-${card.name}-broken`"
                data-design-broken
              >
                {{ $t("SITE_BUILDER.DESIGNER.THEME.DESIGN.BROKEN_MARK") }}
              </span>
            </div>
            <ul
              v-if="card.markers.length"
              :id="`${id}-${card.name}-markers`"
              class="pd-design-choice__markers"
            >
              <li
                v-for="marker in card.markers"
                :key="marker"
                class="pd-design-choice__marker"
                :class="`pd-design-choice__marker--${marker}`"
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
          <div class="pd-design-choice__row">
            <button
              type="button"
              class="pd-design-choice__open"
              :title="card.own ? card.label : `${card.label} (${$t('SITE_BUILDER.DESIGNER.THEME.DESIGN.BUILT_IN')})`"
              :aria-pressed="card.open"
              :aria-describedby="describedBy(card)"
              :disabled="card.broken"
              :data-design-open="card.name"
              @click="open(card.name)"
            >
              <span class="pd-design-choice__name pd-design-choice__name--line pd-design-choice__name--card">{{ card.label }}</span>
            </button>
            <span
              v-if="!card.own"
              :id="`${id}-${card.name}-kind`"
              class="tw-sr-only"
            >
              {{ $t("SITE_BUILDER.DESIGNER.THEME.DESIGN.BUILT_IN") }}
            </span>
            <VcDropdown
              v-else-if="design.maySave && renaming !== card.name"
              class="pd-design-choice__menu"
              :model-value="menu === card.name"
              :items="card.broken ? brokenActions : ownActions"
              :is-item-disabled="(x: OwnAction) => x.id === 'copy' && full"
              :aria-label="moreLabel(card)"
              floating
              close-on-select
              placement="bottom-end"
              @update:model-value="toggleMenu(card.name, $event)"
              @item-click="(x: OwnAction) => act(x.id, card)"
              @close="(reason: string) => reason === 'escape' && focusMore(card.name)"
            >
              <template #trigger="{ isActive, toggle, panelId }">
                <VcButton
                  variant="ghost"
                  size="icon-sm"
                  icon="lucide-ellipsis"
                  :aria-label="moreLabel(card)"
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
                  class="pd-design-choice__action"
                  :class="{
                    'pd-design-choice__action--danger': item.id === 'delete',
                    'pd-design-choice__action--disabled': item.id === 'copy' && full,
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
            v-if="renaming === card.name"
            class="pd-design-choice__rename"
          >
            <VcInput
              v-model="newTitle"
              :label="$t('SITE_BUILDER.DESIGNER.THEME.DESIGN.NAME')"
              :maxlength="TITLE_MAX_LENGTH"
              size="small"
              data-design-title
              @keydown.enter="rename(card.name)"
            />
            <div class="pd-design-choice__actions">
              <VcButton
                size="icon-sm"
                icon="lucide-check"
                :title="$t('SITE_BUILDER.DESIGNER.THEME.DESIGN.SAVE_NAME')"
                :aria-label="$t('SITE_BUILDER.DESIGNER.THEME.DESIGN.SAVE_NAME')"
                :disabled="!canRename"
                :loading="design.acting.value"
                data-design-rename-save
                @click="rename(card.name)"
              />
              <VcButton
                size="icon-sm"
                variant="secondary"
                icon="lucide-x"
                :title="$t('SITE_BUILDER.DESIGNER.THEME.DESIGN.CANCEL')"
                :aria-label="$t('SITE_BUILDER.DESIGNER.THEME.DESIGN.CANCEL')"
                data-design-rename-cancel
                @click="closeRename(card.name)"
              />
            </div>
          </div>
        </li>
      </ul>

      <!-- always there, so that a screen reader hears the line put into it -->
      <div
        role="status"
        data-design-notices
        @mouseenter="hold('pointer', true)"
        @mouseleave="hold('pointer', false)"
        @focusin="hold('focus', true)"
        @focusout="hold('focus', false)"
      >
        <div
          v-if="notice"
          class="pd-design-choice__notice"
          data-design-notice
        >
          <span class="pd-design-choice__name">{{ $t("SITE_BUILDER.DESIGNER.THEME.DESIGN.DELETED_NOTICE", { name: notice.label }) }}</span>
          <VcButton
            size="sm"
            variant="secondary"
            :disabled="design.acting.value"
            data-design-undo
            @click="undo(notice.name)"
          >
            {{ $t("SITE_BUILDER.DESIGNER.UNDO") }}
          </VcButton>
        </div>
      </div>

      <div
        v-if="deleted.length"
        class="pd-design-choice__deleted"
      >
        <button
          type="button"
          class="pd-design-choice__toggle"
          :aria-expanded="deletedShown"
          :aria-controls="`${id}-deleted`"
          :aria-describedby="warnings.length ? `${id}-warnings` : undefined"
          data-design-deleted
          @click="deletedShown = !deletedShown"
        >
          <VcIcon
            v-if="warnings.length"
            icon="lucide-triangle-alert"
            size="s"
            class="pd-design-choice__alert"
          />
          <span class="pd-design-choice__name">
            {{ $t("SITE_BUILDER.DESIGNER.THEME.DESIGN.DELETED_LIST", { count: deleted.length }) }}
          </span>
          <VcIcon
            icon="lucide-chevron-down"
            size="s"
            class="pd-design-choice__chevron"
          />
        </button>
        <div
          v-if="warnings.length"
          :id="`${id}-warnings`"
          class="pd-design-choice__warnings"
          data-design-warnings
        >
          <p
            v-for="warning in warnings"
            :key="warning"
            class="pd-design-choice__warning"
          >
            {{ warning }}
          </p>
        </div>
        <ul
          v-show="deletedShown"
          :id="`${id}-deleted`"
          class="pd-design-choice__deleted-list"
        >
          <li
            v-for="item in deleted"
            :key="item.name"
            class="pd-design-choice__deleted-item"
            :data-design-deleted-item="item.name"
          >
            <span
              class="pd-design-choice__name pd-design-choice__name--line pd-design-choice__name--deleted"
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
    </div>
    <VcHint v-if="!design.maySave">{{ $t("SITE_BUILDER.DESIGNER.THEME.DESIGN.READ_ONLY") }}</VcHint>

    <div
      v-if="design.maySave"
      class="pd-design-choice__box"
      data-design-create
    >
      <span class="pd-design-choice__subtitle">{{ $t("SITE_BUILDER.DESIGNER.THEME.DESIGN.CREATE_TITLE") }}</span>
      <VcHint v-if="full">{{ $t("SITE_BUILDER.DESIGNER.THEME.DESIGN.LIMIT_REACHED", { limit }) }}</VcHint>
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
          @keydown.enter="create"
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
      </template>
    </div>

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
import { computed, nextTick, onBeforeUnmount, ref, useId, watch } from "vue";
import { useI18n } from "vue-i18n";
import { usePopup } from "@vc-shell/framework";
import { VcButton, VcDropdown, VcHint, VcIcon, VcInput, VcSelect } from "@vc-shell/framework/ui";
import { designLabel, isOwnDesign } from "../themeDesign";
import DesignScene from "./DesignScene.vue";
import type { ThemeDesignSummary } from "../themeDesign";
import type { ThemeDesignState } from "../useThemeDesign";
import type { DesignScenes } from "../useDesignScenes";

const props = defineProps<{
  /** The theme's designs and the one open, whose storefront offers built-in designs. */
  design: ThemeDesignState;
  /** Draws each design's small scene; without it the designs show by name only. */
  scenes?: DesignScenes;
}>();

const emit = defineEmits<{
  /** The owner opens a design: the preview is to show it and the Theme tab to edit it. */
  open: [name: string];
}>();

// as the server's limit of a design's name
const TITLE_MAX_LENGTH = 60;
// how long the line of a deletion stays with its Undo
const NOTICE_MS = 8000;
const COPY_TITLE = "SITE_BUILDER.DESIGNER.THEME.DESIGN.COPY_TITLE";

type Marker = "store" | "live" | "changes";
const MARKERS: Record<Marker, { icon: string; label: string }> = {
  store: { icon: "lucide-store", label: "SITE_BUILDER.DESIGNER.THEME.DESIGN.STORE_DESIGN" },
  live: { icon: "lucide-globe", label: "SITE_BUILDER.DESIGNER.THEME.DESIGN.LIVE" },
  changes: { icon: "lucide-pencil", label: "SITE_BUILDER.DESIGNER.THEME.DESIGN.UNPUBLISHED" },
};

interface OwnAction {
  id: "copy" | "rename" | "delete";
  icon: string;
  label: string;
}
const ownActions: OwnAction[] = [
  { id: "copy", icon: "lucide-copy", label: "SITE_BUILDER.DESIGNER.THEME.DESIGN.DUPLICATE" },
  { id: "rename", icon: "lucide-pencil", label: "SITE_BUILDER.DESIGNER.THEME.DESIGN.RENAME" },
  { id: "delete", icon: "lucide-trash-2", label: "SITE_BUILDER.DESIGNER.THEME.DESIGN.DELETE" },
];
// its files cannot be read, so there is nothing to copy or save
const brokenActions = ownActions.filter((x) => x.id === "delete");

const { t } = useI18n({ useScope: "global" });
const { showConfirmation } = usePopup();

const builtIns = computed(() => props.design.designs.value);
const owns = computed(() => props.design.list.value?.designs ?? []);
const limit = computed(() => props.design.list.value?.limit ?? 0);
// deleted designs count until a publication removes them, as the server counts them
const full = computed(() => !!limit.value && owns.value.length >= limit.value);

interface Card {
  name: string;
  label: string;
  own: boolean;
  open: boolean;
  broken: boolean;
  markers: Marker[];
}

const cards = computed<Card[]>(() => {
  const list = props.design.list.value;
  const opened = props.design.opened.value;
  const card = (name: string, own?: ThemeDesignSummary): Card => {
    const store = name === list?.choice.draft;
    const broken = own?.status === "broken";
    const changed = own?.status === "new" || own?.status === "changed";
    return {
      name,
      label: props.design.label(name),
      own: !!own,
      open: name === opened,
      broken,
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
  if ((name !== props.design.opened.value || again) && !cards.value.some((x) => x.name === name && x.broken)) emit("open", name);
}

const root = ref<HTMLElement>();

async function use(name: string) {
  if (!(await props.design.choose(name))) return;
  await nextTick();
  // the button went with its focus
  if (!document.activeElement || document.activeElement === document.body) root.value?.querySelector<HTMLElement>("[data-design-bar]")?.focus();
}
const id = useId();

const deleted = computed(() => owns.value.filter((x) => x.deleted).map((x) => ({ name: x.name, label: props.design.label(x.name) })));
const deletedShown = ref(false);
watch(
  () => deleted.value.length,
  (count) => {
    if (!count) deletedShown.value = false;
  },
);

// the design chosen for the store or live now, deleted: the publication shows another in its place
const warnings = computed(() => {
  const choice = props.design.list.value?.choice;
  const store = choice?.draft;
  return deleted.value
    .filter((x) => x.name === choice?.deleted || x.name === choice?.live)
    .map((x) =>
      store
        ? t("SITE_BUILDER.DESIGNER.THEME.DESIGN.DELETED_WARNING", { name: x.label, store: props.design.label(store) })
        : t("SITE_BUILDER.DESIGNER.THEME.DESIGN.DELETED_WARNING_DEFAULT", { name: x.label }),
    );
});

const showsDefault = computed(() => !!props.design.list.value && !props.design.choice.value && !warnings.value.length);

const removed = ref<string>();
const notice = computed(() => deleted.value.find((x) => x.name === removed.value));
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

function showNotice(name?: string) {
  removed.value = name;
  holds.clear();
  startTimer();
}

onBeforeUnmount(() => clearTimeout(timer));

async function remove(name: string) {
  if (!(await props.design.remove(name))) return;
  showNotice(name);
  await nextTick();
  // the focus went with the card; not to Undo, where it would keep the line
  if (!document.activeElement || document.activeElement === document.body) root.value?.querySelector<HTMLElement>("[data-design-deleted]")?.focus();
}

async function restore(name: string): Promise<boolean> {
  if (!(await props.design.restore(name))) return false;
  await nextTick();
  root.value?.querySelector<HTMLElement>(`[data-design-open="${name}"]`)?.focus();
  return true;
}

async function undo(name: string) {
  clearTimeout(timer);
  if (await restore(name)) showNotice();
  else startTimer();
}

// the card whose menu is open
const menu = ref<string>();

function toggleMenu(name: string, on: boolean) {
  if (on) menu.value = name;
  else if (menu.value === name) menu.value = undefined;
}

const moreLabel = (card: Card) => `${t("SITE_BUILDER.DESIGNER.MORE")}: ${card.label}`;

function focusMore(name: string) {
  root.value?.querySelector<HTMLElement>(`[data-design-card="${name}"] [data-design-more]`)?.focus();
}

function describedBy(card: Card) {
  const parts = [...(card.own ? [] : ["kind"]), ...(card.broken ? ["broken"] : []), ...(card.markers.length ? ["markers"] : [])];
  return parts.length ? parts.map((x) => `${id}-${card.name}-${x}`).join(" ") : undefined;
}

const renaming = ref<string>();
const newTitle = ref("");
const canRename = computed(() => {
  const value = newTitle.value.trim();
  return !!value && value.length <= TITLE_MAX_LENGTH && !props.design.acting.value;
});

async function rename(name: string) {
  if (!canRename.value) return;
  if (await props.design.rename(name, newTitle.value.trim())) await closeRename(name);
}

async function openRename(card: Card) {
  renaming.value = card.name;
  newTitle.value = card.label;
  await nextTick();
  const input = root.value?.querySelector<HTMLInputElement>(".pd-design-choice__rename input");
  input?.focus();
  input?.select();
}

// the menu's button is away while the name is edited
async function closeRename(name: string) {
  renaming.value = undefined;
  await nextTick();
  focusMore(name);
}

// the copy's title in the owner's language, the copied one's cut to leave room for the mark of a copy
function copyTitle(original: string): string {
  const room = TITLE_MAX_LENGTH - t(COPY_TITLE, { title: "" }).length;
  return t(COPY_TITLE, { title: original.length > room ? original.slice(0, Math.max(room, 0)).trimEnd() : original });
}

async function act(action: OwnAction["id"], card: Card) {
  // the menu goes with its focus
  focusMore(card.name);
  if (action === "copy") {
    await props.design.copy(card.name, copyTitle(card.label));
  } else if (action === "rename") {
    await openRename(card);
  } else if (await showConfirmation(t("SITE_BUILDER.DESIGNER.THEME.DESIGN.CONFIRM_DELETE", { name: card.label }))) {
    await remove(card.name);
  }
}

const baseOptions = computed(() => builtIns.value.map((name) => ({ value: name, label: designLabel(name) })));
const base = ref<string>();
const title = ref<string>();
// a new design starts from the built-in one open or the store shows, unless the owner picked another
watch(
  [() => props.design.opened.value, builtIns],
  ([opened]) => {
    if (base.value && builtIns.value.includes(base.value)) return;
    const shown = [opened, props.design.choice.value].find((x) => !!x && !isOwnDesign(x) && builtIns.value.includes(x));
    base.value = shown ?? builtIns.value[0];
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

  &__cards {
    display: grid;
    grid-template-columns: repeat(2, minmax(0, 1fr));
    gap: 8px;
    margin: 0;
    padding: 0;
    list-style: none;
  }

  &__card {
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
  }

  &__picture {
    position: relative;
    cursor: pointer;

    .pd-design-choice__card--broken & {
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

  &__name {
    min-width: 0;
    font-weight: 600;
    overflow-wrap: anywhere;

    &--line {
      display: block;
      overflow: hidden;
      text-overflow: ellipsis;
      white-space: nowrap;
    }

    &--card {
      font-size: 12px;
      font-weight: 500;
    }

    &--deleted {
      font-weight: inherit;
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
    flex-wrap: wrap;
    gap: 4px;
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

  &__notice {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    justify-content: space-between;
    gap: 4px 8px;
    margin-top: 8px;
    padding: 4px 8px;
    border-radius: 8px;
    background: var(--neutrals-100);
  }

  &__deleted {
    margin-top: 8px;
  }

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

  &__chevron {
    margin-inline-start: auto;
    color: var(--neutrals-500);

    .pd-design-choice__toggle[aria-expanded="true"] & {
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

  &__deleted-list {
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

  &__deleted-item {
    display: flex;
    flex-shrink: 0;
    align-items: center;
    justify-content: space-between;
    gap: 8px;
    height: 28px;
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
