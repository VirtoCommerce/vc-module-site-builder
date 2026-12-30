<template>
  <div class="pd-design">
    <div role="status">
      <VcHint :class="{ 'pd-design__error': status === 'failed' || status === 'unread' }">{{ message }}</VcHint>
    </div>
    <p
      v-if="design.error.value"
      class="pd-design__error"
    >
      {{ $t("SITE_BUILDER.DESIGNER.THEME.DESIGN.COMPILE_ERROR", { error: design.error.value }) }}
    </p>
    <ul
      v-if="problems.length"
      class="pd-design__problems"
    >
      <li
        v-for="(problem, index) in problems"
        :key="index"
        class="pd-design__problem"
      >
        <code
          v-if="problem.place"
          class="pd-design__place"
          >{{ problem.place }}</code
        >
        <span>{{ problem.text }}</span>
      </li>
    </ul>
    <template v-if="design.hints.value.length">
      <button
        type="button"
        class="pd-design__toggle"
        :aria-expanded="hintsShown"
        :aria-controls="`${id}-hints`"
        data-design-hints
        @click="hintsShown = !hintsShown"
      >
        <span>{{ $t("SITE_BUILDER.DESIGNER.THEME.DESIGN.HINTS") }} {{ design.hints.value.length }}</span>
        <VcIcon
          icon="lucide-chevron-down"
          size="s"
          class="pd-design__chevron"
        />
      </button>
      <ul
        v-show="hintsShown"
        :id="`${id}-hints`"
        class="pd-design__problems"
      >
        <li
          v-for="(hint, index) in design.hints.value"
          :key="index"
          class="pd-design__problem pd-design__problem--hint"
        >
          <code
            v-if="hint.file"
            class="pd-design__place"
            >{{ place(hint) }}</code
          >
          <span>{{ hint.message }}</span>
        </li>
      </ul>
    </template>
    <div
      v-if="status === 'unread'"
      class="pd-design__actions"
    >
      <VcButton
        size="sm"
        variant="secondary"
        icon="lucide-refresh-cw"
        @click="design.retry()"
      >
        {{ $t("SITE_BUILDER.DESIGNER.RULES.RETRY") }}
      </VcButton>
    </div>
    <div
      v-else-if="design.maySave && status !== 'unsupported'"
      class="pd-design__actions"
    >
      <VcButton
        size="sm"
        variant="secondary"
        icon="lucide-refresh-cw"
        :disabled="!connected"
        @click="design.rebuild()"
      >
        {{ $t("SITE_BUILDER.DESIGNER.THEME.DESIGN.REBUILD") }}
      </VcButton>
    </div>
  </div>
</template>

<script setup lang="ts">
import { computed, ref, useId } from "vue";
import { useI18n } from "vue-i18n";
import { VcButton, VcHint, VcIcon } from "@vc-shell/framework/ui";
import type { ThemeDesignState } from "../useThemeDesign";

const props = defineProps<{
  design: ThemeDesignState;
  /** The preview is connected, so a rebuild reaches it. */
  connected: boolean;
}>();

const { t } = useI18n({ useScope: "global" });

const id = useId();
const hintsShown = ref(false);

const status = computed(() => props.design.status.value);

// a problem of the whole file has the line 0
const place = ({ file, line }: { file: string; line: number }) => (line ? `${file}:${line}` : file);

// The preview's violations name the source and its line; the server's refusals name the line of the CSS in their text.
const problems = computed(() => [
  ...props.design.violations.value.map((x) => ({ place: place(x), text: x.message })),
  ...(props.design.refused.value ?? []).map((text) => ({ place: "", text })),
]);

// A save refused for no reason given, or that never reached the server, has nothing in the sources to fix.
const message = computed(() => {
  switch (status.value) {
    case "unread":
      return t("SITE_BUILDER.DESIGNER.THEME.DESIGN.READ_FAILED");
    case "building":
      return t("SITE_BUILDER.DESIGNER.THEME.DESIGN.BUILDING");
    case "failed":
      return problems.value.length || props.design.error.value
        ? t("SITE_BUILDER.DESIGNER.THEME.DESIGN.FAILED")
        : t("SITE_BUILDER.DESIGNER.THEME.DESIGN.SAVE_FAILED");
    case "stale":
      return t("SITE_BUILDER.DESIGNER.THEME.DESIGN.STALE");
    case "rebuild":
      return t("SITE_BUILDER.DESIGNER.THEME.DESIGN.REBUILD_NEEDED", {
        built: props.design.design.value?.build?.builtWith ?? "",
        current: props.design.frontendVersion.value ?? "",
      });
    case "unsupported":
      return t("SITE_BUILDER.DESIGNER.THEME.DESIGN.UNSUPPORTED");
    default:
      return t("SITE_BUILDER.DESIGNER.THEME.DESIGN.BUILT");
  }
});
</script>

<style lang="scss" scoped>
.pd-design {
  display: flex;
  flex-direction: column;
  gap: 8px;

  &__error {
    margin: 0;
    color: var(--danger-600);
  }

  &__problems {
    display: flex;
    flex-direction: column;
    gap: 4px;
    margin: 0;
    padding: 0;
    list-style: none;
  }

  &__problem {
    display: flex;
    flex-direction: column;
    gap: 2px;
    color: var(--danger-600);
    font-size: 13px;
    overflow-wrap: anywhere;

    &--hint {
      color: var(--neutrals-700);
    }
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
    color: var(--neutrals-600);
    font-size: 13px;
    text-align: start;
    cursor: pointer;
  }

  &__chevron {
    flex-shrink: 0;
    margin-inline-start: auto;
    color: var(--neutrals-500);

    .pd-design__toggle[aria-expanded="true"] & {
      transform: rotate(180deg);
    }
  }

  &__place {
    color: var(--neutrals-600);
    font-size: 12px;
  }

  &__actions {
    display: flex;
    gap: 8px;
  }
}
</style>
