<template>
  <div
    ref="root"
    class="pd-design-scene"
    :data-design-scene="design"
    :aria-busy="state === 'loading' || state === 'connecting'"
  >
    <!-- a scene off screen drops its document, as every one carries the storefront's whole CSS -->
    <iframe
      v-if="srcdoc && visible"
      class="pd-design-scene__frame"
      :srcdoc="srcdoc"
      sandbox=""
      tabindex="-1"
      aria-hidden="true"
      :width="SCENE_WIDTH"
      :height="SCENE_HEIGHT"
      :style="{ transform: `scale(${scale})` }"
    />
    <p
      v-else-if="!srcdoc && message"
      class="pd-design-scene__message"
      :title="message"
    >
      <VcIcon
        icon="lucide-eye-off"
        size="m"
      />
      <span class="tw-sr-only">{{ message }}</span>
    </p>
  </div>
</template>

<script setup lang="ts">
import { computed, ref, watch } from "vue";
import { useI18n } from "vue-i18n";
import { useElementSize, useIntersectionObserver, watchDebounced } from "@vueuse/core";
import { VcIcon } from "@vc-shell/framework/ui";
import { SCENE_HEIGHT, SCENE_WIDTH } from "../designScene";
import type { DesignScene } from "../useDesignScenes";

const props = defineProps<{
  /** A built-in design's name or an own design's slug. */
  design: string;
  /** Draws the design's scene as of now. */
  scene: (design: string) => Promise<DesignScene>;
  /** Changes when the design's look or CSS does, so a shown scene is drawn again. */
  revision?: string;
}>();

const { t } = useI18n({ useScope: "global" });

const root = ref<HTMLElement>();
const { width } = useElementSize(root);
const scale = computed(() => (width.value ? width.value / SCENE_WIDTH : 0));

const visible = ref(false);
useIntersectionObserver(root, ([entry]) => (visible.value = !!entry?.isIntersecting));

type State = "idle" | "loading" | "ready" | "connecting" | "unsupported" | "unbuilt" | "failed";
const state = ref<State>("idle");
const srcdoc = ref<string>();
// The revision drawn, or being drawn; a scene off screen is drawn once it shows.
let drawn: string | undefined;
let drawing = 0;

async function draw() {
  const revision = `${props.design}\0${props.revision ?? ""}`;
  if (!visible.value || drawn === revision) return;
  drawn = revision;
  const at = ++drawing;
  if (!srcdoc.value) state.value = "loading";
  try {
    const next = await props.scene(props.design);
    if (at !== drawing) return;
    // A preview that reloads draws again once it is back: the scene drawn stays until then.
    if ("unavailable" in next && next.unavailable === "connecting" && srcdoc.value) return;
    srcdoc.value = "srcdoc" in next ? next.srcdoc : undefined;
    state.value = "srcdoc" in next ? "ready" : next.unavailable;
  } catch (e) {
    if (at !== drawing) return;
    console.warn("[site-builder] A design's scene is not drawn", e);
    srcdoc.value = undefined;
    state.value = "failed";
    drawn = undefined;
  }
}

watch([visible, () => props.design], () => void draw(), { immediate: true });
// An edited look shows once the edits pause, not on every step of a color picker.
watchDebounced(
  () => props.revision,
  () => void draw(),
  { debounce: 400 },
);

const message = computed(() => {
  switch (state.value) {
    case "unbuilt":
      return t("SITE_BUILDER.DESIGNER.THEME.DESIGN.SCENE_NOT_BUILT");
    case "unsupported":
    case "failed":
      return t("SITE_BUILDER.DESIGNER.THEME.DESIGN.SCENE_UNAVAILABLE");
    default:
      return "";
  }
});
</script>

<style lang="scss" scoped>
.pd-design-scene {
  position: relative;
  overflow: hidden;
  aspect-ratio: 3 / 2;
  border-radius: 4px;
  background: var(--neutrals-100);

  &__frame {
    position: absolute;
    top: 0;
    left: 0;
    border: 0;
    transform-origin: 0 0;
    pointer-events: none;
  }

  &__message {
    display: flex;
    align-items: center;
    justify-content: center;
    height: 100%;
    margin: 0;
    color: var(--neutrals-600);
  }
}
</style>
