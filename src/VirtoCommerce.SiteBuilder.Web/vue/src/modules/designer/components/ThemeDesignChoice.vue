<template>
  <div
    ref="root"
    class="pd-design-choice"
  >
    <div class="pd-design-choice__gallery">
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
            v-if="scenes && !card.broken"
            class="pd-design-choice__picture"
            @click="open(card.name)"
          >
            <DesignScene
              :design="card.name"
              :scene="scenes.scene"
              :revision="scenes.revision(card.name)"
            />
          </div>
          <button
            type="button"
            class="pd-design-choice__open"
            :aria-pressed="card.open"
            :disabled="card.broken"
            :data-design-open="card.name"
            @click="open(card.name)"
          >
            <span
              class="pd-design-choice__name pd-design-choice__name--short"
              :title="card.label"
            >
              {{ card.label }}
            </span>
          </button>
          <ul class="pd-design-choice__markers">
            <li class="pd-design-choice__kind">
              {{ $t(card.own ? "SITE_BUILDER.DESIGNER.THEME.DESIGN.OWN" : "SITE_BUILDER.DESIGNER.THEME.DESIGN.BUILT_IN") }}
            </li>
            <li
              v-for="marker in card.markers"
              :key="marker"
              class="pd-design-choice__marker"
              :class="`pd-design-choice__marker--${marker}`"
              :title="marker === 'changes' ? $t('SITE_BUILDER.DESIGNER.THEME.DESIGN.UNPUBLISHED') : undefined"
              :data-design-marker="marker"
            >
              {{ $t(MARKERS[marker]) }}
            </li>
          </ul>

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
                size="sm"
                :disabled="!canRename"
                :loading="design.acting.value"
                data-design-rename-save
                @click="rename(card.name)"
              >
                {{ $t("SITE_BUILDER.DESIGNER.THEME.DESIGN.SAVE_NAME") }}
              </VcButton>
              <VcButton
                size="sm"
                variant="secondary"
                @click="closeRename(card.name)"
              >
                {{ $t("SITE_BUILDER.DESIGNER.THEME.DESIGN.CANCEL") }}
              </VcButton>
            </div>
          </div>
          <div
            v-else-if="design.maySave && (card.useForStore || card.own)"
            class="pd-design-choice__footer"
          >
            <VcButton
              v-if="card.useForStore"
              size="sm"
              class="pd-design-choice__use"
              :disabled="design.acting.value"
              data-design-use
              @click="design.choose(card.name)"
            >
              <span class="pd-design-choice__use-label">{{ $t("SITE_BUILDER.DESIGNER.THEME.DESIGN.USE_FOR_STORE") }}</span>
            </VcButton>
            <div
              v-if="card.own"
              class="pd-design-choice__actions pd-design-choice__actions--icons"
            >
              <VcButton
                v-for="action in card.broken ? brokenActions : ownActions"
                :key="action.id"
                size="icon-sm"
                variant="secondary"
                :icon="action.icon"
                :title="$t(action.label)"
                :aria-label="`${$t(action.label)}: ${card.label}`"
                :disabled="design.acting.value || (action.id === 'copy' && full)"
                :data-design-action="action.id"
                @click="act(action.id, card)"
              />
            </div>
          </div>
        </li>
      </ul>

      <!-- always there, so that a screen reader hears the line put into it -->
      <div
        role="status"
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
              class="pd-design-choice__name pd-design-choice__name--short pd-design-choice__name--deleted"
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
    <VcHint
      v-if="design.list.value && !design.choice.value && !warnings.length"
      data-design-default
    >
      {{ $t("SITE_BUILDER.DESIGNER.THEME.DESIGN.DEFAULT") }}
    </VcHint>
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
import { VcButton, VcHint, VcIcon, VcInput, VcSelect } from "@vc-shell/framework/ui";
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

type Marker = "store" | "live" | "changes" | "broken";
const MARKERS: Record<Marker, string> = {
  store: "SITE_BUILDER.DESIGNER.THEME.DESIGN.STORE_DESIGN",
  live: "SITE_BUILDER.DESIGNER.THEME.DESIGN.LIVE",
  changes: "SITE_BUILDER.DESIGNER.THEME.DESIGN.UNPUBLISHED_SHORT",
  broken: "SITE_BUILDER.DESIGNER.THEME.DESIGN.BROKEN_MARK",
};

type OwnAction = "copy" | "rename" | "delete";
const ownActions: { id: OwnAction; icon: string; label: string }[] = [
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
  useForStore: boolean;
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
      useForStore: name === opened && !store && !broken,
      markers: [
        ...(store ? ["store" as const] : []),
        ...(name === list?.choice.live ? ["live" as const] : []),
        ...(changed ? ["changes" as const] : []),
        ...(broken ? ["broken" as const] : []),
      ],
    };
  };
  return [
    ...builtIns.value.map((name) => card(name)),
    ...owns.value.filter((x) => !x.deleted).map((x) => card(x.name, x)),
  ];
});

// the open one opens again when its sources could not be read
function open(name: string) {
  const again = props.design.status.value === "unread";
  if ((name !== props.design.opened.value || again) && !cards.value.some((x) => x.name === name && x.broken)) emit("open", name);
}

const root = ref<HTMLElement>();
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

// the name's field takes the place of the card's buttons, so the focus goes back to the one that opened it
async function closeRename(name: string) {
  renaming.value = undefined;
  await nextTick();
  root.value?.querySelector<HTMLElement>(`[data-design-card="${name}"] [data-design-action="rename"]`)?.focus();
}

// the copy's title in the owner's language, the copied one's cut to leave room for the mark of a copy
function copyTitle(title: string): string {
  const room = TITLE_MAX_LENGTH - t(COPY_TITLE, { title: "" }).length;
  return t(COPY_TITLE, { title: title.length > room ? title.slice(0, Math.max(room, 0)).trimEnd() : title });
}

async function act(action: OwnAction, card: Card) {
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
    gap: 4px;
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
    cursor: pointer;
  }

  &__open {
    display: block;
    padding: 4px 4px 0;
    border: 0;
    border-radius: 4px;
    background: transparent;
    color: var(--neutrals-900);
    text-align: start;
    cursor: pointer;

    &:disabled {
      color: var(--neutrals-500);
      cursor: default;
    }
  }

  &__name {
    min-width: 0;
    font-weight: 600;
    overflow-wrap: anywhere;

    &--short {
      display: -webkit-box;
      overflow: hidden;
      -webkit-box-orient: vertical;
      -webkit-line-clamp: 2;
    }

    &--deleted {
      font-weight: inherit;
    }
  }

  &__kind {
    color: var(--neutrals-500);
    font-size: 12px;
    line-height: 18px;
  }

  &__markers {
    display: flex;
    flex-wrap: wrap;
    gap: 2px 6px;
    margin: 0;
    padding: 0 4px;
    list-style: none;
  }

  &__marker {
    box-sizing: border-box;
    max-width: 100%;
    padding: 0 6px;
    border-radius: 4px;
    background: var(--neutrals-100);
    color: var(--neutrals-700);
    font-size: 11px;
    line-height: 18px;
    overflow-wrap: anywhere;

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

    &--broken {
      background: var(--danger-50);
      color: var(--danger-700);
    }
  }

  &__rename {
    display: flex;
    flex-direction: column;
    gap: 4px;
  }

  &__footer {
    display: flex;
    flex-direction: column;
    gap: 4px;
    margin-top: auto;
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

    // under the name
    &--icons {
      padding-inline-start: 4px;
    }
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
    max-height: 240px;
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
