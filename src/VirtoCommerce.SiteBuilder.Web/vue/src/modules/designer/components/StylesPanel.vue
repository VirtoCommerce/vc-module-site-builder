<template>
  <div class="pd-styles">
    <VcHint v-if="!fields.length">{{ $t("SITE_BUILDER.DESIGNER.THEME.STYLES_PENDING") }}</VcHint>
    <template v-else>
      <div class="pd-styles__box">
        <span class="pd-styles__title">{{ $t("SITE_BUILDER.DESIGNER.THEME.FONTS") }}</span>
        <div
          v-for="font in fonts"
          :key="font.family"
          class="pd-styles__font"
        >
          <span class="pd-styles__font-text">
            <span>{{ font.family }}</span>
            <span class="pd-styles__note">{{ describeFont(font) }}</span>
          </span>
          <VcButton
            size="sm"
            variant="ghost"
            data-font-remove
            @click="look.styles.removeFont(font.family, styleTokens ?? {})"
          >
            {{ $t("SITE_BUILDER.DESIGNER.REMOVE") }}
          </VcButton>
        </div>
        <template v-if="fonts.length < MAX_FONTS">
          <div
            role="tablist"
            class="pd-styles__choices"
          >
            <button
              v-for="source in FONT_SOURCES"
              :key="source.id"
              type="button"
              role="tab"
              class="pd-styles__choice"
              :class="{ 'pd-styles__choice--on': newFont.source === source.id }"
              :aria-selected="newFont.source === source.id"
              :data-font-source="source.id"
              @click="selectSource(source.id)"
            >
              {{ $t(source.label) }}
            </button>
          </div>
          <div data-font-family>
            <VcInput
              v-model="newFont.family"
              size="small"
              :label="$t('SITE_BUILDER.DESIGNER.THEME.FONT_FAMILY')"
              :placeholder="newFont.source === 'google' ? 'Open Sans' : 'Acme Sans'"
            />
          </div>
          <VcHint
            v-if="newFont.family && !familyValid"
            class="pd-styles__error"
          >
            {{ $t("SITE_BUILDER.DESIGNER.THEME.FONT_FAMILY_ERROR") }}
          </VcHint>
          <div
            role="group"
            class="pd-styles__choices"
            :aria-label="$t('SITE_BUILDER.DESIGNER.THEME.FONT_WEIGHT')"
          >
            <button
              v-for="weight in FONT_WEIGHTS"
              :key="weight"
              type="button"
              class="pd-styles__choice"
              :class="{ 'pd-styles__choice--on': newFont.weights.includes(weight) }"
              :aria-pressed="newFont.weights.includes(weight)"
              @click="toggleWeight(weight)"
            >
              {{ weight }}
            </button>
            <button
              type="button"
              class="pd-styles__choice"
              :class="{ 'pd-styles__choice--on': newFont.italic }"
              :aria-pressed="newFont.italic"
              @click="newFont.italic = !newFont.italic"
            >
              {{ $t("SITE_BUILDER.DESIGNER.THEME.FONT_ITALIC") }}
            </button>
          </div>
          <VcHint>{{ $t(newFont.source === "google" ? "SITE_BUILDER.DESIGNER.THEME.FONT_GOOGLE_HINT" : "SITE_BUILDER.DESIGNER.THEME.FONT_FILE_HINT") }}</VcHint>
          <VcButton
            size="sm"
            variant="secondary"
            :disabled="!familyValid || (newFont.source === 'file' && !pickAsset)"
            data-font-add
            @click="add"
          >
            {{ $t(newFont.source === "google" ? "SITE_BUILDER.DESIGNER.THEME.FONT_ADD" : "SITE_BUILDER.DESIGNER.THEME.FONT_ADD_FILE") }}
          </VcButton>
        </template>
      </div>

      <div
        v-for="field in fields"
        :key="field.token"
        :data-style-token="field.token"
        class="pd-styles__field"
      >
        <VcSelect
          v-if="field.options"
          :model-value="values[field.token]"
          :label="field.label"
          :placeholder="$t('SITE_BUILDER.DESIGNER.THEME.STYLE_DEFAULT')"
          :options="field.options"
          option-value="value"
          option-label="label"
          size="small"
          clearable
          emit-value
          @update:model-value="look.styles.setToken(field.token, ($event as string) ?? null)"
        />
        <template v-else>
          <VcInput
            :model-value="values[field.token] ?? ''"
            :label="field.label"
            :placeholder="$t('SITE_BUILDER.DESIGNER.THEME.STYLE_DEFAULT')"
            size="small"
            clearable
            @update:model-value="look.styles.setToken(field.token, ($event as string) || null)"
            @blur="normalize(field)"
          />
          <VcHint
            v-if="values[field.token] && styleValueError(field.type, normalizeStyleValue(field.type, values[field.token]))"
            class="pd-styles__error"
          >
            {{ $t("SITE_BUILDER.DESIGNER.THEME.STYLE_RANGE", styleRange(field.type) ?? {}) }}
          </VcHint>
        </template>
      </div>

      <VcSelect
        :model-value="look.look.value.styles.shadow"
        :label="$t('SITE_BUILDER.DESIGNER.THEME.SHADOW')"
        :placeholder="$t('SITE_BUILDER.DESIGNER.THEME.STYLE_DEFAULT')"
        :options="shadowOptions"
        option-value="value"
        option-label="label"
        size="small"
        clearable
        emit-value
        @update:model-value="look.styles.setShadow(($event as string) ?? null)"
      />

      <div class="pd-styles__box">
        <VcHint data-styles-agent-hint>{{ $t("SITE_BUILDER.DESIGNER.THEME.STYLES_AGENT_HINT") }}</VcHint>
        <VcHint
          v-if="otherCount"
          data-styles-agent-count
        >
          {{ $t("SITE_BUILDER.DESIGNER.THEME.STYLES_AGENT_COUNT", { count: otherCount }) }}
        </VcHint>
      </div>
    </template>
  </div>
</template>

<script setup lang="ts">
import { computed, inject, ref } from "vue";
import { useI18n } from "vue-i18n";
import { VcButton, VcHint, VcInput, VcSelect } from "@vc-shell/framework/ui";
import type { PaletteTokens } from "../previewMessages";
import { humanize } from "../schema";
import { tokenOptions } from "../themeLook";
import {
  FONT_FAMILY,
  FONT_FILE_TYPES,
  FONT_WEIGHTS,
  MAX_FONTS,
  SHADOWS,
  STYLE_CHOICES,
  basicTokens,
  normalizeStyleValue,
  otherTokenCount,
  styleRange,
  styleValueError,
  type StyleTokens,
  type ThemeFont,
} from "../themeStyles";
import { PickAssetKey } from "../types";
import type { ThemeLookState } from "../useThemeLook";

interface StyleField {
  token: string;
  type: string;
  label: string;
  /** None for a typed value. */
  options?: { value: string; label: string }[];
}

const props = defineProps<{ look: ThemeLookState; styleTokens?: StyleTokens; paletteTokens?: PaletteTokens }>();

const THEME = "SITE_BUILDER.DESIGNER.THEME";
const FONT_SOURCES = [
  { id: "google", label: `${THEME}.FONT_GOOGLE` },
  { id: "file", label: `${THEME}.FONT_FILE` },
] as const;
const DEFAULT_WEIGHTS = { google: [400, 700], file: [400] };

const { t, te } = useI18n({ useScope: "global" });
const pickAsset = inject(PickAssetKey, undefined);

const values = computed(() => props.look.look.value.styles.tokens ?? {});
const fonts = computed(() => props.look.look.value.styles.fonts ?? []);
const otherCount = computed(() => otherTokenCount(props.look.look.value.styles, props.styleTokens ?? {}));

const fields = computed<StyleField[]>(() =>
  basicTokens(props.styleTokens ?? {}).map((token) => {
    const { type } = props.styleTokens![token];
    return { token, type, label: tokenName(token), options: optionsOf(type, values.value[token]) };
  }),
);
const shadowOptions = computed(() => SHADOWS.map((value) => ({ value, label: t(`${THEME}.SHADOWS.${value}`) })));

/** A token newer than this designer reads as words. */
function tokenName(token: string) {
  const key = `${THEME}.STYLE_TOKENS.${token}`;
  return te(key) || te(key, "en") ? t(key) : humanize(token.replace(/^vc_/, ""));
}

function optionsOf(type: string, current?: string) {
  if (type === "font") return fonts.value.map(({ family }) => ({ value: family, label: family }));
  if (type === "color") return tokenOptions(props.paletteTokens?.light ?? [], props.look.look.value.light, current);
  return STYLE_CHOICES[type]?.map((value) => ({ value, label: type === "text-transform" ? t(`${THEME}.LETTER_CASES.${value}`) : value }));
}

function normalize({ token, type }: StyleField) {
  const value = values.value[token];
  if (value) props.look.styles.setToken(token, normalizeStyleValue(type, value));
}

const newFont = ref<{ source: ThemeFont["source"]; family: string; weights: number[]; italic: boolean }>({
  source: "google",
  family: "",
  weights: DEFAULT_WEIGHTS.google,
  italic: false,
});
const familyValid = computed(() => FONT_FAMILY.test(newFont.value.family.trim()));

function selectSource(source: ThemeFont["source"]) {
  newFont.value = { ...newFont.value, source, weights: DEFAULT_WEIGHTS[source] };
}

/** A font file has one weight, a Google font several. */
function toggleWeight(weight: number) {
  const { source, weights } = newFont.value;
  const others = weights.filter((x) => x !== weight);
  if (source === "file") newFont.value.weights = [weight];
  else if (others.length === weights.length) newFont.value.weights = [...weights, weight].sort((a, b) => a - b);
  else if (others.length) newFont.value.weights = others;
}

async function add() {
  const { source, weights, italic } = newFont.value;
  const family = newFont.value.family.trim();
  if (source === "google") {
    props.look.styles.addFont({ source, family, weights, ...(italic ? { italic } : {}) });
  } else {
    const url = await pickAsset?.(FONT_FILE_TYPES);
    if (!url) return;
    props.look.styles.addFont({ source, family, files: [{ url, weight: weights[0], ...(italic ? { style: "italic" } : {}) }] });
  }
  newFont.value.family = source === "google" ? "" : family;
}

function describeFont(font: ThemeFont) {
  const weights = font.source === "google" ? (font.weights ?? [400]) : font.files.map((x) => x.weight ?? 400);
  return [t(`${THEME}.${font.source === "google" ? "FONT_GOOGLE" : "FONT_FILE"}`), weights.join(", ")].join(" · ");
}
</script>

<style lang="scss" scoped>
.pd-styles {
  &__box {
    display: flex;
    flex-direction: column;
    align-items: stretch;
    gap: 8px;
    padding: 8px;
    border: 1px solid var(--neutrals-200);
    border-radius: 8px;
  }

  &__title {
    font-weight: 600;
    color: var(--neutrals-900);
  }

  &__font {
    display: flex;
    align-items: center;
    gap: 8px;
  }

  &__font-text {
    display: flex;
    flex: 1;
    flex-direction: column;
    min-width: 0;
    color: var(--neutrals-900);
  }

  &__note {
    color: var(--neutrals-500);
    font-size: 12px;
  }

  &__choices {
    display: flex;
    flex-wrap: wrap;
    gap: 4px;
  }

  &__choice {
    padding: 2px 8px;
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

  &__field {
    display: flex;
    flex-direction: column;
    gap: 4px;
  }

  &__error {
    color: var(--danger-600);
  }
}
</style>
