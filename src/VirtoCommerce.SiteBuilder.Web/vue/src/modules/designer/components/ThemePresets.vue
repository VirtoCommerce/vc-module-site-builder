<template>
  <div
    class="pd-theme-presets"
    data-presets
  >
    <span class="pd-theme-presets__title">{{ $t("SITE_BUILDER.DESIGNER.THEME.PRESETS_TITLE") }}</span>
    <VcHint>
      {{
        ownDesign
          ? $t("SITE_BUILDER.DESIGNER.THEME.PRESETS_HINT_DESIGN", { name: ownDesign })
          : $t("SITE_BUILDER.DESIGNER.THEME.PRESETS_HINT_STORE")
      }}
    </VcHint>
    <ul
      class="pd-theme-presets__list"
      :aria-label="$t('SITE_BUILDER.DESIGNER.THEME.PRESETS_TITLE')"
    >
      <li
        v-for="entry in entries"
        :key="entry.key"
      >
        <button
          type="button"
          class="pd-theme-presets__preset"
          :class="{ 'pd-theme-presets__preset--on': entry.on }"
          :aria-pressed="entry.on"
          :title="entry.label"
          :data-preset="entry.key"
          @click="entry.apply()"
        >
          <span
            class="pd-theme-presets__colors"
            aria-hidden="true"
          >
            <span
              v-for="color in swatches(entry.colors)"
              :key="color.token"
              class="pd-theme-presets__chip"
              :style="{ background: color.value }"
            />
          </span>
          <span class="pd-theme-presets__name">{{ entry.label }}</span>
        </button>
      </li>
    </ul>
  </div>
</template>

<script setup lang="ts">
import { computed } from "vue";
import { VcHint } from "@vc-shell/framework/ui";
import type { ColorScheme, StorefrontPreset, StorefrontPresets } from "../previewMessages";
import { humanize } from "../schema";
import type { ThemeLookState } from "../useThemeLook";

type PresetColors = Pick<StorefrontPreset, "light" | "dark">;

interface PresetEntry {
  key: string;
  label: string;
  colors: PresetColors;
  /** The colors edited are this entry's. */
  on: boolean;
  apply: () => void;
}

const props = defineProps<{
  look: ThemeLookState;
  presets: StorefrontPresets;
  /** The scheme whose colors the entries show. */
  scheme: ColorScheme;
  /** The name of the own design whose colors are edited; without it, they are the store's. */
  ownDesign?: string;
}>();

const SWATCHES = ["color_primary_500", "color_secondary_500", "color_accent_500", "color_neutral_500"];
// One without a dark theme shows its light colors.
const swatches = ({ light, dark }: PresetColors) => {
  const colors = (props.scheme === "dark" && dark) || light;
  return SWATCHES.filter((token) => colors[token]).map((token) => ({ token, value: colors[token] }));
};

// The own design comes first, as the way back to the colors it had, which win over a preset that looks the same.
const entries = computed<PresetEntry[]>(() => {
  const { look, presets, ownDesign } = props;
  const shown = look.ownColorsShown.value ? undefined : look.presetShown(presets);
  const offered = presets.presets.map((x) => ({
    key: x.name,
    label: humanize(x.name),
    colors: x,
    on: x.name === shown,
    apply: () => look.applyPreset(x),
  }));
  const own = look.ownColors.value;
  if (!own || !ownDesign) return offered;
  const colors = { light: own.light, dark: Object.keys(own.dark).length ? own.dark : undefined };
  return [{ key: "own:", label: ownDesign, colors, on: look.ownColorsShown.value, apply: look.applyOwnColors }, ...offered];
});
</script>

<style lang="scss">
.pd-theme-presets {
  display: flex;
  flex-direction: column;
  gap: 8px;
  padding: 8px;
  border: 1px solid var(--neutrals-200);
  border-radius: 8px;

  &__title {
    font-weight: 600;
    color: var(--neutrals-900);
  }

  &__list {
    display: grid;
    grid-template-columns: repeat(auto-fill, minmax(112px, 1fr));
    gap: 6px;
    margin: 0;
    padding: 0;
    list-style: none;
  }

  &__preset {
    display: flex;
    flex-direction: column;
    align-items: flex-start;
    gap: 4px;
    width: 100%;
    padding: 6px 8px;
    border: 1px solid var(--neutrals-200);
    border-radius: 8px;
    background: transparent;
    color: var(--neutrals-900);
    font-size: 13px;
    text-align: start;
    cursor: pointer;

    &:hover {
      border-color: var(--primary-200);
    }

    &--on {
      border-color: var(--primary-500);
      box-shadow: inset 0 0 0 1px var(--primary-500);
    }
  }

  &__colors {
    display: flex;
    gap: 2px;
  }

  &__chip {
    width: 14px;
    height: 14px;
    border: 1px solid var(--neutrals-300);
    border-radius: 4px;
  }

  &__name {
    max-width: 100%;
    overflow: hidden;
    text-overflow: ellipsis;
    white-space: nowrap;
  }
}
</style>
