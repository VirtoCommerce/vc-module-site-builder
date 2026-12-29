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
import { computed, ref } from "vue";
import { useI18n } from "vue-i18n";
import { useElementSize, useIntersectionObserver } from "@vueuse/core";
import { VcIcon } from "@vc-shell/framework/ui";
import { SCENE_HEIGHT, SCENE_WIDTH } from "../designScene";
import { useDesignScene } from "../useDesignScene";
import type { DesignScene } from "../useDesignScenes";

const props = defineProps<{
  /** A built-in design's name or an own design's slug. */
  design: string;
  /** Draws the design's scene as of now, unless it is no longer wanted when its turn comes. */
  scene: (design: string, wanted: () => boolean) => Promise<DesignScene | undefined>;
  /** Changes when the design's look or CSS does, so a shown scene is drawn again. */
  revision?: string;
}>();

const { t } = useI18n({ useScope: "global" });

const root = ref<HTMLElement>();
const { width } = useElementSize(root);
const scale = computed(() => (width.value ? width.value / SCENE_WIDTH : 0));

const visible = ref(false);
useIntersectionObserver(root, (entries) => (visible.value = !!entries[entries.length - 1]?.isIntersecting));

const { state, srcdoc } = useDesignScene({
  design: () => props.design,
  revision: () => props.revision,
  visible: () => visible.value,
  scene: (design, wanted) => props.scene(design, wanted),
});

const message = computed(() => {
  switch (state.value) {
    case "unbuilt":
      return t("SITE_BUILDER.DESIGNER.THEME.DESIGN.SCENE_NOT_BUILT");
    case "unsupported":
    case "unanswered":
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
