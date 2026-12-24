<template>
  <div class="pd-theme">
    <p
      class="pd-theme__scope"
      data-theme-scope
    >
      <VcIcon
        icon="lucide-store"
        size="s"
        class="pd-theme__icon"
      />
      <span>{{ $t("SITE_BUILDER.DESIGNER.THEME.SCOPE") }}</span>
    </p>

    <details
      v-if="design && (design.status.value || design.designs.value.length)"
      class="pd-theme__group"
      open
    >
      <summary>
        <VcIcon
          icon="lucide-paintbrush"
          size="s"
          class="pd-theme__icon"
        />
        <span>{{ $t("SITE_BUILDER.DESIGNER.THEME.DESIGN.TITLE") }}</span>
        <VcIcon
          icon="lucide-chevron-down"
          size="s"
          class="pd-theme__chevron"
        />
      </summary>
      <div class="pd-theme__fields">
        <ThemeDesignChoice
          v-if="design.designs.value.length"
          :design="design"
          :scenes="scenes"
          @open="emit('openDesign', $event)"
        />
        <ThemeDesignStatus
          v-if="design.status.value"
          :design="design"
          :connected="!!previewConnected"
        />
      </div>
    </details>

  <details
      class="pd-theme__group"
      open
    >
      <summary>
        <VcIcon
          icon="lucide-image"
          size="s"
          class="pd-theme__icon"
        />
        <span>{{ $t("SITE_BUILDER.DESIGNER.THEME.BRAND") }}</span>
        <VcIcon
          icon="lucide-chevron-down"
          size="s"
          class="pd-theme__chevron"
        />
      </summary>
      <div class="pd-theme__fields">
        <p
          v-if="look.loadError.value"
          class="pd-theme__empty"
        >
          {{ $t("SITE_BUILDER.DESIGNER.THEME.LOOK_LOAD_FAILED") }}
        </p>
        <template v-else>
          <div
            v-for="field in BRAND_FIELDS"
            :key="field"
            class="pd-theme__brand"
          >
            <ImageField
              :model-value="look.look.value.brand[field]"
              :label="$t(BRAND_LABELS[field].label)"
              :hint="$t(BRAND_LABELS[field].hint)"
              image
              :accept="BRAND_ASSET_TYPES"
              @update:model-value="look.setBrand(field, $event)"
            />
            <VcHint
              v-if="isOverridden(overridden, brandField(field))"
              class="pd-theme__overridden"
            >
              {{ $t("SITE_BUILDER.DESIGNER.WHITE_LABELING") }}
            </VcHint>
          </div>
        </template>
      </div>
    </details>

    <details class="pd-theme__group">
      <summary>
        <VcIcon
          icon="lucide-swatch-book"
          size="s"
          class="pd-theme__icon"
        />
        <span>{{ $t("SITE_BUILDER.DESIGNER.THEME.COLORS") }}</span>
        <VcIcon
          icon="lucide-chevron-down"
          size="s"
          class="pd-theme__chevron"
        />
      </summary>
      <div
        v-if="!look.loadError.value"
        class="pd-theme__fields"
        :inert="locked || undefined"
        data-look-colors
      >
        <div
          role="tablist"
          class="pd-theme__schemes"
        >
          <button
            v-for="s in COLOR_SCHEMES"
            :key="s.id"
            type="button"
            role="tab"
            class="pd-theme__scheme"
            :class="{ 'pd-theme__scheme--on': scheme === s.id }"
            :aria-selected="scheme === s.id"
            @click="scheme = s.id"
          >
            <VcIcon
              :icon="s.icon"
              size="s"
            />
            {{ $t(s.label) }}
          </button>
        </div>
        <VcHint
          v-if="isOverridden(overridden, 'palette')"
          class="pd-theme__overridden"
        >
          {{ $t("SITE_BUILDER.DESIGNER.WHITE_LABELING") }}
        </VcHint>
        <div
          v-if="ownDesign || sharedBy"
          class="pd-theme__look-scope"
          data-look-scope
        >
          <VcHint>
            {{
              ownDesign
                ? $t("SITE_BUILDER.DESIGNER.THEME.SCOPE_DESIGN_COLORS", { name: ownDesign })
                : $t("SITE_BUILDER.DESIGNER.THEME.SCOPE_SHARED", { names: sharedBy })
            }}
          </VcHint>
          <VcButton
            v-if="resettable"
            size="sm"
            variant="secondary"
            data-reset-design-look
            @click="emit('resetDesignLook')"
          >
            {{ $t("SITE_BUILDER.DESIGNER.THEME.DESIGN.RESET_LOOK") }}
          </VcButton>
        </div>
        <VcHint v-if="!tokens.length">{{ $t("SITE_BUILDER.DESIGNER.THEME.TOKENS_PENDING") }}</VcHint>
        <VcHint v-else-if="scheme === 'dark' && !hasColors('dark')">{{ $t("SITE_BUILDER.DESIGNER.THEME.NO_DARK") }}</VcHint>
        <VcHint v-else-if="scheme === 'dark' && !hasColors('light')">{{ $t("SITE_BUILDER.DESIGNER.THEME.DARK_NEEDS_LIGHT") }}</VcHint>
        <VcHint v-else>{{ $t("SITE_BUILDER.DESIGNER.THEME.PALETTE_HINT") }}</VcHint>
        <div
          v-if="tokens.length && presets?.presets.length"
          class="pd-theme__presets"
          data-presets
        >
          <span class="pd-theme__subtitle">{{ $t("SITE_BUILDER.DESIGNER.THEME.PRESETS_TITLE") }}</span>
          <VcHint>
            {{
              ownDesign
                ? $t("SITE_BUILDER.DESIGNER.THEME.PRESETS_HINT_DESIGN", { name: ownDesign })
                : $t("SITE_BUILDER.DESIGNER.THEME.PRESETS_HINT_STORE")
            }}
          </VcHint>
          <ul
            class="pd-theme__preset-list"
            :aria-label="$t('SITE_BUILDER.DESIGNER.THEME.PRESETS_TITLE')"
          >
            <li
              v-for="preset in presetList"
              :key="preset.key"
            >
              <button
                type="button"
                class="pd-theme__preset"
                :class="{ 'pd-theme__preset--on': preset.on }"
                :aria-pressed="preset.on"
                :title="preset.label"
                :data-preset="preset.key"
                @click="preset.apply()"
              >
                <span
                  class="pd-theme__preset-colors"
                  aria-hidden="true"
                >
                  <span
                    v-for="color in presetSwatches(preset.colors)"
                    :key="color.token"
                    class="pd-theme__chip"
                    :style="{ background: color.value }"
                  />
                </span>
                <span class="pd-theme__preset-name">{{ preset.label }}</span>
              </button>
            </li>
          </ul>
        </div>
        <div
          v-if="tokens.length"
          class="pd-theme__generate"
        >
          <span class="pd-theme__subtitle">{{ $t("SITE_BUILDER.DESIGNER.THEME.GENERATE_TITLE") }}</span>
          <VcHint>{{ $t("SITE_BUILDER.DESIGNER.THEME.GENERATE_HINT") }}</VcHint>
          <VcColorInput
            v-model="brandColors.primary"
            size="small"
            :label="$t('SITE_BUILDER.DESIGNER.THEME.GENERATE_PRIMARY')"
          />
          <VcColorInput
            v-model="brandColors.secondary"
            size="small"
            clearable
            :label="$t('SITE_BUILDER.DESIGNER.THEME.GENERATE_SECONDARY')"
          />
          <div class="pd-theme__generate-actions">
            <VcButton
              size="sm"
              :disabled="!brandColors.primary || generating"
              :loading="generating"
              @click="generate"
            >
              {{ $t("SITE_BUILDER.DESIGNER.THEME.GENERATE") }}
            </VcButton>
            <VcButton
              size="sm"
              variant="secondary"
              icon="lucide-undo-2"
              :disabled="!look.canUndoColors.value"
              @click="look.undoColors()"
            >
              {{ $t("SITE_BUILDER.DESIGNER.THEME.UNDO_COLORS") }}
            </VcButton>
          </div>
          <VcHint
            v-if="generateFailed"
            class="pd-theme__error"
          >
            {{ $t("SITE_BUILDER.DESIGNER.THEME.GENERATE_FAILED") }}
          </VcHint>
        </div>
        <details
          v-for="family in families"
          :key="`${scheme}:${family.family}`"
          class="pd-theme__family"
          @toggle="(e: Event) => toggleFamily(family.family, (e.target as HTMLDetailsElement).open)"
        >
          <summary>
            <span
              v-for="row in family.rows.slice(0, 6)"
              :key="row.token"
              class="pd-theme__chip"
              :style="row.value ? { background: row.value } : undefined"
            />
            <span class="pd-theme__family-name">{{ family.family ? tokenLabel(family.family) : $t("SITE_BUILDER.DESIGNER.THEME.OTHER_COLORS") }}</span>
          </summary>
          <div
            v-if="openFamilies.has(family.family)"
            class="pd-theme__tokens"
          >
            <VcColorInput
              v-for="row in family.rows"
              :key="row.token"
              :model-value="row.value ?? null"
              :label="row.known ? tokenLabel(row.token) : `${row.token} · ${$t('SITE_BUILDER.DESIGNER.THEME.UNKNOWN_TOKEN')}`"
              size="small"
              clearable
              @update:model-value="look.setColor(scheme, row.token, $event)"
            />
          </div>
        </details>
        <div
          v-if="tokens.length && (contrast || contrastFailed)"
          class="pd-theme__contrast"
        >
          <span class="pd-theme__subtitle">{{ $t("SITE_BUILDER.DESIGNER.THEME.CONTRAST_TITLE") }}</span>
          <VcHint
            v-if="contrastFailed"
            class="pd-theme__error"
          >
            {{ $t("SITE_BUILDER.DESIGNER.THEME.CONTRAST_FAILED") }}
          </VcHint>
          <template v-else-if="contrast">
            <ul
              v-if="failingRows.length"
              class="pd-theme__pairs"
            >
              <li
                v-for="row in failingRows"
                :key="row.key"
                class="pd-theme__pair"
              >
                <span
                  class="pd-theme__sample"
                  :style="{ color: row.textColor, background: row.backgroundColor }"
                  aria-hidden="true"
                  >Aa</span
                >
                <span class="pd-theme__pair-text">
                  <span>{{ $t("SITE_BUILDER.DESIGNER.THEME.CONTRAST_ON", { text: row.text, background: row.background }) }}</span>
                  <span class="pd-theme__ratio">
                    {{ $t("SITE_BUILDER.DESIGNER.THEME.CONTRAST_RATIO", { ratio: row.ratio, required: row.required }) }}
                  </span>
                  <span class="pd-theme__pair-names">{{ row.pairs.join(", ") }}</span>
                </span>
              </li>
            </ul>
            <VcHint v-else-if="hasColors(scheme)">{{ $t("SITE_BUILDER.DESIGNER.THEME.CONTRAST_OK") }}</VcHint>
            <VcHint v-if="otherFailing">
              {{ $t(scheme === "light" ? "SITE_BUILDER.DESIGNER.THEME.CONTRAST_OTHER_DARK" : "SITE_BUILDER.DESIGNER.THEME.CONTRAST_OTHER_LIGHT", { count: otherFailing }) }}
            </VcHint>
            <VcHint v-if="contrast.unchecked">{{ $t("SITE_BUILDER.DESIGNER.THEME.CONTRAST_UNCHECKED", { count: contrast.unchecked }) }}</VcHint>
          </template>
        </div>
      </div>
    </details>

    <details class="pd-theme__group">
      <summary>
        <VcIcon
          icon="lucide-type"
          size="s"
          class="pd-theme__icon"
        />
        <span>{{ $t("SITE_BUILDER.DESIGNER.THEME.STYLES") }}</span>
        <VcIcon
          icon="lucide-chevron-down"
          size="s"
          class="pd-theme__chevron"
        />
      </summary>
      <VcHint
        v-if="ownDesign || sharedBy"
        class="pd-theme__styles-scope"
        data-look-scope
      >
        {{
          ownDesign
            ? $t("SITE_BUILDER.DESIGNER.THEME.SCOPE_DESIGN_STYLES", { name: ownDesign })
            : $t("SITE_BUILDER.DESIGNER.THEME.SCOPE_SHARED", { names: sharedBy })
        }}
      </VcHint>
      <StylesPanel
        v-if="!look.loadError.value"
        class="pd-theme__fields"
        :inert="locked || undefined"
        :look="look"
        :style-tokens="styleTokens"
      />
    </details>
  </div>
</template>

<script setup lang="ts">
import { computed, onBeforeUnmount, ref, watch } from "vue";
import { debounce } from "lodash-es";
import { VcButton, VcColorInput, VcHint, VcIcon } from "@vc-shell/framework/ui";
import * as api from "../api";
import { PALETTE_CHECK_DEBOUNCE_MS, failureCount, failureRows, type PaletteCheck } from "../paletteContrast";
import type { ThemeLookState } from "../useThemeLook";
import { COLOR_SCHEMES, type ColorScheme, type PaletteTokens, type StorefrontPreset, type StorefrontPresets } from "../previewMessages";
import { BRAND_FIELDS, BRAND_LABELS, paletteFamilies, tokenLabel, type ThemeLook } from "../themeLook";
import { brandField, isOverridden } from "../whiteLabeling";
import { assetTypes } from "../assetTypes";
import type { StyleTokens } from "../themeStyles";
import { designLabel } from "../themeDesign";
import { humanize } from "../schema";
import ImageField from "./ImageField.vue";
import StylesPanel from "./StylesPanel.vue";
import ThemeDesignChoice from "./ThemeDesignChoice.vue";
import ThemeDesignStatus from "./ThemeDesignStatus.vue";
import type { ThemeDesignState } from "../useThemeDesign";
import type { DesignScenes } from "../useDesignScenes";

const props = defineProps<{
  look: ThemeLookState;
  storeId?: string;
  paletteTokens?: PaletteTokens;
  styleTokens?: StyleTokens;
  overridden?: string[];
  /** The theme's design, whose CSS the preview builds; its block shows while the theme has one. */
  design?: ThemeDesignState;
  previewConnected?: boolean;
  /** Draws each design's small scene. */
  scenes?: DesignScenes;
  /** The storefront's color presets, which the colors can start from; none until the preview gives them. */
  presets?: StorefrontPresets;
}>();

const BRAND_ASSET_TYPES = assetTypes({ type: "images" });

const emit = defineEmits<{
  /** Take the own design back to how it was published. */
  resetDesignLook: [];
  /** Open a design for the preview to show and the Theme tab to edit. */
  openDesign: [name: string];
}>();

// The colors and styles edited are the open own design's, else the theme's, which its built-in designs share.
const ownDesign = computed(() => {
  const edited = props.look.design.value;
  return edited ? edited.title || designLabel(edited.theme) : undefined;
});
const sharedBy = computed(() => {
  const names = props.design?.designs.value ?? [];
  return names.length ? names.map((x) => designLabel(x)).join(", ") : undefined;
});
// Only a published design has a look to go back to, and only one who may change the design takes it back.
const resettable = computed(() => !!props.look.design.value?.isLive && !!props.design?.maySave);

// Without the open design's sources, an edit would be of the store's look.
const locked = computed(() => !!props.design?.locked.value);

const scheme = ref<ColorScheme>("light");
const PRESET_SWATCHES = ["color_primary_500", "color_secondary_500", "color_accent_500", "color_neutral_500"];
// A preset's main colors in the scheme shown; one without a dark theme shows its light ones.
const presetSwatches = (preset: Pick<StorefrontPreset, "light" | "dark">) => {
  const colors = (scheme.value === "dark" && preset.dark) || preset.light;
  return PRESET_SWATCHES.filter((token) => colors[token]).map((token) => ({ token, value: colors[token] }));
};
// The own design comes first, as the way back to the colors it had, which win over a preset that looks the same.
const presetList = computed(() => {
  const { look, presets } = props;
  if (!presets) return [];
  const own = look.ownColors.value;
  const shown = look.ownColorsShown.value ? undefined : look.presetShown(presets);
  const list = presets.presets.map((x) => ({ key: x.name, label: humanize(x.name), colors: x as Pick<StorefrontPreset, "light" | "dark">, on: x.name === shown, apply: () => look.applyPreset(x) }));
  if (!own || !ownDesign.value) return list;
  const colors = { light: own.light, dark: Object.keys(own.dark).length ? own.dark : undefined };
  return [{ key: "own:", label: ownDesign.value, colors, on: look.ownColorsShown.value, apply: look.applyOwnColors }, ...list];
});
const tokens = computed(() => props.paletteTokens?.[scheme.value] ?? []);
const families = computed(() => (tokens.value.length ? paletteFamilies(tokens.value, props.look.look.value[scheme.value]) : []));
const hasColors = (part: ColorScheme) => Object.keys(props.look.look.value[part]).length > 0;
// A family's colors render only while it is open, because a palette has a few hundred.
const openFamilies = ref(new Set<string>());
function toggleFamily(family: string, open: boolean) {
  const next = new Set(openFamilies.value);
  if (open) next.add(family);
  else next.delete(family);
  openFamilies.value = next;
}
watch(scheme, () => (openFamilies.value = new Set()));

// A later check wins over one still on its way.
const contrast = ref<PaletteCheck>();
const contrastFailed = ref(false);
let checkRun = 0;
const checkKey = () => JSON.stringify([props.storeId, props.paletteTokens, props.look.look.value.light, props.look.look.value.dark]);
let checkedKey: string | undefined;
async function checkContrast() {
  const { storeId, paletteTokens } = props;
  if (!storeId || !paletteTokens || !props.look.loaded.value) return;
  const key = checkKey();
  if (key === checkedKey) return;
  const run = ++checkRun;
  try {
    const result = await api.checkPalette(storeId, paletteTokens, props.look.look.value);
    if (run !== checkRun) return;
    contrast.value = result;
    contrastFailed.value = false;
    checkedKey = key;
  } catch {
    if (run !== checkRun) return;
    contrast.value = undefined;
    contrastFailed.value = true;
    checkedKey = undefined;
  }
}
const scheduleCheck = debounce(checkContrast, PALETTE_CHECK_DEBOUNCE_MS);
watch(() => [props.look.look.value.light, props.look.look.value.dark, props.paletteTokens, props.look.loaded.value, props.storeId], () => scheduleCheck(), {
  immediate: true,
});
onBeforeUnmount(() => scheduleCheck.cancel());
const failingRows = computed(() => failureRows(contrast.value?.failures ?? [], scheme.value));
const otherFailing = computed(() => failureCount(contrast.value?.failures ?? [], scheme.value === "light" ? "dark" : "light"));

// Whose colors the tab edits: the open own design's, else the store's.
const colorsOf = () => `${props.storeId}/${props.look.design.value?.theme ?? ""}`;
const brandColors = ref<{ primary: string | null; secondary: string | null }>({ primary: null, secondary: null });
// The look the generator wrote: the colors it was given stay in the fields.
let generatedLook: ThemeLook | undefined;
watch(
  [colorsOf, () => props.look.look.value.light.color_primary_500 ?? null, () => props.look.look.value.light.color_secondary_500 ?? null] as const,
  ([owner, primary, secondary], [oldOwner, oldPrimary, oldSecondary]) => {
    if (owner === oldOwner && props.look.look.value === generatedLook) return;
    if (owner !== oldOwner || primary !== oldPrimary) brandColors.value.primary = primary;
    if (owner !== oldOwner || secondary !== oldSecondary) brandColors.value.secondary = secondary;
  },
  { immediate: true },
);
const generating = ref(false);
const generateFailed = ref(false);
let generateRun = 0;
// Another design's or store's colors: what is still on its way was generated for the ones left.
watch(
  colorsOf,
  () => {
    generateRun++;
    generating.value = false;
    generateFailed.value = false;
  },
  { flush: "sync" },
);
async function generate() {
  const { primary, secondary } = brandColors.value;
  if (!primary || !props.storeId || !props.paletteTokens) return;
  const run = ++generateRun;
  const owner = colorsOf();
  // the owner is compared too, as the watcher stops once the panel is closed
  const isCurrent = () => run === generateRun && owner === colorsOf();
  generating.value = true;
  generateFailed.value = false;
  try {
    const generated = await api.generatePalette(props.storeId, props.paletteTokens, primary, secondary);
    if (!isCurrent()) return;
    props.look.applyGenerated(generated);
    generatedLook = props.look.look.value;
    // The generator's own failures show at once; the check that follows adds the pairs it could not check.
    checkRun++;
    contrast.value = generated.check;
    contrastFailed.value = false;
  } catch {
    if (isCurrent()) generateFailed.value = true;
  } finally {
    if (isCurrent()) generating.value = false;
  }
}
</script>

<style lang="scss" scoped>
.pd-theme {
  display: flex;
  flex-direction: column;
  gap: 8px;
  padding: 8px;

  &__scope {
    display: flex;
    align-items: center;
    gap: 8px;
    margin: 0;
    padding: 8px;
    border-radius: 8px;
    background: var(--neutrals-100);
    color: var(--neutrals-700);
    font-size: 13px;
  }

  &__look-scope {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    gap: 8px;
  }

  &__styles-scope {
    padding: 0 8px;
  }

  &__empty {
    margin: 0;
    padding: 8px;
    color: var(--neutrals-500);
  }

  &__group {
    border-bottom: 1px solid var(--neutrals-200);

    summary {
      display: flex;
      align-items: center;
      gap: 8px;
      min-height: 36px;
      padding: 0 8px;
      list-style: none;
      cursor: pointer;
      font-weight: 600;
      color: var(--neutrals-900);

      &::-webkit-details-marker {
        display: none;
      }

      span {
        flex: 1;
      }
    }

    &[open] .pd-theme__chevron {
      transform: rotate(180deg);
    }
  }

  &__icon,
  &__chevron {
    color: var(--neutrals-500);
  }

  &__fields[inert] {
    opacity: 0.5;
  }

  &__fields {
    display: flex;
    flex-direction: column;
    gap: 12px;
    padding: 4px 8px 16px;
  }

  &__brand {
    display: flex;
    flex-direction: column;
    gap: 4px;
  }

  &__overridden {
    color: var(--warning-600);
  }

  &__schemes {
    display: flex;
    gap: 4px;
  }

  &__scheme {
    display: inline-flex;
    align-items: center;
    gap: 6px;
    padding: 4px 10px;
    border: 1px solid var(--neutrals-200);
    border-radius: 999px;
    background: transparent;
    color: var(--neutrals-600);
    font-size: 13px;
    cursor: pointer;

    &--on {
      border-color: var(--primary-500);
      color: var(--primary-700);
    }
  }

  &__family {
    border: 1px solid var(--neutrals-200);
    border-radius: 8px;

    summary {
      display: flex;
      align-items: center;
      gap: 4px;
      padding: 6px 8px;
      list-style: none;
      cursor: pointer;

      &::-webkit-details-marker {
        display: none;
      }
    }
  }

  &__chip {
    width: 14px;
    height: 14px;
    border: 1px solid var(--neutrals-300);
    border-radius: 4px;
  }

  &__family-name {
    flex: 1;
    margin-left: 4px;
    color: var(--neutrals-900);
  }

  &__presets,
  &__generate,
  &__contrast {
    display: flex;
    flex-direction: column;
    gap: 8px;
    padding: 8px;
    border: 1px solid var(--neutrals-200);
    border-radius: 8px;
  }

  &__generate-actions {
    display: flex;
    gap: 8px;
  }

  &__preset-list {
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

  &__preset-name {
    max-width: 100%;
    overflow: hidden;
    text-overflow: ellipsis;
    white-space: nowrap;
  }

  &__preset-colors {
    display: flex;
    gap: 2px;
  }

  &__subtitle {
    font-weight: 600;
    color: var(--neutrals-900);
  }

  &__error {
    color: var(--danger-600);
  }

  &__pairs {
    display: flex;
    flex-direction: column;
    gap: 8px;
    margin: 0;
    padding: 0;
    list-style: none;
  }

  &__pair {
    display: flex;
    align-items: flex-start;
    gap: 8px;
  }

  &__sample {
    flex: none;
    width: 32px;
    padding: 2px 0;
    border: 1px solid var(--neutrals-300);
    border-radius: 4px;
    font-weight: 600;
    text-align: center;
  }

  &__pair-text {
    display: flex;
    flex-direction: column;
    min-width: 0;
    color: var(--neutrals-900);
  }

  &__ratio {
    color: var(--danger-600);
    font-size: 12px;
  }

  &__pair-names {
    color: var(--neutrals-500);
    font-size: 12px;
  }

  &__tokens {
    display: flex;
    flex-direction: column;
    gap: 8px;
    padding: 4px 8px 12px;
  }
}
</style>
