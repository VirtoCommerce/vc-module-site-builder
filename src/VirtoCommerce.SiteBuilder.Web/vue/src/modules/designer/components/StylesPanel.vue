<template>
  <div class="pd-styles">
    <VcHint v-if="!fields.length">{{ $t(styleTokens ? "SITE_BUILDER.DESIGNER.THEME.STYLES_UNSUPPORTED" : "SITE_BUILDER.DESIGNER.THEME.STYLES_PENDING") }}</VcHint>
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
            :hint="$t('SITE_BUILDER.DESIGNER.THEME.FONT_FAMILY_ERROR')"
            :error="familyError"
            :error-message="familyError ? $t('SITE_BUILDER.DESIGNER.THEME.FONT_FAMILY_ERROR') : undefined"
          />
        </div>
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
        <VcHint v-if="fontsFull">{{ $t("SITE_BUILDER.DESIGNER.THEME.FONT_LIMIT", { max: MAX_FONTS }) }}</VcHint>
        <VcHint v-if="filesFull">{{ $t("SITE_BUILDER.DESIGNER.THEME.FONT_FILE_LIMIT", { max: MAX_FONT_FILES }) }}</VcHint>
        <VcButton
          size="sm"
          variant="secondary"
          :disabled="!familyValid || fontsFull || filesFull || (newFont.source === 'file' && !pickAsset)"
          data-font-add
          @click="add"
        >
          {{ $t(newFont.source === "google" ? "SITE_BUILDER.DESIGNER.THEME.FONT_ADD" : "SITE_BUILDER.DESIGNER.THEME.FONT_ADD_FILE") }}
        </VcButton>
      </div>

      <div
        v-for="field in fields"
        :key="field.token"
        :data-style-token="field.token"
        class="pd-styles__field"
      >
        <div
          v-if="field.type === 'color'"
          class="pd-styles__token"
        >
          <span
            class="pd-styles__swatch"
            :style="{ background: palette?.colors[values[field.token]] }"
          />
          <VcSelect
            :model-value="values[field.token]"
            :label="field.label"
            :placeholder="$t('SITE_BUILDER.DESIGNER.THEME.STYLE_DEFAULT')"
            :options="field.options"
            :option-value="tokenOptionValue"
            :option-label="tokenOptionLabel"
            size="small"
            searchable
            clearable
            emit-value
            @update:model-value="look.styles.setToken(field.token, ($event as string) ?? null)"
          />
        </div>
        <VcSelect
          v-else-if="field.options"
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
        <VcInput
          v-else
          :model-value="inputText(field)"
          :label="field.label"
          :placeholder="$t('SITE_BUILDER.DESIGNER.THEME.STYLE_DEFAULT')"
          size="small"
          clearable
          :hint="rangeHint(field)"
          :error="invalid(field)"
          :error-message="invalid(field) ? rangeHint(field) : undefined"
          @update:model-value="input(field, $event as string | null)"
          @blur="typed = undefined"
        />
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
import { computed, inject, onUnmounted, ref, watchEffect } from "vue";
import { useI18n } from "vue-i18n";
import { VcButton, VcHint, VcInput, VcSelect } from "@vc-shell/framework/ui";
import { tokenOptions, type TokenOption } from "../themeLook";
import {
  FONT_FAMILY,
  FONT_FILE_TYPES,
  FONT_WEIGHTS,
  MAX_FONTS,
  MAX_FONT_FILES,
  MAX_LETTER_SPACING_EM,
  SHADOWS,
  STYLE_CHOICES,
  basicTokens,
  normalizeStyleValue,
  otherTokenCount,
  sameFace,
  styleRange,
  styleTokenLabel,
  styleValueError,
  withCurrentOption,
  type StyleTokens,
  type ThemeFont,
} from "../themeStyles";
import { PaletteTokensKey, PickAssetKey } from "../types";
import type { ThemeLookState } from "../useThemeLook";

interface StyleField {
  token: string;
  type: string;
  label: string;
  options?: TokenOption[];
}

const props = defineProps<{ look: ThemeLookState; styleTokens?: StyleTokens }>();

const THEME = "SITE_BUILDER.DESIGNER.THEME";
const FONT_SOURCES = [
  { id: "google", label: `${THEME}.FONT_GOOGLE` },
  { id: "file", label: `${THEME}.FONT_FILE` },
] as const;
const DEFAULT_WEIGHTS = { google: [400, 700], file: [400] };

const { t, te } = useI18n({ useScope: "global" });
const pickAsset = inject(PickAssetKey, undefined);
const palette = inject(PaletteTokensKey, undefined);

const values = computed(() => props.look.look.value.styles.tokens ?? {});
const fonts = computed(() => props.look.look.value.styles.fonts ?? []);
const otherCount = computed(() => otherTokenCount(props.look.look.value.styles, props.styleTokens ?? {}));

// A token the storefront no longer has is refused on save, so it shows to be cleared, as the palette's do.
const fields = computed<StyleField[]>(() => {
  const tokens = props.styleTokens ?? {};
  const basic = basicTokens(tokens);
  const unknown = basic.length ? Object.keys(values.value).filter((token) => !tokens[token]) : [];
  return [
    ...basic.map((token) => ({ token, type: tokens[token].type, label: styleTokenLabel(token, translated), options: optionsOf(tokens[token].type, values.value[token]) })),
    ...unknown.map((token) => ({ token, type: "", label: [token, t(`${THEME}.STYLE_UNKNOWN`)].join(" · ") })),
  ];
});
const shadowOptions = computed(() => SHADOWS.map((value) => ({ value, label: t(`${THEME}.SHADOWS.${value}`) })));

function translated(key: string) {
  return te(key) || te(key, "en") ? t(key) : undefined;
}

function optionsOf(type: string, current?: string) {
  if (type === "color") return tokenOptions(palette?.value.tokens ?? [], palette?.value.colors ?? {}, current);
  const options =
    type === "font"
      ? fonts.value.map(({ family }) => ({ value: family, label: family }))
      : STYLE_CHOICES[type]?.map((value) => ({ value, label: type === "text-transform" ? t(`${THEME}.LETTER_CASES.${value}`) : value }));
  return withCurrentOption(options, current);
}

const tokenOptionValue = (x: TokenOption) => x.value;
const tokenOptionLabel = (x: TokenOption) => (x.unknown ? [x.label, t(`${THEME}.UNKNOWN_TOKEN`)].join(" · ") : x.label);

// The input keeps the text typed while the preview gets it with its unit: "1" shown as "1px" would become "1px2".
// It shows only while the token still has the value it had after the input, so a value changed from elsewhere shows instead.
const typed = ref<{ token: string; text: string; value: string | null }>();

const typedShown = (token: string) => (typed.value?.token === token && typed.value.value === (values.value[token] ?? null) ? typed.value : undefined);

const inputText = ({ token }: StyleField) => typedShown(token)?.text ?? values.value[token] ?? "";

const invalid = (field: StyleField) => {
  const text = inputText(field);
  return !!text && styleValueError(field.type, normalizeStyleValue(field.type, text));
};

const rangeHint = ({ type }: StyleField) => {
  if (type === "letter-spacing") return t(`${THEME}.STYLE_LETTER_SPACING`, { max: MAX_LETTER_SPACING_EM });
  const range = styleRange(type);
  return range ? t(`${THEME}.STYLE_RANGE`, range) : undefined;
};

// A value out of range stays in the field only: the preview keeps the token's last valid value. A save would store
// that value while the field shows another, so the designer saves nothing until the field is corrected or left.
const outOfRange = computed(() => fields.value.find((field) => !!typedShown(field.token) && invalid(field))?.label);
watchEffect(() => props.look.styles.markOutOfRange(outOfRange.value));
onUnmounted(() => props.look.styles.markOutOfRange(undefined));

function input({ token, type }: StyleField, text: string | null) {
  const value = text ? normalizeStyleValue(type, text) || null : null;
  const valid = !value || !styleValueError(type, value);
  typed.value = text ? { token, text, value: valid ? value : (values.value[token] ?? null) } : undefined;
  if (valid) props.look.styles.setToken(token, value);
}

const newFont = ref<{ source: ThemeFont["source"]; family: string; weights: number[]; italic: boolean }>({
  source: "google",
  family: "",
  weights: DEFAULT_WEIGHTS.google,
  italic: false,
});
const familyValid = computed(() => FONT_FAMILY.test(newFont.value.family.trim()));
const familyError = computed(() => !!newFont.value.family && !familyValid.value);
const fontsFull = computed(() => fonts.value.length >= MAX_FONTS && !fonts.value.some((x) => x.family === newFont.value.family.trim()));
const filesFull = computed(() => {
  const { source, family, weights, italic } = newFont.value;
  const font = fonts.value.find((x) => x.family === family.trim());
  const face = { weight: weights[0], style: italic ? "italic" : undefined };
  return source === "file" && font?.source === "file" && font.files.length >= MAX_FONT_FILES && !font.files.some((x) => sameFace(x, face));
});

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
  const italic = t(`${THEME}.FONT_ITALIC`);
  if (font.source === "file") {
    const files = font.files.map((x) => [x.weight ?? 400, ...(x.style === "italic" ? [italic.toLocaleLowerCase()] : [])].join(" "));
    return [t(`${THEME}.FONT_FILE`), files.join(", ")].join(" · ");
  }
  const weights = Array.isArray(font.weights) ? font.weights : [400];
  return [t(`${THEME}.FONT_GOOGLE`), weights.join(", "), ...(font.italic ? [italic] : [])].join(" · ");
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

  &__token {
    display: flex;
    align-items: flex-end;
    gap: 8px;

    > :last-child {
      flex: 1;
      min-width: 0;
    }
  }

  &__swatch {
    flex: none;
    width: 28px;
    height: 28px;
    margin-bottom: 2px;
    border: 1px solid var(--neutrals-300);
    border-radius: 6px;
    background-image: linear-gradient(45deg, var(--neutrals-100) 25%, transparent 25%, transparent 75%, var(--neutrals-100) 75%);
    background-size: 8px 8px;
  }
}
</style>
