<template>
  <VcBlade
    :width="sitePanel ? '60%' : '100%'"
    :class="{ 'pd-full-view': fullViewOn, 'pd-own-actions': ownActions }"
    :title="title"
    :subtitle="subtitle"
    :toolbar-items="toolbar"
    :modified="unsaved"
    :loading="(!!param && !group && !openFailed) || designer.busy.value === 'loading' || designer.busy.value === 'restoring' || merging"
  >
    <div
      v-if="!designerShown"
      class="pd-message"
    >
      <VcIcon
        icon="lucide-triangle-alert"
        size="xxl"
        variant="danger"
      />
      <p>{{ $t(archived ? "SITE_BUILDER.DESIGNER.ARCHIVED" : "SITE_BUILDER.DESIGNER.LOAD_FAILED") }}</p>
    </div>

    <div
      v-else
      ref="designerRoot"
      class="pd"
      :class="{ 'pd--fullscreen': device === 'fullscreen', 'pd--full-view': fullView }"
      :inert="merging"
    >
      <div class="pd__left">
        <p
          v-if="designer.shared.value"
          class="pd__notice"
        >
          <VcIcon
            icon="lucide-link"
            size="s"
          />
          {{ $t("SITE_BUILDER.DESIGNER.EDITING_SHARED") }}
        </p>
        <p
          v-else-if="designer.templateIsNew.value"
          class="pd__notice"
        >
          <VcIcon
            icon="lucide-info"
            size="s"
          />
          {{ $t("SITE_BUILDER.DESIGNER.TEMPLATES.NEW") }}
        </p>
        <div
          role="tablist"
          class="pd__modes"
        >
          <button
            v-for="m in shownModes"
            :key="m.id"
            type="button"
            role="tab"
            class="pd__mode"
            :class="{ 'pd__mode--on': mode === m.id }"
            :aria-selected="mode === m.id"
            @click="mode = m.id"
          >
            <VcIcon
              :icon="m.icon"
              size="s"
            />
            {{ $t(m.label) }}
          </button>
        </div>
        <SectionTree
          v-show="mode === 'sections'"
          :designer="designer"
          :custom-sections-notice="customSectionsNotice"
          @hover="(id) => bridge.send({ type: 'hover', sectionId: id })"
          @preview-section="previewSection"
          @paste="pasteFromClipboard"
          @save-shared="sharedName = ''"
          @remove-checked="removeChecked"
        />
        <ThemePanel
          v-if="mode === 'theme'"
          :look="look"
          :store-id="designer.storeId.value"
          :palette-tokens="designer.handshake.value?.paletteTokens"
          :style-tokens="designer.handshake.value?.styleTokens"
          :overridden="whiteLabeled"
          :design="previewing ? undefined : themeDesign"
          :preview-connected="bridge.connected.value"
          :scenes="scenes"
          :presets="storefrontPresets"
          @reset-design-look="resetDesignLook"
          @open-design="openDesign"
        />
        <SharedPanel
          v-if="mode === 'shared'"
          ref="sharedPanel"
          :store-id="designer.storeId.value"
          :can-insert="designer.canPlaceShared.value"
          @insert="insertShared"
          @edit="(component) => editShared(component.id)"
        />
      </div>

      <main class="pd__canvas">
        <div class="pd__canvas-bar">
          <template v-if="fullView">
            <VcButton
              variant="ghost"
              size="icon-sm"
              icon="lucide-minimize-2"
              :title="$t('SITE_BUILDER.DESIGNER.EXIT_FULL_VIEW')"
              :aria-label="$t('SITE_BUILDER.DESIGNER.EXIT_FULL_VIEW')"
              @click="fullView = false"
            />
            <nav
              v-if="parentCrumbs.length"
              class="pd__crumbs"
              :aria-label="$t('SITE_BUILDER.DESIGNER.BACK')"
            >
              <template
                v-for="crumb in parentCrumbs"
                :key="crumb.id"
              >
                <button
                  type="button"
                  class="pd__crumb"
                  @click="closeChildren(crumb.id)"
                >
                  {{ crumb.title }}
                </button>
                <VcIcon
                  icon="lucide-chevron-right"
                  size="xs"
                  class="pd__crumb-sep"
                />
              </template>
            </nav>
            <span
              v-if="!switcherShown"
              class="pd__name"
            >
              <strong>{{ title }}</strong>
              <small>{{ subtitle }}</small>
            </span>
          </template>
          <TemplateSwitcher
            v-if="switcherShown"
            :current="designer.templateKey.value ?? null"
            :page="homeTitle"
            :keys="usableTemplateKeys"
            :template-names="templateNames"
            :rule-count="(key) => rulesFor(rules.rules.value, key).length"
            :disabled="!!designer.busy.value"
            :notice="templateKeysNotice"
            :deleted="deletedTemplates"
            :may-delete="mayDeleteTemplates"
            @open="switchTo"
            @create="startCreate"
            @delete="deleteTemplateKey"
            @restore="restoreTemplateKey"
          />
          <EntityPicker
            v-if="designer.pageType.value && catalog"
            :model-value="previewed?.id"
            :type="designer.pageType.value"
            :catalog="catalog"
            @picked="pickEntity"
          />
          <span
            v-if="inEffect"
            class="pd__status"
            :class="inEffect.other ? 'pd__status--changes' : 'pd__status--pending'"
            :title="inEffect.title"
          >
            {{ inEffect.text }}
          </span>
          <template v-if="previewing">
            <span
              class="pd__status pd__status--viewing"
              :title="previewing.description"
            >
              <VcIcon
                icon="lucide-history"
                size="xs"
              />
              {{
                $t("SITE_BUILDER.DESIGNER.HISTORY.VIEWING", {
                  version: previewing.label,
                  date: previewing.date ? new Date(previewing.date).toLocaleString(undefined, { month: "short", day: "numeric", hour: "2-digit", minute: "2-digit" }) : "",
                })
              }}
            </span>
            <VcButton
              size="sm"
              variant="secondary"
              icon="lucide-rotate-ccw"
              :disabled="unsaved || !!designer.busy.value"
              :title="unsaved ? $t('SITE_BUILDER.DESIGNER.HISTORY.UNSAVED') : undefined"
              @click="restoreVersion(previewing)"
            >
              {{ $t("SITE_BUILDER.DESIGNER.HISTORY.RESTORE") }}
            </VcButton>
            <VcButton
              size="sm"
              variant="ghost"
              icon="lucide-undo-2"
              @click="previewVersion(null)"
            >
              {{ $t("SITE_BUILDER.DESIGNER.HISTORY.BACK") }}
            </VcButton>
          </template>
          <span
            v-else
            class="pd__status"
            :class="`pd__status--${statusKind}`"
            >{{ $t(`SITE_BUILDER.DESIGNER.STATUS.${statusKind.toUpperCase()}`) }}</span
          >
          <span class="pd__spacer" />
          <VcDropdown
            v-if="languageSwitch"
            :model-value="menu === 'language'"
            :items="storeLanguages"
            :item-text="(x: string) => x"
            :is-item-active="(x: string) => x === editLanguage"
            floating
            placement="bottom-end"
            @update:model-value="(open: boolean) => (menu = open ? 'language' : undefined)"
            @item-click="pickLanguage"
          >
            <template #trigger="{ isActive, toggle }">
              <button
                type="button"
                class="pd__inspector pd__picker"
                :aria-expanded="isActive"
                :title="$t('SITE_BUILDER.DESIGNER.TRANSLATION.LANGUAGE')"
                :aria-label="$t('SITE_BUILDER.DESIGNER.TRANSLATION.LANGUAGE')"
                @click="toggle"
              >
                <VcIcon
                  icon="lucide-languages"
                  size="s"
                />
                {{ editLanguage }}
              </button>
            </template>
          </VcDropdown>
          <VcDropdown
            v-if="previewAs.allowed.value && previewAs.users.value.length"
            :model-value="menu === 'user'"
            :items="[{ id: null, name: $t('SITE_BUILDER.DESIGNER.PREVIEW_AS.ANONYMOUS') }, ...previewAs.users.value]"
            :item-text="(x: { name: string }) => x.name"
            :is-item-active="(x: { id: string | null }) => x.id === previewAs.userId.value"
            floating
            placement="bottom-end"
            @update:model-value="(open: boolean) => (menu = open ? 'user' : undefined)"
            @item-click="(x: { id: string | null }) => previewUser(x.id)"
          >
            <template #trigger="{ isActive, toggle }">
              <button
                type="button"
                class="pd__inspector pd__picker"
                :class="{ 'pd__inspector--on': !!previewAs.userId.value }"
                :aria-expanded="isActive"
                :title="previewAs.userId.value ? $t('SITE_BUILDER.DESIGNER.PREVIEW_AS.CLICKS_BLOCKED') : $t('SITE_BUILDER.DESIGNER.PREVIEW_AS.TITLE')"
                :aria-label="$t('SITE_BUILDER.DESIGNER.PREVIEW_AS.TITLE')"
                @click="toggle"
              >
                <VcIcon
                  :icon="previewAs.userId.value ? 'lucide-user-round-check' : 'lucide-user-round'"
                  size="s"
                />
                <span class="pd__picker-name">{{ previewAs.user.value?.name ?? $t("SITE_BUILDER.DESIGNER.PREVIEW_AS.ANONYMOUS") }}</span>
              </button>
            </template>
          </VcDropdown>
          <button
            type="button"
            class="pd__inspector"
            :class="{ 'pd__inspector--on': inspector }"
            :aria-pressed="inspector"
            :title="`${$t(inspector ? 'SITE_BUILDER.DESIGNER.INSPECTOR_OFF' : 'SITE_BUILDER.DESIGNER.INSPECTOR_ON')} (Shift+I)`"
            :aria-label="$t(inspector ? 'SITE_BUILDER.DESIGNER.INSPECTOR_OFF' : 'SITE_BUILDER.DESIGNER.INSPECTOR_ON')"
            @click="toggleInspector"
          >
            <VcIcon
              icon="lucide-square-dashed-mouse-pointer"
              size="s"
            />
          </button>
          <div
            v-if="designer.can('color-scheme')"
            role="radiogroup"
            class="pd__devices pd__schemes"
            :aria-label="$t('SITE_BUILDER.DESIGNER.COLOR_SCHEME')"
          >
            <button
              v-for="s in COLOR_SCHEMES"
              :key="s.id"
              type="button"
              role="radio"
              class="pd__device"
              :class="{ 'pd__device--on': colorScheme === s.id }"
              :aria-checked="colorScheme === s.id"
              :title="$t(s.label)"
              :aria-label="$t(s.label)"
              @click="colorScheme = s.id"
            >
              <VcIcon
                :icon="s.icon"
                size="s"
              />
            </button>
          </div>
          <div
            role="radiogroup"
            class="pd__devices"
            :aria-label="$t('SITE_BUILDER.DESIGNER.DEVICE')"
          >
            <button
              v-for="d in devices"
              :key="d.id"
              type="button"
              role="radio"
              class="pd__device"
              :class="{ 'pd__device--on': device === d.id }"
              :aria-checked="device === d.id"
              :title="$t(d.label)"
              :aria-label="$t(d.label)"
              @click="device = d.id"
            >
              <VcIcon
                :icon="d.icon"
                size="s"
              />
            </button>
          </div>
          <div
            v-if="ownActions"
            class="pd__actions"
          >
            <VcButton
              v-for="action in barActions"
              :key="action.id"
              :variant="action.variant"
              :size="action.label ? 'sm' : 'icon-sm'"
              :icon="action.label ? undefined : action.icon"
              :disabled="!!action.disabled"
              :title="action.title"
              :aria-label="action.title"
              @click="action.clickHandler?.()"
            >
              {{ action.label }}
            </VcButton>
          </div>
          <p
            v-if="viewing || used"
            ref="viewingBar"
            class="pd__viewing"
            role="status"
            tabindex="-1"
            data-design-viewing
            @blur="using = false"
          >
            <span>{{ viewing ?? used }}</span>
            <VcButton
              v-if="viewing && themeDesign.maySave"
              size="xs"
              :disabled="themeDesign.acting.value"
              @click="useOpenedDesign"
            >
              {{ $t("SITE_BUILDER.DESIGNER.THEME.DESIGN.USE_FOR_STORE") }}
            </VcButton>
          </p>
        </div>
        <div class="pd__stage">
          <div
            class="pd__frame"
            :class="`pd__frame--${device}`"
          >
            <!-- credentialless: the platform's pages require embedded documents to opt in to COEP, and an anonymous frame needs no opt-in from the storefront. -->
            <iframe
              v-if="url"
              ref="frame"
              credentialless
              :src="url"
              :title="$t('SITE_BUILDER.DESIGNER.PREVIEW')"
              @load="bridge.onFrameLoad"
            />
            <div
              v-if="url && bridge.unsupported.value"
              class="pd__frame-wait"
              role="alert"
            >
              <VcIcon
                icon="lucide-monitor-off"
                size="xl"
              />
              <p>{{ $t("SITE_BUILDER.DESIGNER.PREVIEW_UNSUPPORTED") }}</p>
            </div>
            <div
              v-else-if="url && !bridge.connected.value"
              class="pd__frame-wait"
              role="status"
            >
              <template v-if="!previewSlow">
                <VcIcon
                  icon="lucide-loader-circle"
                  size="xl"
                  class="pd__spin"
                />
                <p>{{ $t("SITE_BUILDER.DESIGNER.PREVIEW_LOADING") }}</p>
              </template>
              <template v-else>
                <VcIcon
                  icon="lucide-monitor-off"
                  size="xl"
                />
                <p>{{ $t("SITE_BUILDER.DESIGNER.PREVIEW_SLOW", { url: storefront?.url ?? "" }) }}</p>
                <VcButton
                  variant="secondary"
                  size="sm"
                  icon="lucide-refresh-cw"
                  @click="reloadPreview"
                >
                  {{ $t("SITE_BUILDER.DESIGNER.RELOAD_PREVIEW") }}
                </VcButton>
              </template>
            </div>
            <div
              v-else-if="!url && storefrontChecked"
              class="pd-message"
            >
              <VcIcon
                icon="lucide-monitor-off"
                size="xxl"
              />
              <p>{{ $t("SITE_BUILDER.DESIGNER.NO_STOREFRONT") }}</p>
            </div>
          </div>
        </div>
      </main>

      <div
        v-if="historyOpen"
        class="pd__right"
      >
        <VersionHistory
          ref="versionHistory"
          :source="historySource"
          :describe="describeVersion"
          :previewable="previewableVersion"
          :restore-refused="restoreRefused"
          :previewing="previewing?.id"
          :dirty="unsaved"
          :busy="!!designer.busy.value"
          :can-discard="hasDraft"
          @close="closeHistory"
          @preview="previewVersion"
          @restore="restoreVersion"
          @save="save"
          @discard="discardChanges"
          @discard-unsaved="discardUnsaved"
        />
      </div>
      <div
        v-else-if="rulesOpen && designer.templateKey.value && catalog && themeName"
        class="pd__right"
      >
        <RulesPanel
          :rules="rules"
          :type="designer.pageType.value!"
          :template-key="designer.templateKey.value"
          :keys="usableTemplateKeys"
          :template-names="templateNames"
          :catalog="catalog"
          :theme="themeName"
          :previewed="previewed"
          :picked="rulesChoice"
          :conditions="designer.handshake.value?.conditions"
          :built-in-templates="designer.handshake.value?.builtInTemplates"
          :readonly="!mayEditTemplates"
          @close="rulesOpen = false"
        />
      </div>
      <div
        v-else-if="designer.selection.value"
        class="pd__right"
      >
        <SettingsPanel
          :designer="designer"
          :selection="designer.selection.value"
          @close="designer.selection.value = null"
          @edit-shared="editShared"
          @copy="copySelected"
          @paste="pasteFromClipboard"
        />
      </div>
    </div>

    <VcPopup
      v-if="pasteText !== undefined"
      :model-value="true"
      :title="$t('SITE_BUILDER.DESIGNER.CLIPBOARD.PASTE_TITLE')"
      @close="pasteText = undefined"
    >
      <template #content>
        <div class="pd-dialog">
          <p>{{ $t("SITE_BUILDER.DESIGNER.CLIPBOARD.PASTE_HINT") }}</p>
          <VcTextarea
            v-model="pasteText"
            class="pd-dialog__code"
            :maxlength="LONG_TEXT_MAX_LENGTH"
          />
          <VcButton
            :disabled="!pasteText"
            @click="pasteText && pasteFrom(pasteText) && (pasteText = undefined)"
          >
            {{ $t("SITE_BUILDER.DESIGNER.CLIPBOARD.PASTE") }}
          </VcButton>
        </div>
      </template>
    </VcPopup>

    <VcPopup
      v-if="sharedName !== undefined"
      :model-value="true"
      :title="$t('SITE_BUILDER.DESIGNER.SELECT_MODE.SAVE_SHARED')"
      @close="sharedName = undefined"
    >
      <template #content>
        <div class="pd-dialog">
          <p>{{ $t("SITE_BUILDER.DESIGNER.SELECT_MODE.SAVE_SHARED_HINT") }}</p>
          <VcInput
            v-model="sharedName"
            :label="$t('SITE_BUILDER.DESIGNER.SELECT_MODE.NAME')"
            :maxlength="128"
            required
          />
          <VcButton
            :disabled="!sharedName?.trim() || savingShared"
            @click="saveShared"
          >
            {{ $t("SITE_BUILDER.DESIGNER.SAVE") }}
          </VcButton>
        </div>
      </template>
    </VcPopup>


    <SaveConflictDialog
      v-if="saveConflict"
      :conflict="saveConflict"
      v-bind="conflictLabels(saveConflict)"
      :changes-of="(row: ConflictRow) => conflictChanges(saveConflict!, row)"
      :busy="!!designer.busy.value"
      @merge="(picks) => save({ merge: picks, versions: conflictVersions(saveConflict!) })"
      @overwrite="save({ versions: conflictVersions(saveConflict!) })"
      @reload="loadTheirVersion"
      @close="saveConflict = undefined"
    />

    <DiscardDialog
      v-if="discarding"
      :options="discarding"
      :template="designer.themeFileOpen.value"
      :unsaved="unsaved"
      @discard="discardDrafts"
      @close="discarding = undefined"
    />

    <VcPopup
      v-if="keptOffer"
      :model-value="true"
      :title="$t('SITE_BUILDER.DESIGNER.KEPT_EDITS.TITLE')"
      @close="keptOffer?.answer()"
    >
      <template #content>
        <div class="pd-dialog pd-dialog--fit">
          <p>{{ $t("SITE_BUILDER.DESIGNER.KEPT_EDITS.MESSAGE", { time: keptOffer.time }) }}</p>
        </div>
      </template>
      <template #footer>
        <div class="tw-flex tw-flex-wrap tw-justify-end tw-gap-3">
          <VcButton
            variant="secondary"
            @click="keptOffer?.answer('discard')"
          >
            {{ $t("SITE_BUILDER.DESIGNER.KEPT_EDITS.DISCARD") }}
          </VcButton>
          <VcButton
            variant="primary"
            @click="keptOffer?.answer('restore')"
          >
            {{ $t("SITE_BUILDER.DESIGNER.KEPT_EDITS.RESTORE") }}
          </VcButton>
        </div>
      </template>
    </VcPopup>

    <VcPopup
      v-if="creating"
      :model-value="true"
      :title="$t('SITE_BUILDER.DESIGNER.TEMPLATES.CREATE_TITLE')"
      @close="creating = undefined"
    >
      <template #content>
        <div class="pd-dialog pd-dialog--fit">
          <p>{{ $t("SITE_BUILDER.DESIGNER.TEMPLATES.CREATE_HINT") }}</p>
          <VcInput
            v-model="creating.name"
            :label="$t('SITE_BUILDER.DESIGNER.TEMPLATES.NAME')"
            :hint="newKey ? $t('SITE_BUILDER.DESIGNER.TEMPLATES.SAVED_AS', { path: templatePath(themeName ?? '', newKey) }) : undefined"
            :error="!!newKeyError"
            :error-message="newKeyError"
            :maxlength="128"
            required
            @keydown.enter="createTemplate"
          />
          <VcButton
            :disabled="!newKey || newKeyTaken || creatingNow || !!designer.busy.value"
            @click="createTemplate"
          >
            {{ $t("SITE_BUILDER.DESIGNER.TEMPLATES.CREATE_BUTTON") }}
          </VcButton>
        </div>
      </template>
    </VcPopup>

    <VcPopup
      v-if="picking"
      v-model="picking"
      class="pd-picker"
      modal-width="tw-max-w-5xl"
      :title="$t('SITE_BUILDER.DESIGNER.PICK_ASSET')"
      is-mobile-fullscreen
      @close="picked(undefined)"
    >
      <template #content>
        <div class="pd-picker__body">
          <AssetsLibraryContent
            pickable
            :accept="pickTypes"
            @pick="picked"
          />
        </div>
      </template>
    </VcPopup>
  </VcBlade>
</template>

<script lang="ts" setup>
import { computed, h, inject, nextTick, onBeforeUnmount, onMounted, provide, ref, shallowRef, watch, watchEffect } from "vue";
import { useEventListener, useLocalStorage, useMediaQuery } from "@vueuse/core";
import { useI18n } from "vue-i18n";
import { useRouter } from "vue-router";
import { debounce } from "lodash-es";
import {
  AiAgentServiceKey,
  BladeMaximizedKey,
  BladeStackKey,
  hotkey,
  notification,
  useApiClient,
  useBeforeUnload,
  useBlade,
  useBladeStack,
  usePermissions,
  usePopup,
  useResponsive,
  useUser,
  type BladeDescriptor,
  type IBladeToolbar,
} from "@vc-shell/framework";
import { VcBlade, VcButton, VcDropdown, VcIcon, VcInput, VcPopup, VcTextarea } from "@vc-shell/framework/ui";
import { fromClipboard, toClipboard } from "../designer/clipboard";
import { SiteBuilderPageClient, type GroupedSiteBuilderPage, type SiteBuilderPermalinkUsage } from "../../api_client/virtocommerce.sitebuilder";
import VersionHistory from "../designer/components/VersionHistory.vue";
import { notifyPagesChanged, useUrlParams } from "../site-builder/composables";
import { canUnpublishAll, formatPageNames, getPublishConflicts } from "../site-builder/utilities/permalinkUsages";
import AssetsLibraryContent from "../asset-library/components/AssetsLibraryContent.vue";
import { PageAnchorsKey, PaletteTokensKey, PickAssetKey, StoreMenusKey, WhiteLabelingKey } from "../designer/types";
import { pageAnchors } from "../designer/anchors";
import { useDesigner } from "../designer/useDesigner";
import { resolveRefs, toDocument } from "../designer/document";
import { LONG_TEXT_MAX_LENGTH, byCodeUnit } from "../designer/json";
import { pageOnly } from "../designer/groups";
import { previewUrl, storefrontPage, usePreviewBridge } from "../designer/preview";
import {
  COLOR_SCHEMES,
  draftMessage,
  ensureCatalog,
  handshakeMessages,
  buildsThemes,
  catalogFrontendVersion,
  parseStoredCatalog,
  renderMessage,
  rulesPick,
  selectionFrom,
  type Catalog,
  type ColorScheme,
  type DraftMessage,
  type Loaded,
  type PageSubject,
  type RenderInput,
  type RenderMessage,
  type Resolved,
  type RulesPick,
  type StorefrontPresets,
} from "../designer/previewMessages";
import {
  loadStorefront,
  storeTheme,
  filePreviewUrl,
  signPreviewUrl,
  signThemePreviewUrl,
  gitFlowOf,
  fileHistory,
  historyStatus,
  contentHistory,
  contentVersion,
  restoreContentVersion,
  saveDesigner,
  storeMenus,
  filePageContent,
  currentCatalog,
  hasCatalog,
  uploadCatalog,
  searchCategories,
  searchPages,
  searchProducts,
  templateKeys,
  findFilePage,
  findTemplate,
  findLiveTemplate,
  customSectionTypes,
  findCustomSection,
  findLiveCustomSection,
  loadThemeFile,
  deleteTemplate,
  discardDesigner,
  TemplateInUseError,
  ApiError,
  type CatalogContext,
  type FilePage,
  type NamedEntity,
  type SharedComponent,
} from "../designer/api";
import { fieldsOf, humanize, itemTitle, newItem } from "../designer/schema";
import { propertyChange, propertyValue, sectionChanges, settingChange, type PropertyKind, type ValueChange, type ValueWords } from "../designer/conflictValues";
import {
  PAGE_CONTENT,
  PAGE_TYPES,
  TYPE_LABELS,
  alternateKey,
  alternateName,
  entityUrl,
  pageTypeOf,
  startingTemplate,
  templateEntry,
  templateNamesOf,
  templatePath,
  type PageType,
} from "../designer/templates";
import { rulesFor } from "../designer/rules";
import { useTemplateRules } from "../designer/templateRules";
import {
  THEME_FILES,
  THEME_ONLY_FILES,
  THEME_PARTS,
  fromGitVersion,
  historyItems,
  historyOffer,
  partLabel,
  type HistoryFile,
  type HistoryStatus,
  type HistoryVersion,
  type ThemePart,
} from "../designer/history";
import { hasThemeDraft, publishActions, themeErrors, themePublishButton, themePublishChanges, type ThemePublishLine } from "../designer/themePublication";
import { CatalogPendingError } from "../designer/designerSave";
import type { Field, Item, PageDocument, Schemas, SectionGroup, Selection } from "../designer/types";
import { deletedTemplateKeys, draftTemplates, draftedTemplateKeys, savedTemplatesReader, withoutDeleted } from "../designer/templateDrafts";
import { deleteConfirmation, describeReferences } from "../designer/templateDelete";
import { isCustomSectionPart, keptCustomSections, savedCustomSectionsReader, type CustomSectionType } from "../designer/customSections";
import { localizedSchemas } from "../designer/schemaLabels";
import TemplateSwitcher from "../designer/components/TemplateSwitcher.vue";
import EntityPicker from "../designer/components/EntityPicker.vue";
import RulesPanel from "../designer/components/RulesPanel.vue";
import SectionTree from "../designer/components/SectionTree.vue";
import SettingsPanel from "../designer/components/SettingsPanel.vue";
import ThemePanel from "../designer/components/ThemePanel.vue";
import SharedPanel from "../designer/components/SharedPanel.vue";
import { useSharedComponentDesigner } from "../site-builder/composables/usePageDesigner";
import { useGitHubMissingBanner } from "../site-builder/composables/useGitHubMissingBanner";
import { useThemeLook } from "../designer/useThemeLook";
import { useThemeDesign } from "../designer/useThemeDesign";
import { useDesignScenes } from "../designer/useDesignScenes";
import { sceneLookFiles } from "../designer/designScene";
import { catalogDesigns, designLabel, isOwnDesign } from "../designer/themeDesign";
import { useKeptEdits, type EditsSource } from "../designer/useKeptEdits";
import { usePreviewUser } from "../designer/usePreviewUser";
import { BRAND_FIELDS, BRAND_LABELS, LOOK_FILES, brandFile, tokenLabel, type BrandField } from "../designer/themeLook";
import { styleTokenLabel, stylesFile } from "../designer/themeStyles";
import { PERMISSIONS, refusedParts } from "../designer/permissions";
import { discardOptions, removedParts, type DiscardOption, type DiscardThemePart } from "../designer/discard";
import DiscardDialog from "../designer/components/DiscardDialog.vue";
import SaveConflictDialog from "../designer/components/SaveConflictDialog.vue";
import { SaveConflictError, conflictRows, conflictVersions, mergesItself, rowName, type ConflictRow, type RowLabels, type SaveConflict } from "../designer/saveConflict";
import type { SaveOptions } from "../designer/useDesigner";

defineBlade({
  name: "SiteBuilderDesigner",
  url: "/site-builder-designer",
});

const { t, te, locale } = useI18n({ useScope: "global" });
const { id: bladeId, param, query, onBeforeClose, openBlade } = useBlade();
const { showConfirmation } = usePopup();
const designer = useDesigner();
// The server checks the same permissions on Save and Discard.
const { hasAccess } = usePermissions();
const mayEditTheme = hasAccess(PERMISSIONS.theme);
const mayEditTemplates = hasAccess(PERMISSIONS.templates);
designer.groupsEditable.value = mayEditTheme;
// The tokens the storefront's panel shows are those the tab edits of an own design's presets; the rest of them it keeps.
const look = useThemeLook({ paletteTokens: () => designer.handshake.value?.paletteTokens });
const modes = [
  { id: "sections", icon: "lucide-layout-list", label: "SITE_BUILDER.DESIGNER.SECTIONS" },
  { id: "theme", icon: "lucide-palette", label: "SITE_BUILDER.DESIGNER.THEME.TITLE" },
  { id: "shared", icon: "lucide-link", label: "SITE_BUILDER.DESIGNER.MODE_SHARED" },
] as const;
const mode = ref<(typeof modes)[number]["id"]>("sections");
// A shared component can't hold another one, and its Save covers only the component, so it has no Shared or Theme tab.
const shownModes = computed(() => modes.filter((m) => (m.id !== "shared" && m.id !== "theme") || (!designer.shared.value && (m.id !== "theme" || mayEditTheme))));
const rules = useTemplateRules();
const { user } = useUser();
// The look and the rules are kept by the page designer, not by a shared component's, even one that fails to load.
const openedForShared = ref(false);
const outsideShared = (source: EditsSource): EditsSource => ({ ...source, key: () => (openedForShared.value ? undefined : source.key()) });
const keptEdits = useKeptEdits(
  () => user.value?.id,
  [designer.pageEdits, designer.groupsEdits, outsideShared(look.unsavedEdits), outsideShared(rules.unsavedEdits)],
);
type KeptEditsChoice = "restore" | "discard";
// The open offer of kept edits. Closing it answers nothing: only Discard deletes them, so a stray Esc cannot.
const keptOffer = ref<{ time: string; answer: (choice?: KeptEditsChoice) => void }>();
async function offerKeptEdits() {
  const kept = keptEdits.found();
  if (!kept.length) return;
  const time = new Date(Math.max(...kept.map((x) => x.savedAt.getTime()))).toLocaleString(locale.value);
  const choice = await new Promise<KeptEditsChoice | undefined>((answer) => {
    keptOffer.value = { time, answer };
  });
  keptOffer.value = undefined;
  if (choice === "restore") keptEdits.restore(kept);
  else if (choice === "discard") keptEdits.discard(kept);
  else keptEdits.postpone(kept);
}
const rulesActive = computed(() => !!designer.templateKey.value && rules.loaded.value);

const maximized = inject(BladeMaximizedKey, null);
if (maximized) maximized.value = true;
const fullView = useLocalStorage("vc-page-designer-full-view", false);
const designerShown = computed(() => !designer.loadError.value && !archived.value && !openFailed.value);
const unsaved = computed(() => designerShown.value && (designer.dirty.value || look.dirty.value || rules.dirty.value));
// Full view hides the blade's header, and only the designer's own bar has a way out of it.
const fullViewOn = computed(() => fullView.value && designerShown.value);
// The shell's narrow mode folds a blade's toolbar into a floating button, so the designer's bar carries the actions while the preview shows.
const { isMobile } = useResponsive();
const previewShown = useMediaQuery("(min-width: 768px)");
const ownActions = computed(() => designerShown.value && (fullView.value || (isMobile.value && previewShown.value)));
const { blades, closeChildren } = useBladeStack();
const parentCrumbs = computed(() =>
  blades.value
    .filter((b: BladeDescriptor) => b.visible)
    .slice(0, -1)
    .map((b: BladeDescriptor) => ({ id: b.id, title: b.title ?? b.name })),
);
const FULL_VIEW_STYLE: Record<string, string> = {
  position: "fixed",
  inset: "0",
  // Over the shell's chrome, under its dropdowns and popups.
  "z-index": "90",
  // VcBlade re-renders its own inline width and the shells' maximized widths are !important, so only min-width works.
  "min-width": "100%",
  margin: "0",
  "border-radius": "0",
  "box-shadow": "none",
};

const group = ref<GroupedSiteBuilderPage>();
const fileName = computed(() => designer.file.value?.path.split("/").pop()?.replace(/\.page(-draft)?$/, ""));
const TYPE_TITLES: Record<PageType, string> = {
  product: "SITE_BUILDER.DESIGNER.TEMPLATES.PRODUCT_TITLE",
  category: "SITE_BUILDER.DESIGNER.TEMPLATES.CATEGORY_TITLE",
  page: "SITE_BUILDER.DESIGNER.TEMPLATES.PAGE_TITLE",
};
const templateName = (key: string) => (key.includes(".") ? alternateName(key, templateNames.value) : t("SITE_BUILDER.DESIGNER.TEMPLATES.DEFAULT"));
const homeTitle = ref<string>();
const title = computed(() => {
  const key = designer.templateKey.value;
  if (key) return t(TYPE_TITLES[pageTypeOf(key)!], { name: templateName(key) });
  return designer.shared.value?.name ?? group.value?.name ?? ((designer.doc.value.settings.name as string | undefined) || fileName.value || "");
});
const cultureName = computed(() => group.value?.cultureName ?? query.value?.cultureName);
const archived = computed(() => group.value?.status === "Archived");

type StatusKind = "unsaved" | "draft" | "published" | "changes" | "pending" | "awaiting" | "behind" | "shared";
const statusKind = computed<StatusKind>(() => {
  if (unsaved.value) return "unsaved";
  // A shared component isn't published on its own: it shows wherever a page places it.
  if (designer.shared.value) return "shared";
  const status = designer.status.value;
  if (status.awaitingMerge) return "awaiting";
  if (status.pending) return "pending";
  // Git: a merge done on GitHub left the live page as it was.
  if (status.liveBehind) return "behind";
  if (!status.published) return "draft";
  return status.hasChanges ? "changes" : "published";
});
const subtitle = computed(() => {
  const shared = designer.shared.value;
  if (shared) return `${t("SITE_BUILDER.DESIGNER.SHARED_COMPONENT")} · ${t("SITE_BUILDER.DESIGNER.USED_ON", { count: shared.usageCount ?? 0 })}`;
  return designer.file.value
    ? designer.file.value.path
    : [group.value?.permalink && `/${group.value.permalink.replace(/^\//, "")}`, cultureName.value].filter(Boolean).join(" · ");
});

const devices = [
  { id: "desktop", icon: "lucide-monitor", label: "SITE_BUILDER.DESIGNER.DESKTOP" },
  { id: "tablet", icon: "lucide-tablet", label: "SITE_BUILDER.DESIGNER.TABLET" },
  { id: "phone", icon: "lucide-smartphone", label: "SITE_BUILDER.DESIGNER.PHONE" },
  { id: "fullscreen", icon: "lucide-maximize", label: "SITE_BUILDER.DESIGNER.FULLSCREEN" },
] as const;
const device = ref<(typeof devices)[number]["id"]>("desktop");

const frame = ref<HTMLIFrameElement>();
const url = ref<string>();
const storefront = ref<{ url?: string; previewPath: string; assetsBaseUrl?: string }>();
const storefrontChecked = ref(false);
const openFailed = ref(false);

const storeLanguages = ref<string[]>([]);
const pickedLanguage = ref<string>();
const languageLocked = computed(() => !!cultureName.value && !designer.templateKey.value);
const editLanguage = computed(() => (languageLocked.value ? cultureName.value : pickedLanguage.value) || cultureName.value || catalog.value?.cultureName || "en-US");
const languageSwitch = computed(
  () => storeLanguages.value.length > 1 && !languageLocked.value && !designer.shared.value && (!!designer.templateKey.value || designer.groupsShown.value),
);
const menu = ref<"language" | "user">();
function pickLanguage(language: string) {
  menu.value = undefined;
  pickedLanguage.value = language;
}
function previewUser(id: string | null) {
  menu.value = undefined;
  void previewAs.pick(id);
}
const pageSubject = computed<PageSubject | undefined>(() => {
  if (designer.templateKey.value || designer.shared.value) return undefined;
  if (designer.groupId.value) {
    const groupPermalink = group.value?.permalink?.trim();
    return groupPermalink ? { permalink: `/${groupPermalink.replace(/^\/+/, "")}`, objectType: "Pages" } : undefined;
  }
  const file = designer.file.value;
  const permalink = designer.doc.value.settings.permalink;
  return file && file.type !== "themes" && typeof permalink === "string" && permalink.trim() ? { permalink, objectType: "ContentFile" } : undefined;
});

// The preview keeps nothing of the previous render, so each message carries everything it needs.
function render(options: { scroll?: boolean; model?: Item; preview?: RenderInput["preview"]; selection?: Selection | null } = {}): RenderMessage {
  const templateKey = designer.templateKey.value;
  return renderMessage({
    preview: options.preview ?? designer.preview.value,
    cultureName: editLanguage.value,
    templateKey,
    url: templateKey ? previewUrlOf.value : undefined,
    page: pageSubject.value,
    selection: options.selection === undefined ? designer.selection.value : options.selection,
    scroll: options.scroll,
    model: options.model,
    sectionLabels: designer.sectionLabels.value,
  });
}

function draftedTemplates(templateKey: string | undefined) {
  if (designer.shared.value) return undefined;
  return draftTemplates(savedTemplates.value, templateKey ? { key: templateKey, document: designer.preview.value.template } : undefined);
}

// The open template is in the draft and in the render, and the render's copy wins.
function draft(groups = designer.groupsPreview.value): DraftMessage {
  const templateKey = designer.templateKey.value;
  return draftMessage({
    rules: rules.loaded.value ? rules.rules.value : undefined,
    templates: draftedTemplates(templateKey),
    groups,
    look: look.draft.value,
    customSections: savedCustomSections.value,
    assetsBaseUrl: storefront.value?.assetsBaseUrl,
    design: draftDesign(),
    capabilities: designer.handshake.value?.capabilities ?? [],
  });
}

/**
 * The built-in design open, which the preview shows in place of the published one; none for an own design, whose sources it builds. With
 * neither, null: the storefront's default, so a preview that showed another switches back.
 */
function draftDesign(): string | null | undefined {
  if (!themeDesign.list.value || !themeDesign.designs.value.length) return undefined;
  const opened = themeDesign.opened.value;
  if (!opened) return null;
  return isOwnDesign(opened) ? undefined : opened;
}

// Every template as read: the preview takes them while one has a draft.
const themeTemplates = shallowRef<{ files: Record<string, PageDocument>; drafted: boolean }>();
const deletedTemplates = computed(() => deletedTemplateKeys(designer.themeStatus.value));
const savedTemplates = computed(() => (themeTemplates.value?.drafted ? withoutDeleted(themeTemplates.value.files, deletedTemplates.value) : undefined));
const templateNames = computed(() => templateNamesOf(themeTemplates.value?.files));
const savedCustomSections = shallowRef<Record<string, CustomSectionType>>();

const colorScheme = ref<ColorScheme>("light");

let versionView: { draft: DraftMessage; render: RenderMessage } | undefined;

function showCatalog(schemaCatalog: Catalog) {
  designer.schemas.value = designerSchemas(schemaCatalog);
}

const previewAs = usePreviewUser({
  send: (message) => bridge.send(message),
  onFailed: (failedUser) => notification.error(t("SITE_BUILDER.DESIGNER.PREVIEW_AS.FAILED", { name: failedUser?.name ?? "" })),
});

// The sources have no history: while a version is shown the preview gets none. `previewing` is set and cleared with `versionView`, and is reactive.
const themeDesign = useThemeDesign({
  builds: () => (bridge.loaded.value ? !previewing.value && buildsThemes(bridge.loaded.value.catalog) : undefined),
  connected: () => bridge.connected.value,
  send: (message) => bridge.send(message),
  frontendVersion: () => catalogFrontendVersion(bridge.loaded.value?.catalog),
  maySave: mayEditTheme && hasAccess(PERMISSIONS.update),
  leave: () => saveDesignLook(),
  onSaved: () => void designer.refreshThemeStatus(),
  designs: () => catalogDesigns(bridge.loaded.value?.catalog),
  catalogHash: () => designer.handshake.value?.hash,
});
// The sources may change elsewhere, as by an agent: the theme's drafts tell.
watch(
  () => designer.themeStatus.value,
  () => {
    if (mayEditTheme && designer.storeId.value) void themeDesign.load(designer.storeId.value);
  },
);
// While an own design is open, the Theme tab edits its colors and styles.
watch(
  () => themeDesign.design.value,
  (design) => look.setDesign(design?.theme ? design : undefined),
  { immediate: true },
);

/** Opens a design once the open one's colors and styles as edited are saved: they belong to that one. */
async function openDesign(name: string) {
  if (await saveDesignLook()) await themeDesign.open(name);
}

// Kept edits given back of a design not open: it opens, unless the open one has edits of its own.
watch(
  () => (themeDesign.list.value ? look.waitingDesign.value : undefined),
  (name) => {
    if (name && !look.designPreview.value) void themeDesign.open(name);
  },
);

// The design open is not the one the store shows: the preview is not what a publication puts live.
const viewing = computed(() => {
  const opened = themeDesign.opened.value;
  if (previewing.value || !themeDesign.list.value || !opened || opened === themeDesign.choice.value) return undefined;
  const choice = themeDesign.choice.value;
  return choice
    ? t("SITE_BUILDER.DESIGNER.THEME.DESIGN.VIEWING", { name: themeDesign.label(opened), store: themeDesign.label(choice) })
    : t("SITE_BUILDER.DESIGNER.THEME.DESIGN.VIEWING_DEFAULT", { name: themeDesign.label(opened) });
});

// The button goes once the store takes the design: the bar stays to say so and hold the focus, until that moves on.
const using = ref(false);
const viewingBar = ref<HTMLElement>();
const used = computed(() => {
  const choice = themeDesign.choice.value;
  return using.value && !viewing.value && choice ? t("SITE_BUILDER.DESIGNER.THEME.DESIGN.STORE_DESIGN_NAME", { name: themeDesign.label(choice) }) : undefined;
});

async function useOpenedDesign() {
  const opened = themeDesign.opened.value;
  if (!opened) return;
  using.value = true;
  if (!(await themeDesign.choose(opened))) {
    using.value = false;
    return;
  }
  await nextTick();
  viewingBar.value?.focus();
}
// Its colors and styles as edited show once the preview has built the design with them: not on every keystroke.
const previewDesignLook = debounce((files: Record<string, string> | undefined) => void themeDesign.preview(files), 400);
watch(() => look.designPreview.value, previewDesignLook);
onBeforeUnmount(() => previewDesignLook.cancel());

// The storefront's color presets, which the Theme tab's colors start from; a storefront without them never answers.
const storefrontPresets = shallowRef<StorefrontPresets>();

const bridge = usePreviewBridge({
  frame,
  url,
  onLoaded: (loaded, newDocument) => {
    // A new document reports what its rules picked again.
    if (newDocument) reported.value = undefined;
    designer.handshake.value = {
      capabilities: loaded.capabilities,
      conditions: loaded.conditions,
      builtInTemplates: loaded.builtInTemplates,
      paletteTokens: loaded.paletteTokens,
      styleTokens: loaded.styleTokens,
    };
    showCatalog(loaded.catalog);
  },
  // Saves, publications and agents check the theme against the catalog of the storefront previewed.
  prepare: async (loaded) => {
    const [hash] = await Promise.all([sendCatalog(loaded), previewAs.refresh()]);
    // A later `loaded` has a catalog of its own.
    if (bridge.loaded.value === loaded && designer.handshake.value) designer.handshake.value = { ...designer.handshake.value, hash };
  },
  // A reloaded frame has lost everything; one whose catalog changed is still where the user scrolled it.
  handshake: (newDocument) => [
    ...handshakeMessages({
      auth: previewAs.message(),
      inspector: !versionView && inspector.value,
      colorScheme: colorScheme.value,
      draft: versionView?.draft ?? draft(),
      render: versionView?.render ?? render({ scroll: newDocument }),
    }),
    ...themeDesign.handshake(),
    // a new document may be another storefront, with other presets
    ...(newDocument || !storefrontPresets.value ? [{ type: "presets" as const }] : []),
  ],
  onSelect: (event) => {
    if (designer.isLocked(event.sectionId)) return refuseLocked();
    const next = selectionFrom(designer.doc.value, event);
    if (JSON.stringify(next) === JSON.stringify(designer.selection.value)) return;
    selectedInPreview = true;
    designer.selection.value = next;
  },
  onHover: (id) => (designer.hovered.value = id),
  onResolved: (value) => (reported.value = value),
  onAuthRenew: (userId) => previewAs.renew(userId),
  onThemeBuilt: (built) => {
    if (!versionView) themeDesign.onBuilt(built);
  },
  onSceneKit: (kit) => scenes.onKit(kit),
  onSceneLook: (answer) => scenes.onLook(answer),
  onPresets: (presets) => (storefrontPresets.value = presets),
  onEdit: ({ itemId, path, value, cultureName: language }) => {
    // A version shown is look-only: what is typed there is not the page's.
    if (versionView) return;
    if (lockedItem(itemId)) return refuseLocked();
    const target = designer.setText(itemId, path, value, language);
    if (!target) return answerRefusedEdit();
    if (JSON.stringify(target) === JSON.stringify(designer.selection.value)) return;
    selectedInPreview = true;
    designer.selection.value = target;
  },
});

// The open own design's scene shows its look as edited; its CSS is the one last saved. Any other's changes with its sources and its CSS.
const openDesignFolder = (theme: string) => {
  const open = themeDesign.design.value;
  return open?.theme === theme ? (look.designPreview.value ?? open.files) : undefined;
};
const storedRevision = (theme: string) => {
  const stored = themeDesign.list.value?.designs.find((x) => x.name === theme);
  return stored && JSON.stringify([stored.sourcesHash, stored.stale]);
};
const scenes = useDesignScenes({
  storeId: () => designer.storeId.value,
  draws: () => (bridge.connected.value ? !!bridge.loaded.value?.capabilities.includes("design-scene") : undefined),
  frontendVersion: () => catalogFrontendVersion(bridge.loaded.value?.catalog),
  send: (message) => bridge.send(message),
  storeLook: () => ({ palette: look.draft.value?.palette ?? null, styles: look.draft.value?.styles ?? null }),
  presets: () => storefrontPresets.value,
  openFolder: openDesignFolder,
  ownRevision: (theme) => {
    const folder = openDesignFolder(theme);
    return folder ? JSON.stringify([themeDesign.design.value?.build?.sourcesHash ?? "", sceneLookFiles(theme, folder)]) : storedRevision(theme);
  },
  storefrontUrl: () => storefront.value?.url,
  dark: () => colorScheme.value === "dark",
});

function designerSchemas(storefrontCatalog: Schemas): Schemas {
  const localized = localizedSchemas({ ...storefrontCatalog, sections: keptCustomSections(storefrontCatalog.sections) }, locale.value, designer.languages.value.default ?? "");
  return {
    ...localized,
    sections: { [PAGE_CONTENT]: { name: t("SITE_BUILDER.DESIGNER.TEMPLATES.PAGE_CONTENT"), icon: "lucide-file-text", targetTemplates: ["page", "page-template"] }, ...localized.sections },
  };
}

/** The storefront's hash of the store's current catalog as far as this open knows; one refused for want of permission counts, so it is not sent again. */
let currentCatalogHash: string | undefined;
let catalogSends: Promise<unknown> = Promise.resolve();
// One send at a time, so the server's last write is the last `loaded`'s catalog.
function sendCatalog(loaded: Loaded): Promise<string | undefined> {
  const send = catalogSends.then(async () => {
    if (!designer.storeId.value || bridge.loaded.value !== loaded) return undefined;
    const current = currentCatalogHash;
    const { hash, settled } = await ensureCatalog(designer.storeId.value, loaded.catalog, { has: hasCatalog, upload: uploadCatalog, current });
    // The stored catalog read meanwhile names the current one; the send it queued replaces it.
    if (settled && currentCatalogHash === current) currentCatalogHash = loaded.catalog.hash;
    return hash;
  });
  catalogSends = send.catch(() => undefined);
  return send;
}

// Until the preview names its catalog, the one stored last offers the sections and tells which types the storefront lacks; it may be older.
async function loadStoredCatalog(storeId: string) {
  const stored = parseStoredCatalog(await currentCatalog(storeId).catch(() => undefined));
  if (!stored) return;
  if (!designer.handshake.value) designer.schemas.value = designer.storedSchemas.value = designerSchemas(stored);
  if (stored.hash === undefined) return;
  currentCatalogHash = stored.hash;
  // A preview that loaded first sent its catalog without knowing the current one.
  if (bridge.loaded.value) await sendCatalog(bridge.loaded.value);
}

const lockedItem = (itemId: string) =>
  designer.doc.value.content.some((x) => (x.id === itemId || !!x.blocks?.some((b) => b.id === itemId)) && designer.isLocked(x.id));
let lockedSaid = false;
// The preview keeps a typed text until the edit is answered: the old values tell it to take the text back.
function answerRefusedEdit() {
  sendDraft();
  sendRender();
}
function refuseLocked() {
  answerRefusedEdit();
  if (lockedSaid) return;
  lockedSaid = true;
  notification.warning(t("SITE_BUILDER.DESIGNER.GROUPS.LOCKED"));
}

const draftJson = computed(() => JSON.stringify(draft().theme));
const sendDraft = debounce(() => {
  if (!versionView) bridge.send(draft());
}, 120);
watch(draftJson, sendDraft);

// A storefront that isn't running never answers the handshake, so after this long the canvas says so.
const PREVIEW_SLOW_MS = 20000;
const previewSlow = ref(false);
let previewTimer: ReturnType<typeof setTimeout> | undefined;
function waitForPreview() {
  clearTimeout(previewTimer);
  previewSlow.value = false;
  if (!bridge.connected.value && !bridge.unsupported.value && url.value) previewTimer = setTimeout(() => (previewSlow.value = true), PREVIEW_SLOW_MS);
}
watch([() => bridge.connected.value, () => bridge.unsupported.value, url], waitForPreview, { immediate: true });
onBeforeUnmount(() => clearTimeout(previewTimer));
function reloadPreview() {
  if (frame.value && url.value) frame.value.src = url.value;
  waitForPreview();
}

const renderJson = computed(() => JSON.stringify([designer.preview.value, designer.sectionLabels.value]));
const sendRender = debounce(() => {
  if (!versionView) bridge.send(render());
}, 120);
watch(renderJson, sendRender);

const inspector = ref(true);
function toggleInspector() {
  inspector.value = !inspector.value;
  designer.hovered.value = null;
  if (inspector.value && !bridge.connected.value && frame.value && url.value) frame.value.src = url.value;
  bridge.send({ type: "inspector", enabled: !versionView && inspector.value });
}

watch(colorScheme, (scheme) => bridge.send({ type: "colorScheme", scheme }));
watch(locale, () => bridge.loaded.value && showCatalog(bridge.loaded.value.catalog));

// Inline and !important on the blade's element: the shells pin a maximized blade with !important rules, and VcBlade passes no style through.
const designerRoot = ref<HTMLElement>();
watchEffect(() => {
  const blade = designerRoot.value?.closest<HTMLElement>(".vc-blade");
  for (const [property, value] of Object.entries(FULL_VIEW_STYLE)) {
    if (fullViewOn.value) blade?.style.setProperty(property, value, "important");
    else blade?.style.removeProperty(property);
  }
});

// In the capture phase, to run first: the shell closes the blade on Esc, which here only deselects.
useEventListener(
  window,
  "keydown",
  (event: KeyboardEvent) => {
    const target = event.target as HTMLElement | null;
    const root = designerRoot.value;
    if (!target || !root || !(root.contains(target) || target.contains(root))) return;
    if (target.isContentEditable || ["INPUT", "TEXTAREA", "SELECT"].includes(target.tagName)) return;
    if (event.shiftKey && event.code === "KeyI" && !event.ctrlKey && !event.metaKey && !event.altKey) {
      event.preventDefault();
      toggleInspector();
    } else if (event.key === "Escape" && designer.selection.value) {
      event.stopImmediatePropagation();
      designer.selection.value = null;
    }
  },
  { capture: true },
);

let selectedInPreview = false;
watch(
  () => {
    const sel = designer.selection.value;
    if (!sel || sel.kind === "page") return undefined;
    return sel.kind === "block" ? `${sel.sectionId}/${sel.id}` : sel.id;
  },
  (key) => {
    const fromPreview = selectedInPreview;
    selectedInPreview = false;
    if (!key) return sendRender();
    sendRender.cancel();
    if (!versionView) bridge.send(render({ scroll: !fromPreview }));
  },
);

function previewSection(type: string | null) {
  if (versionView) return;
  sendRender.cancel();
  if (type) bridge.send(render({ model: newItem(type, "section", designer.schemas.value) }));
  else sendRender();
}

const picking = ref(false);
const pickTypes = ref<string[]>();
let resolvePick: ((value: string | undefined) => void) | undefined;
function picked(asset: string | undefined) {
  resolvePick?.(asset);
  resolvePick = undefined;
  picking.value = false;
}
provide(
  PageAnchorsKey,
  computed(() =>
    pageAnchors(
      designer.doc.value.content,
      (item, kind) => (kind === "block" ? designer.blockSchema(item.type) : designer.sectionSchema(item.type)),
      designer.languages.value.default,
    ),
  ),
);
let menusOf: { storeId: string; lists: Promise<unknown[]> } | undefined;
provide(StoreMenusKey, () => {
  const storeId = designer.storeId.value;
  if (!storeId) return Promise.resolve([]);
  if (menusOf?.storeId !== storeId) menusOf = { storeId, lists: storeMenus(storeId) };
  const lists = menusOf.lists;
  // A failed read must be tried again next time.
  lists.catch(() => (menusOf = undefined));
  return lists;
});
provide(
  PaletteTokensKey,
  computed(() => ({ tokens: designer.handshake.value?.paletteTokens.light ?? [], colors: look.look.value.light })),
);
const whiteLabeled = computed(() => reported.value?.overriddenByWhiteLabeling ?? []);
provide(WhiteLabelingKey, whiteLabeled);
provide(PickAssetKey, (acceptedTypes) => {
  resolvePick?.(undefined);
  pickTypes.value = acceptedTypes;
  picking.value = true;
  return new Promise((resolve) => (resolvePick = resolve));
});

const save = async (options: SaveOptions = {}) => {
  // Ctrl+S saves while a styles field still shows text its token did not take.
  const outOfRange = look.styles.outOfRange.value;
  if (outOfRange) {
    notification.error(t("SITE_BUILDER.DESIGNER.THEME.STYLE_RANGE_SAVE", { style: outOfRange }));
    return;
  }
  try {
    await saveChanges(options);
  } finally {
    await Promise.all([designer.refreshThemeStatus(), reloadHistory()]);
  }
};

const reloadHistory = () => versionHistory.value?.reload().catch(() => undefined);

// The toast is rendered by the shell, outside this blade's scoped styles.
const ERROR_LIST_STYLE = { margin: "4px 0 0", paddingLeft: "18px", listStyle: "disc" };

function notifyFailure(heading: string, e: unknown) {
  const pending = e instanceof CatalogPendingError ? [t("SITE_BUILDER.DESIGNER.CATALOG_PENDING")] : [];
  const errors = e instanceof ApiError ? themeErrors(e.status, e.body) : pending;
  if (!errors.length) notification.error(heading);
  else notification.error(h("div", [h("p", heading), h("ul", { style: ERROR_LIST_STYLE }, errors.map((x) => h("li", x)))]), { timeout: false });
}

/**
 * Saves the own design's colors and styles as edited, with the sources they were made over; false when that was refused. Refused because
 * the sources changed elsewhere, as by an agent, the edits stay over the sources as they are now, for a save that puts them over that.
 */
async function saveDesignLook(): Promise<boolean> {
  const pending = look.pendingDesign();
  if (!pending) return true;
  try {
    const next = await themeDesign.saveSources(pending);
    if (next) pending.saved(next);
    keptEdits.flush();
    return true;
  } catch (e) {
    if (e instanceof ApiError && e.status === 412) {
      const storeId = designer.storeId.value;
      const next = storeId ? await themeDesign.load(storeId) : undefined;
      if (next) look.rebaseDesign(next);
      notification.error(t("SITE_BUILDER.DESIGNER.THEME.DESIGN.LOOK_CONFLICT"), { timeout: false });
    } else if (e instanceof ApiError && e.status === 403) notifyForbidden(["styles"]);
    else notifyFailure(t("SITE_BUILDER.DESIGNER.THEME.DESIGN.LOOK_SAVE_FAILED"), e);
    return false;
  }
}

/** Takes the own design back to how it was published, its unsaved edits included. */
async function resetDesignLook() {
  const edited = look.design.value;
  if (!edited) return;
  const name = edited.title || designLabel(edited.theme, themeDesign.design.value);
  if (!(await showConfirmation(t("SITE_BUILDER.DESIGNER.THEME.DESIGN.CONFIRM_RESET_LOOK", { name })))) return;
  look.revertDesign();
  await themeDesign.resetLook();
}

/** `told`: the conflict a merge without asking answers, so that the editor learns what the other side changed. */
async function saveChanges(options: SaveOptions = {}, told?: SaveConflict) {
  // a design's look refused says so itself and stays unsaved: the page and the store's files are saved all the same
  await saveDesignLook();
  const parts = [rules.pending(), ...look.pending()].filter((x) => !!x);
  if (!designer.dirty.value && !parts.length) return;
  keptEdits.flush();
  const pageChanged = designer.dirty.value;
  const changed: HistoryFile[] = [...designer.changedParts.value, ...parts.map((x) => x.part)];
  merging.value = !!options.merge;
  try {
    const versions = await designer.save(parts.map((x) => x.file), options);
    if (!versions) return;
    saveConflict.value = undefined;
    if (pageChanged) notifyPagesChanged();
    // A merge saved more than what is open here: the merged version is read back.
    if (options.merge) {
      await reloadAll();
      keptEdits.flush();
      notification.success(mergedMessage(told));
      return;
    }
    for (const part of parts) part.saved(versions[part.file.path]);
    keptEdits.flush();
  } catch (e) {
    await saveRefused(e, options, changed);
  } finally {
    merging.value = false;
  }
}

async function saveRefused(e: unknown, options: SaveOptions, changed: HistoryFile[]) {
  if (e instanceof SaveConflictError) {
    // Only once: a merge or a save over theirs refused again is left to the dialog.
    if (!options.merge && !options.versions && mergesItself(e.conflict)) await saveChanges({ merge: {}, versions: conflictVersions(e.conflict) }, e.conflict);
    else saveConflict.value = e.conflict;
    return;
  }
  if (e instanceof ApiError && e.status === 403) return notifyForbidden(changed);
  const messages: Record<number, string> = { 412: "SITE_BUILDER.DESIGNER.CONFLICT", 428: "SITE_BUILDER.DESIGNER.NO_VERSION" };
  notifyFailure(t(messages[e instanceof ApiError ? e.status : 0] ?? "SITE_BUILDER.DESIGNER.SAVE_FAILED"), e);
}

/** Someone else saved since the page or a theme file was read: what each side changed, until the editor merges, saves over it or loads it. */
const saveConflict = ref<SaveConflict>();
/** The merged version read back replaces what is open, so nothing may be edited or saved until it is: the blade's busy overlay stops only the pointer. */
const merging = ref(false);

const MERGED_LISTED = 5;

function mergedMessage(told?: SaveConflict): string {
  const theirs = told ? conflictRows(told).theirs.map((row) => rowName(told, row, conflictLabels(told))) : [];
  if (!theirs.length) return t("SITE_BUILDER.DESIGNER.SAVE_CONFLICT.MERGED");
  const more = theirs.length - MERGED_LISTED;
  const listed = theirs.slice(0, MERGED_LISTED).join(", ") + (more > 0 ? ` ${t("SITE_BUILDER.DESIGNER.SAVE_CONFLICT.MORE", { count: more })}` : "");
  return t("SITE_BUILDER.DESIGNER.SAVE_CONFLICT.AUTO_MERGED", { parts: listed });
}

async function loadTheirVersion() {
  const parts = staleParts(saveConflict.value!);
  saveConflict.value = undefined;
  await reloadAll({ parts });
}

/** What was saved meanwhile is read again; the look and the rules keep their unsaved edits when they were not. */
function staleParts(conflict: SaveConflict): SavedPart[] {
  const files = conflict.themeFiles.map((x): SavedPart => {
    const part = themePartOf(x.id);
    if (part === "rules") return "rules";
    return part && Object.values<HistoryFile>(LOOK_FILES).includes(part) ? "look" : "page";
  });
  return [...(conflict.page ? (["page"] as const) : []), ...files];
}

const conflictLabels = (conflict: SaveConflict): RowLabels => ({ partLabel: (row) => conflictPartLabel(conflict, row), objectLabel: conflictObjectLabel });

const themePartOf = (path: string) => (themeName.value ? THEME_PARTS.find((x) => THEME_FILES[x](themeName.value!) === path) : undefined);

function conflictItem(conflict: SaveConflict, row: ConflictRow): Item | undefined {
  const id = row.change.id;
  const open = designer.doc.value.content.find((x) => x.id === id);
  if (open) return open;
  const stored = row.object === "page" ? conflict.page : conflict.themeFiles.find((x) => x.id === row.object);
  try {
    return stored?.content ? toDocument(stored.content).content.find((x) => x.id === id) : undefined;
  } catch {
    return undefined;
  }
}

// Their version of an object, as the conflict told it, read once per conflict.
const theirDocs = new WeakMap<SaveConflict, Map<string, PageDocument | undefined>>();
function theirDocument(conflict: SaveConflict, object: string): PageDocument | undefined {
  const docs = theirDocs.get(conflict) ?? new Map<string, PageDocument | undefined>();
  theirDocs.set(conflict, docs);
  if (!docs.has(object)) {
    const stored = object === "page" ? conflict.page : conflict.themeFiles.find((x) => x.id === object);
    try {
      docs.set(object, stored?.content ? toDocument(stored.content) : undefined);
    } catch {
      docs.set(object, undefined);
    }
  }
  return docs.get(object);
}

const valueWords = (): ValueWords => ({
  empty: t("SITE_BUILDER.DESIGNER.SAVE_CONFLICT.VALUES.EMPTY"),
  on: t("SITE_BUILDER.DESIGNER.SAVE_CONFLICT.VALUES.ON"),
  off: t("SITE_BUILDER.DESIGNER.SAVE_CONFLICT.VALUES.OFF"),
  items: (count) => t("SITE_BUILDER.DESIGNER.SAVE_CONFLICT.VALUES.ITEMS", { count }),
  visibility: t("SITE_BUILDER.DESIGNER.SAVE_CONFLICT.VALUES.VISIBILITY"),
  hidden: t("SITE_BUILDER.DESIGNER.SAVE_CONFLICT.VALUES.HIDDEN"),
  shown: t("SITE_BUILDER.DESIGNER.SAVE_CONFLICT.VALUES.SHOWN"),
  absent: t("SITE_BUILDER.DESIGNER.SAVE_CONFLICT.VALUES.ABSENT"),
  present: t("SITE_BUILDER.DESIGNER.SAVE_CONFLICT.VALUES.PRESENT"),
});

// Their version of a theme file without sections (the palette, the brand, the template rules), as the conflict told it.
function theirFile(conflict: SaveConflict, object: string): Record<string, unknown> | undefined {
  const content = conflict.themeFiles.find((x) => x.id === object)?.content;
  try {
    const parsed: unknown = content ? JSON.parse(content) : undefined;
    return parsed && typeof parsed === "object" && !Array.isArray(parsed) ? (parsed as Record<string, unknown>) : undefined;
  } catch {
    return undefined;
  }
}

const PROPERTY_KINDS: Partial<Record<ThemePart, PropertyKind>> = { palette: "color", darkPalette: "color", brand: "image", rules: "rules", styles: "style" };

// My version of such a file: what the designer holds now, saved or not.
function myFile(part: ThemePart): Record<string, unknown> | undefined {
  if (part === "palette") return look.look.value.light;
  if (part === "darkPalette") return look.look.value.dark;
  if (part === "brand") return { ...brandFile(look.look.value.brand) };
  if (part === "rules") return rules.rules.value;
  if (part === "styles") return { ...stylesFile(look.look.value.styles) };
  return undefined;
}

/** What differs between my version of a row's section, page setting or theme property and theirs, so that a side is picked knowing both. */
function conflictChanges(conflict: SaveConflict, row: ConflictRow): ValueChange[] {
  const { kind, id } = row.change;
  if (kind === "property") {
    const part = themePartOf(row.object);
    const propertyKind = part && PROPERTY_KINDS[part];
    if (!part || !propertyKind || !id) return [];
    const label = propertyLabel(row.object, id);
    return propertyChange(label, propertyKind, propertyValue(myFile(part), id), propertyValue(theirFile(conflict, row.object), id), valueWords(), templateName);
  }
  const theirs = theirDocument(conflict, row.object);
  if (!theirs || !id) return [];
  if (kind === "setting") return settingChange(humanize(id), designer.doc.value.settings?.[id], theirs.settings?.[id], valueWords());
  if (kind !== "section") return [];
  const schemas = designer.schemas.value;
  return sectionChanges(
    designer.doc.value.content.find((x) => x.id === id),
    theirs.content.find((x) => x.id === id),
    {
      fields: (item, itemKind) => fieldsOf(itemKind === "section" ? designer.sectionSchema(item.type) : designer.blockSchema(item.type), itemKind, schemas),
      title: (item) => itemTitle(item, designer.blockSchema(item.type)),
    },
    valueWords(),
  );
}

function conflictPartLabel(conflict: SaveConflict, row: ConflictRow): string {
  const { kind, id, type } = row.change;
  if (kind === "order") return t("SITE_BUILDER.DESIGNER.SAVE_CONFLICT.ORDER");
  if (kind === "document") return t("SITE_BUILDER.DESIGNER.SAVE_CONFLICT.WHOLE_FILE");
  if (kind === "setting") return t("SITE_BUILDER.DESIGNER.SAVE_CONFLICT.PAGE_SETTING", { name: humanize(id ?? "") });
  if (kind === "property") return propertyLabel(row.object, id ?? "");
  const item = conflictItem(conflict, row);
  const schema = designer.sectionSchema(item?.type ?? type);
  return item ? itemTitle(item, schema) : (schema?.name ?? humanize(type ?? id ?? ""));
}

function propertyLabel(path: string, id: string): string {
  const part = themePartOf(path);
  if (part === "palette" || part === "darkPalette") return tokenLabel(id);
  if (part === "brand" && BRAND_FIELDS.includes(id as BrandField)) return t(BRAND_LABELS[id as BrandField].label);
  if (part === "rules" && PAGE_TYPES.includes(id as PageType)) return t(TYPE_LABELS[id as PageType]);
  if (part === "styles") return styleLabel(id);
  return humanize(id);
}

function styleLabel(id: string): string {
  if (id === "fonts") return t("SITE_BUILDER.DESIGNER.THEME.FONTS");
  if (id === "shadow") return t("SITE_BUILDER.DESIGNER.THEME.SHADOW");
  const token = id.startsWith("tokens/") ? id.slice("tokens/".length) : undefined;
  return token ? styleTokenLabel(token, (key) => (te(key) || te(key, "en") ? t(key) : undefined)) : humanize(id);
}

function conflictObjectLabel(object: string): string {
  const template = designer.themeFileOpen.value;
  if (object === "page" || object === designer.file.value?.path) return t(partLabel("page", template));
  const part = themePartOf(object);
  return part ? t(partLabel(part, template)) : object;
}

function notifyForbidden(changed: HistoryFile[]) {
  const template = designer.themeFileOpen.value;
  const refused = refusedParts(changed, template, hasAccess);
  if (!refused.length) notification.error(t("SITE_BUILDER.DESIGNER.SAVE_FORBIDDEN_ANY"));
  else notification.error(t("SITE_BUILDER.DESIGNER.SAVE_FORBIDDEN", { parts: refused.map((part) => t(partLabel(part, template))).join(", ") }));
}

// What goes live, by the theme's drafts, for the owner to confirm: the store's design is the whole store's, whichever is open.
function confirmThemePublication(changedMeanwhile: boolean) {
  const choice = themeDesign.choice.value;
  const own = (name: string) => {
    const stored = themeDesign.list.value?.designs.find((x) => x.name === name);
    return stored && { label: themeDesign.label(name), deleted: stored.deleted };
  };
  const { design, changed, deleted, parts } = themePublishChanges(designer.themeStatus.value, { shown: choice ? themeDesign.label(choice) : undefined, own });
  const line = ({ key, params }: ThemePublishLine) => t(key, params ?? {});
  const sentences = [t("SITE_BUILDER.DESIGNER.PUBLISH_CONFIRM.QUESTION")];
  if (changedMeanwhile) sentences.unshift(t("SITE_BUILDER.DESIGNER.PUBLISH_CONFIRM.CHANGED_MEANWHILE"));
  const designs = themeDesign.list.value && (themeDesign.designs.value.length || themeDesign.list.value.designs.length);
  // the design the site will show says a change of it as well
  if (designs && !previewing.value) {
    sentences.push(
      choice
        ? t("SITE_BUILDER.DESIGNER.PUBLISH_CONFIRM.SITE_SHOWS", { name: themeDesign.label(choice) })
        : t("SITE_BUILDER.DESIGNER.PUBLISH_CONFIRM.SITE_SHOWS_DEFAULT"),
    );
  } else if (design) {
    sentences.push(line(design));
  }
  if (changed.length) sentences.push(t("SITE_BUILDER.DESIGNER.PUBLISH_CONFIRM.DESIGNS_CHANGED", { names: changed.join(", ") }));
  if (deleted.length) sentences.push(t("SITE_BUILDER.DESIGNER.PUBLISH_CONFIRM.DESIGNS_DELETED", { names: deleted.join(", ") }));
  if (parts.length) sentences.push(t("SITE_BUILDER.DESIGNER.PUBLISH_CONFIRM.CHANGES", { parts: parts.map(line).join(", ") }));
  return showConfirmation(sentences.join(" "));
}

async function publishTheme() {
  let changedMeanwhile = false;
  for (;;) {
    const confirmed = designer.themeStatus.value?.draftVersions;
    if (!(await confirmThemePublication(changedMeanwhile))) return;
    try {
      const publication = await designer.publishTheme(confirmed);
      if (publication !== undefined) notification.success(t("SITE_BUILDER.DESIGNER.THEME_PUBLISHED", { publication }));
      break;
    } catch (e) {
      if (!(e instanceof ApiError && e.status === 412)) {
        notifyFailure(t("SITE_BUILDER.DESIGNER.PUBLISH_THEME_FAILED"), e);
        break;
      }
    }
    // the drafts are not those confirmed, as when an agent saved one: the user is asked about them as they are now, the status being read again
    changedMeanwhile = true;
    if (designer.storeId.value) await themeDesign.load(designer.storeId.value);
    if (!designer.themeStatus.value?.drafts.length) {
      notification.error(t("SITE_BUILDER.DESIGNER.PUBLISH_CONFIRM.CHANGED_MEANWHILE"));
      break;
    }
  }
  await reloadHistory();
}

const pageNames = (usages: SiteBuilderPermalinkUsage[]) =>
  usages.map((x) => (x.cultureName ? `${formatPageNames([x])} (${x.cultureName})` : formatPageNames([x]))).join(", ");

// False when the other pages stay published: the editor keeps them, or they have changes and cannot be unpublished.
async function confirmUnpublishing(conflicts: SiteBuilderPermalinkUsage[]): Promise<boolean> {
  const pages = pageNames(conflicts);
  if (canUnpublishAll(conflicts)) return showConfirmation(t("SITE_BUILDER.PAGES.ALERTS.PUBLISH_CONFLICT", { pages }));
  notification.error(t("SITE_BUILDER.PAGES.ALERTS.PUBLISH_CONFLICT_HAS_CHANGES", { pages }));
  return false;
}

// A check that fails publishes all the same: the server refuses to replace another published page.
async function publishPage() {
  const page = designer.groupId.value ? group.value : undefined;
  const usages = page?.permalink ? await getApiClient().then((client) => client.getPermalinkUsages(page)).catch(() => []) : [];
  const { blocking, possible } = getPublishConflicts(usages);
  if (blocking.length && !(await confirmUnpublishing(blocking))) return;
  if (possible.length && !(await showConfirmation(t("SITE_BUILDER.PAGES.ALERTS.PUBLISH_POSSIBLE_CONFLICT", { pages: pageNames(possible) })))) return;
  await publish(true, false, blocking.length > 0);
}

const publishConflict = (e: unknown) =>
  e instanceof ApiError && e.status === 409 ? (JSON.parse(e.body || "{}") as { canRebase?: boolean; conflicts?: SiteBuilderPermalinkUsage[] }) : undefined;

async function publish(live: boolean, rebase = false, unpublishConflicting = false) {
  try {
    await designer.publish(live, rebase, unpublishConflicting);
    notifyPagesChanged();
    await reloadHistory();
  } catch (e) {
    // Git: a conflict means someone published another version meanwhile, and publishing over it is the editor's call.
    const conflict = publishConflict(e);
    if (live && !rebase && conflict?.canRebase) {
      if (await showConfirmation(t("SITE_BUILDER.DESIGNER.PUBLISH_CONFLICT"))) await publish(true, true);
      else notification.error(t("SITE_BUILDER.DESIGNER.NOTHING_PUBLISHED"));
      return;
    }
    // A database page: another page got published at its permalink for the same visitors after the check.
    if (live && conflict?.conflicts?.length) {
      if (await confirmUnpublishing(conflict.conflicts)) await publish(true, false, true);
      return;
    }
    notification.error(t("SITE_BUILDER.DESIGNER.PUBLISH_FAILED"));
  }
}

async function promote() {
  try {
    await designer.promote();
    await reloadHistory();
  } catch {
    notification.error(t("SITE_BUILDER.DESIGNER.PROMOTE_FAILED"));
  }
}

function openPreview() {
  const file = designer.file.value;
  if (designer.templateKey.value) {
    const templateUrl = previewUrlOf.value ? storefrontPage(storefront.value?.url, previewUrlOf.value) : undefined;
    if (templateUrl && designer.storeId.value) openStorefrontPreview(designer.storeId.value, templateUrl.toString());
  } else if (file) {
    const href = filePreviewUrl(file, designer.gitFlow.value, storefront.value, !!designer.status.value.hasChanges);
    // the git preview is the platform's page, which makes the storefront's link itself
    if (href && designer.gitFlow.value) window.open(href, "_blank", "noopener");
    else if (href) openStorefrontPreview(file.storeId, href);
  } else if (storefront.value && designer.groupId.value && designer.storeId.value) {
    const pageUrl = storefrontPage(storefront.value.url, storefront.value.previewPath);
    pageUrl?.searchParams.set("pageId", designer.groupId.value);
    if (pageUrl) openStorefrontPreview(designer.storeId.value, pageUrl.toString());
  }
}

/** An own design is open or is the store's, or that is not known, so a tab without the look's link could show another design. */
function ownDesignInvolved() {
  const list = themeDesign.list.value;
  return !list || themeDesign.status.value === "unread" || [themeDesign.opened.value, list.choice.draft, list.choice.live].some(isOwnDesign);
}

/** The published look is not the saved one: another built-in design is open, or the theme's colors or styles have drafts. */
function savedLookUnpublished() {
  const status = designer.themeStatus.value;
  const theme = themeName.value;
  if (!status || !theme || themeDesign.opened.value !== themeDesign.list.value?.choice.live) return true;
  return (["palette", "darkPalette", "styles"] as const).some((part) => hasThemeDraft(status, theme, THEME_FILES[part](theme)));
}

async function signStorefrontPreview(storeId: string, href: string) {
  const signed = await signPreviewUrl(storeId, href);
  if (!mayEditTheme) return signed;
  try {
    return await signThemePreviewUrl(storeId, signed, themeDesign.opened.value, colorScheme.value);
  } catch (e) {
    if (ownDesignInvolved()) throw e;
    if (savedLookUnpublished()) notification.warning(t("SITE_BUILDER.DESIGNER.OPEN_PREVIEW_PUBLISHED_LOOK"));
    return signed;
  }
}

// A browser opens a tab only right on the click, so the tab is opened first and sent to the preview link once the server made it.
function openStorefrontPreview(storeId: string, href: string) {
  const tab = window.open("about:blank", "_blank");
  if (!tab) return;
  tab.opener = null;
  if (mayEditTheme && themeDesign.design.value?.stale) notification.warning(t("SITE_BUILDER.DESIGNER.OPEN_PREVIEW_NOT_BUILT"));
  signStorefrontPreview(storeId, href).then(
    (signed) => tab.location.replace(signed),
    () => {
      tab.close();
      notification.error(t("SITE_BUILDER.DESIGNER.OPEN_PREVIEW_FAILED"));
    },
  );
}

const sharedPanel = ref<InstanceType<typeof SharedPanel>>();
const openSharedComponentDesigner = useSharedComponentDesigner();

function insertShared(component: SharedComponent) {
  void designer.insertShared(component);
  mode.value = "sections";
}

function editShared(componentId: string) {
  const storeId = designer.storeId.value;
  if (!storeId) return;
  openSharedComponentDesigner(storeId, componentId, async () => {
    await designer.loadComponents(true);
    sendRender();
    sharedPanel.value?.reload();
  });
}

async function copySelected() {
  const sel = designer.selection.value;
  const item = designer.selectedItem.value;
  if (!sel || sel.kind === "page" || !item) return;
  try {
    await navigator.clipboard.writeText(toClipboard(sel.kind, item));
    notification.success(t("SITE_BUILDER.DESIGNER.CLIPBOARD.COPIED"));
  } catch {
    notification.error(t("SITE_BUILDER.DESIGNER.CLIPBOARD.COPY_FAILED"));
  }
}

const pasteText = ref<string>();
async function pasteFromClipboard() {
  let text: string;
  try {
    text = await navigator.clipboard.readText();
  } catch {
    pasteText.value = "";
    return;
  }
  pasteFrom(text);
}
function pasteFrom(text: string): boolean {
  const copied = fromClipboard(text);
  if (!copied) {
    notification.error(t("SITE_BUILDER.DESIGNER.CLIPBOARD.INVALID"));
    return false;
  }
  const problem = designer.paste(copied);
  if (problem) notification.error(t(problem));
  return !problem;
}

async function removeChecked() {
  const count = designer.checked.value.length;
  if (!(await showConfirmation(t("SITE_BUILDER.DESIGNER.SELECT_MODE.CONFIRM_DELETE", { count })))) return;
  const problem = designer.removeChecked();
  if (problem) notification.warning(t(problem));
}

const sharedName = ref<string>();
const savingShared = ref(false);
async function saveShared() {
  const name = sharedName.value?.trim();
  if (!name || savingShared.value) return;
  savingShared.value = true;
  try {
    const problem = await designer.saveCheckedAsShared(name);
    if (problem) {
      notification.error(t(problem));
      return;
    }
    sharedName.value = undefined;
    notification.success(t("SITE_BUILDER.DESIGNER.SELECT_MODE.SHARED_SAVED", { name }));
  } catch {
    notification.error(t("SITE_BUILDER.DESIGNER.SELECT_MODE.SHARED_FAILED"));
  } finally {
    savingShared.value = false;
  }
}

const historyOpen = ref(false);
const siteHistory = ref<HistoryStatus>();
const historyOffered = computed(() =>
  historyOffer({
    shared: !!designer.shared.value,
    filePage: !!designer.file.value && !designer.templateKey.value,
    gitFlow: designer.gitFlow.value,
    site: !!designer.groupId.value || !!designer.templateKey.value,
    status: siteHistory.value,
  }),
);
const previewing = ref<HistoryVersion>();
// The preview dropped the built design for the version. `post`: the sources go after the draft and the render that end the view.
watch(
  previewing,
  (version) => {
    if (!version) themeDesign.rebuild();
  },
  { flush: "post" },
);
const versionHistory = ref<{ reload: () => Promise<void> }>();

const shownItems = computed(() =>
  historyItems({
    groupId: designer.groupId.value,
    templatePath: designer.templateKey.value ? designer.file.value?.path : undefined,
    theme: themeName.value,
    parts: [
      ...(rulesActive.value ? (["rules"] as const) : []),
      ...(designer.groupsPreview.value ? (["header", "footer"] as const) : []),
      ...(look.loaded.value ? Object.values(LOOK_FILES) : []),
    ],
  }),
);
const itemOf = (file: HistoryFile) => shownItems.value.find((x) => x.file === file)?.item;

const filesOf = (version: HistoryVersion) =>
  shownItems.value.filter((x) => version.items?.includes(x.item)).map((x) => x.file);
const describeVersion = (version: HistoryVersion) =>
  version.items &&
  filesOf(version)
    .map((file) => t(partLabel(file, !!designer.templateKey.value)))
    .join(", ");
const previewableVersion = (version: HistoryVersion) => !version.items || filesOf(version).some((x) => !THEME_ONLY_FILES.includes(x));
function restoreRefused(version: HistoryVersion) {
  const template = designer.themeFileOpen.value;
  const refused = refusedParts(filesOf(version), template, hasAccess);
  return refused.length ? t("SITE_BUILDER.DESIGNER.HISTORY.RESTORE_FORBIDDEN", { parts: refused.map((part) => t(partLabel(part, template))).join(", ") }) : undefined;
}

async function historySource(cursor?: string) {
  const file = designer.file.value;
  if (file && !designer.templateKey.value) {
    const gitPage = await fileHistory(file, cursor);
    return { versions: gitPage.versions.map(fromGitVersion), hasMore: gitPage.truncated, endCursor: gitPage.endCursor };
  }
  const page = await contentHistory(designer.storeId.value!, shownItems.value.map((x) => x.item), cursor);
  siteHistory.value = page.status;
  return { versions: page.versions, hasMore: !!page.cursor, endCursor: page.cursor };
}

function openHistory() {
  designer.selection.value = null;
  historyOpen.value = true;
}

function closeHistory() {
  historyOpen.value = false;
}

watch(
  () => designer.selection.value,
  (selection) => {
    if (!selection) return;
    historyOpen.value = false;
    rulesOpen.value = false;
    if (previewing.value) previewVersion(null);
    else endVersionPreview();
  },
);

let versionPreviews = 0;
function endVersionPreview() {
  versionPreviews++;
  previewing.value = undefined;
  versionView = undefined;
}

async function previewVersion(version: HistoryVersion | null) {
  // A version read after another pick, or after Back, is not shown.
  const request = ++versionPreviews;
  const file = designer.file.value;
  if (version && file && !version.items) {
    window.open(filePreviewUrl(file, true, undefined, false, version.id), "_blank", "noopener");
    return;
  }
  sendRender.cancel();
  if (!version) {
    endVersionPreview();
    bridge.send(draft());
    bridge.send(render({ scroll: true }));
    bridge.send({ type: "inspector", enabled: inspector.value });
    return;
  }
  try {
    const storeId = designer.storeId.value!;
    const at = (part: HistoryFile) => {
      const item = itemOf(part);
      return item ? contentVersion(storeId, version.id, item) : Promise.resolve(undefined);
    };
    const groupAt = async (sectionGroup: SectionGroup) => {
      const stored = (await at(sectionGroup)) as { content?: unknown } | undefined;
      if (stored === undefined) return undefined;
      return Array.isArray(stored?.content) ? (stored.content as Item[]) : [];
    };
    const [saved, header, footer] = await Promise.all([
      at("page").then((x) => (x === undefined ? undefined : toDocument(x))),
      groupAt("header"),
      groupAt("footer"),
    ]);
    if (request !== versionPreviews) return;
    previewing.value = version;
    const groups = designer.groupsPreview.value;
    const shared = new Map([...designer.components].map(([id, x]) => [id, x && { content: x.content, label: x.name }]));
    // The version goes first: it ends any text being edited in the preview, and only then the inspector goes off.
    const { theme } = draft(groups && { header: header ?? groups.header, footer: footer ?? groups.footer });
    versionView = {
      draft: { type: "draft", theme: { ...theme, isVersion: true } },
      render: render({ preview: saved ? resolveRefs(pageOnly(saved), shared) : undefined, selection: null }),
    };
    bridge.send(versionView.draft);
    bridge.send(versionView.render);
    bridge.send({ type: "inspector", enabled: false });
  } catch {
    if (request === versionPreviews) notification.error(t("SITE_BUILDER.DESIGNER.HISTORY.PREVIEW_FAILED"));
  }
}
watch(
  () => designer.preview.value,
  () => {
    const shown = !!previewing.value;
    endVersionPreview();
    if (!shown) return;
    bridge.send(draft());
    sendRender.cancel();
    bridge.send(render());
    bridge.send({ type: "inspector", enabled: inspector.value });
  },
);

async function reopen() {
  const file = designer.file.value;
  await (file ? designer.open(file) : designer.open({ groupId: designer.groupId.value!, storeId: designer.storeId.value! }));
  endVersionPreview();
  await versionHistory.value?.reload();
}

async function checkAssistantSave() {
  // The assistant may also have created a custom section type, which the picker offers once the theme status shows it.
  const [changed] = await Promise.all([designer.pageChangedOnServer().catch(() => false), designer.refreshThemeStatus()]);
  if (!changed) return;
  notifyPagesChanged();
  if (designer.dirty.value) notification.warning(t("SITE_BUILDER.DESIGNER.ASSISTANT_CHANGED"));
  else await reopen().catch(() => undefined);
}

// The assistant says when it saved the page; one that does not is checked once its panel closes.
const aiAgent = inject(AiAgentServiceKey, null);
if (aiAgent) {
  // vc-shell passes on every message type the assistant sends, not only those its types name.
  const stopListening = aiAgent.onMessage((message) => {
    if ((message.type as string) === "RELOAD_BLADE") void checkAssistantSave();
  });
  onBeforeUnmount(stopListening);
  watch(aiAgent.isOpen, (open, wasOpen) => {
    if (wasOpen && !open) void checkAssistantSave();
  });
}

async function restoreVersion(version: HistoryVersion) {
  if (!(await showConfirmation(t("SITE_BUILDER.DESIGNER.HISTORY.CONFIRM", { version: version.label })))) return;
  if (designer.busy.value) return;
  try {
    if (version.items) await restoreSiteVersion(version, version.items);
    else {
      await designer.restore(version.id);
      await reloadHistory();
    }
    notification.success(t("SITE_BUILDER.DESIGNER.HISTORY.RESTORED"));
  } catch {
    notification.error(t("SITE_BUILDER.DESIGNER.HISTORY.RESTORE_FAILED"));
  }
}

async function restoreSiteVersion(version: HistoryVersion, items: string[]) {
  const storeId = designer.storeId.value!;
  const files = filesOf(version);
  designer.busy.value = "restoring";
  try {
    await restoreContentVersion(storeId, version.id, items);
    if (files.includes("page")) notifyPagesChanged();
    await Promise.all([
      files.includes("rules") ? rules.load(storeId, themeName.value!).catch(() => undefined) : undefined,
      files.some((x) => Object.values<HistoryFile>(LOOK_FILES).includes(x)) ? loadTheme(storeId).catch(() => undefined) : undefined,
    ]);
    if (files.some((x) => !THEME_ONLY_FILES.includes(x))) await reopen().catch(() => undefined);
    else await Promise.all([versionHistory.value?.reload(), designer.refreshThemeStatus()]).catch(() => undefined);
  } finally {
    designer.busy.value = undefined;
  }
}

const discardChoices = computed(() =>
  discardOptions({
    page: designer.discardable.value.page,
    theme: designer.discardable.value.theme,
    template: designer.themeFileOpen.value,
    hasAccess,
    sectionName: (type) => designer.sectionSchema(type)?.name,
    pageName: designer.templateKey.value?.includes(".") ? templateName(designer.templateKey.value) : undefined,
    neverPublished: designer.neverPublished.value,
  }),
);
const hasDraft = computed(() => discardChoices.value.some((x) => x.allowed));
const discarding = ref<DiscardOption[]>();

async function loadTheme(storeId: string) {
  await look.load(storeId, themeName.value!);
}

async function discardChanges() {
  if (hasDraft.value) discarding.value = discardChoices.value;
  else await discardUnsaved();
}

async function discardUnsaved() {
  if (await showConfirmation(t("SITE_BUILDER.DESIGNER.CONFIRM_DISCARD_UNSAVED"))) await discardDrafts({ page: false, theme: [] });
}

type SavedPart = "page" | "look" | "rules";

/** Reads the page, the theme's look and its rules again, as they are saved, or only the parts named, and the template list when it changed. */
async function reloadAll({ templateList = false, parts = ["page", "look", "rules"] }: { templateList?: boolean; parts?: SavedPart[] } = {}) {
  const storeId = designer.storeId.value;
  const lookAgain = () => (storeId && themeName.value ? loadTheme(storeId).catch(() => undefined) : look.revert());
  await Promise.all([
    parts.includes("look") ? lookAgain() : undefined,
    parts.includes("rules") && rules.loaded.value ? rules.reload().catch(() => undefined) : undefined,
    templateList ? loadTemplateKeys() : undefined,
  ]);
  if (parts.includes("page")) await reopen();
}

async function discardDrafts(choice: { page: boolean; theme: DiscardThemePart[] }) {
  discarding.value = undefined;
  // Taken now: a reload that fails leaves the page without a key, and its kept copy would outlive the discard.
  const given = keptEdits.held();
  const drafts = choice.page || choice.theme.length > 0;
  const removed = removedParts(discardChoices.value, [...(choice.page ? (["page"] as const) : []), ...choice.theme]).map((x) => x.part);
  const removedTemplate = removed.includes("page") ? designer.templateKey.value : undefined;
  let failed = false;
  try {
    if (drafts && (await designer.discardDrafts(choice))) {
      readSavedCustomSections.forget(removed.filter(isCustomSectionPart));
      if (removedTemplate) readSavedTemplates.forget([removedTemplate]);
    }
    if (choice.page) notifyPagesChanged();
  } catch {
    failed = true;
  }
  look.revert();
  try {
    await reloadAll({ templateList: !!removedTemplate });
  } finally {
    keptEdits.drop(given);
  }
  if (failed) notification.error(t("SITE_BUILDER.DESIGNER.HISTORY.DISCARD_FAILED"));
  else if (drafts) notification.success(t("SITE_BUILDER.DESIGNER.HISTORY.DISCARDED"));
}

// A template has no Publish of its own: it goes live with the theme.
const publishShown = computed(() =>
  publishActions({ template: designer.themeFileOpen.value, shared: !!designer.shared.value, mayPublish: hasAccess(PERMISSIONS.publish) }),
);
const themePublish = computed(() =>
  themePublishButton({ status: designer.themeStatus.value, unsaved: unsaved.value, busy: !!designer.busy.value }),
);

const publishTitle = computed(() => {
  const status = designer.status.value;
  if (status.pending && !status.awaitingMerge) return "SITE_BUILDER.DESIGNER.PUBLISHING";
  return status.awaitingMerge && status.hasChanges ? "SITE_BUILDER.DESIGNER.RETRY_PUBLISH" : "SITE_BUILDER.DESIGNER.PUBLISH";
});

const sitePanel = ref(false);
const gitHubBanner = useGitHubMissingBanner(() => designer.storeId.value, () => enableHistory());
async function loadSiteHistory(storeId: string) {
  siteHistory.value = await historyStatus(storeId).catch(() => undefined);
}
function enableHistory() {
  const storeId = designer.storeId.value;
  if (!storeId) return;
  const file = designer.file.value;
  fullView.value = false;
  sitePanel.value = true;
  if (maximized) maximized.value = false;
  openBlade({
    name: "SiteBuilderGit",
    param: storeId,
    onClose: async () => {
      sitePanel.value = false;
      if (maximized) maximized.value = true;
      const [{ on }] = await Promise.all([
        gitFlowOf(storeId, file?.theme ?? (await storeTheme(storeId))),
        loadSiteHistory(storeId),
        gitHubBanner.refresh(),
      ]);
      // What is open may have changed to another page or a template, which stays as it is.
      if (!on || !file || file.type === "themes" || designer.file.value?.path !== file.path) return;
      if (unsaved.value) designer.gitFlow.value = true;
      else await designer.open(file);
    },
  });
}

const toolbar = computed<IBladeToolbar[]>(() => [
  {
    id: "save",
    title: t(designer.busy.value === "saving" ? "SITE_BUILDER.DESIGNER.SAVING" : "SITE_BUILDER.DESIGNER.SAVE"),
    icon: "lucide-save",
    disabled: !unsaved.value || !!designer.busy.value || merging.value,
    shortcut: hotkey.mod.s,
    clickHandler: () => save(),
  },
  {
    id: "undo",
    title: t("SITE_BUILDER.DESIGNER.UNDO"),
    icon: "lucide-undo-2",
    disabled: !designer.canUndo.value,
    clickHandler: designer.undo,
  },
  {
    id: "redo",
    title: t("SITE_BUILDER.DESIGNER.REDO"),
    icon: "lucide-redo-2",
    disabled: !designer.canRedo.value,
    clickHandler: designer.redo,
  },
  {
    id: "publish",
    title: t(publishTitle.value),
    icon: "lucide-upload",
    isVisible: publishShown.value.page,
    disabled: !designer.canPublish.value,
    clickHandler: publishPage,
  },
  {
    id: "publish-theme",
    title: t(themePublish.value.label.key, { count: themePublish.value.label.count }),
    icon: "lucide-palette",
    isVisible: publishShown.value.theme,
    disabled: themePublish.value.disabled,
    clickHandler: publishTheme,
  },
  {
    id: "unpublish",
    title: t("SITE_BUILDER.DESIGNER.UNPUBLISH"),
    icon: "lucide-cloud-off",
    isVisible: publishShown.value.page && (!!designer.status.value.published || !!designer.status.value.liveBehind),
    disabled: !designer.canUnpublish.value,
    clickHandler: () => publish(false),
  },
  {
    id: "discard",
    title: t("SITE_BUILDER.DESIGNER.HISTORY.DISCARD"),
    icon: "lucide-rotate-ccw",
    isVisible: !designer.shared.value && (unsaved.value || hasDraft.value),
    disabled: !!designer.busy.value,
    clickHandler: discardChanges,
  },
  {
    id: "promote",
    title: t("SITE_BUILDER.DESIGNER.PROMOTE"),
    icon: "lucide-rocket",
    isVisible: !!designer.status.value.production && hasAccess(PERMISSIONS.promote),
    disabled: !designer.canPromote.value,
    clickHandler: promote,
  },
  {
    id: "preview",
    title: t("SITE_BUILDER.DESIGNER.OPEN_PREVIEW"),
    icon: "lucide-external-link",
    isVisible: !designer.shared.value,
    disabled: designer.dirty.value || (!storefront.value?.url && !designer.gitFlow.value),
    clickHandler: openPreview,
  },
  {
    id: "rules",
    title: t("SITE_BUILDER.DESIGNER.RULES.TITLE"),
    icon: "lucide-split",
    isVisible: !!designer.templateKey.value,
    clickHandler: () => {
      if (rulesOpen.value) rulesOpen.value = false;
      else openRules();
    },
  },
  {
    id: "history",
    title: t("SITE_BUILDER.DESIGNER.HISTORY.TITLE"),
    icon: "lucide-history",
    isVisible: historyOffered.value === "history",
    clickHandler: () => (historyOpen.value ? closeHistory() : openHistory()),
  },
  {
    id: "enable-history",
    title: t("SITE_BUILDER.GIT.TURN_ON"),
    icon: "lucide-history",
    isVisible: historyOffered.value === "enable",
    clickHandler: enableHistory,
  },
  {
    id: "full-view",
    title: t(fullView.value ? "SITE_BUILDER.DESIGNER.EXIT_FULL_VIEW" : "SITE_BUILDER.DESIGNER.FULL_VIEW"),
    icon: fullView.value ? "lucide-minimize-2" : "lucide-maximize-2",
    isVisible: designerShown.value,
    clickHandler: () => (fullView.value = !fullView.value),
  },
]);

const barActions = computed(() =>
  toolbar.value
    .filter((item) => item.isVisible !== false && (item.id !== "full-view" || !fullView.value))
    .map((item) => {
      const named = item.id === "publish" || item.id === "publish-theme" || item.id === "save";
      let variant: "primary" | "secondary" | "ghost" = "ghost";
      if (item.id === "save") variant = "primary";
      else if (item.id === "publish" || item.id === "publish-theme") variant = "secondary";
      return { ...item, variant, label: named ? item.title : undefined };
    }),
);

useBeforeUnload(unsaved);
// Returning true keeps the blade open.
onBeforeClose(async () => {
  if (unsaved.value && !(await showConfirmation(t("SITE_BUILDER.DESIGNER.DISCARD")))) return true;
  keptEdits.giveUp();
  return false;
});

// Held while the designer is open: the lists under it go back to their store once it closes.
let releaseStore: (() => boolean) | undefined;
let unmounted = false;
onBeforeUnmount(() => {
  unmounted = true;
  if (releaseStore?.()) notifyPagesChanged();
});

const { getApiClient } = useApiClient(SiteBuilderPageClient);
/** Nothing is opened for an archived page, and `openFailed` is set when there is nothing to open. */
async function startOpening(target: Record<string, string> | undefined): Promise<{ storeId: string; open: Promise<void> } | undefined> {
  if (param.value) {
    group.value = await (await getApiClient()).getGroup(param.value);
    if (archived.value) return undefined;
    const storeId = group.value.storeId!;
    home = { groupId: param.value, storeId };
    return { storeId, open: designer.open(home) };
  }
  if (target?.storeId && target.sharedComponentId) {
    const storeId = target.storeId;
    return { storeId, open: designer.open({ sharedComponentId: target.sharedComponentId, storeId }) };
  }
  if (target?.storeId && target.path) {
    const storeId = target.storeId;
    const page: FilePage = { storeId, path: target.path, type: target.type || "pages", theme: await storeTheme(storeId) };
    if (page.type !== "themes") home = page;
    return { storeId, open: designer.open(page) };
  }
  openFailed.value = true;
  return undefined;
}

onMounted(async () => {
  const target = param.value ? undefined : (query.value ?? restoreQueryFromAddress());
  openedForShared.value = !!target?.sharedComponentId;
  let opening: Awaited<ReturnType<typeof startOpening>>;
  try {
    opening = await startOpening(target);
  } catch {
    openFailed.value = true;
    return;
  }
  if (!opening) return;
  const { storeId, open } = opening;
  // The assets library picker works on this store.
  if (!unmounted) releaseStore = useUrlParams().holdStoreId(storeId);
  void previewAs.load(storeId);
  void loadStoredCatalog(storeId);
  if (mayEditTheme) void themeDesign.load(storeId);
  await Promise.all([
    open,
    storeTheme(storeId).then((name) => {
      themeName.value = name;
      return Promise.all([
        loadTheme(storeId),
        target?.sharedComponentId ? undefined : loadSiteHistory(storeId),
        target?.sharedComponentId ? undefined : loadTemplateKeys(),
        // The preview gets the rules with the theme: they choose a content page's template too.
        target?.sharedComponentId || rules.loaded.value ? undefined : rules.load(storeId, name).catch(() => undefined),
      ]);
    }).catch(() => undefined),
    loadStorefront(storeId)
      .then((x) => {
        storefront.value = x;
        catalog.value = x.catalog;
        storeLanguages.value = x.languages;
        url.value = previewUrl(x.url, x.previewPath);
      })
      .catch(() => undefined)
      .finally(() => (storefrontChecked.value = true)),
  ]);
  homeTitle.value = home && !designer.templateKey.value ? title.value : undefined;
  // A shared component has no template: the address may hold the one of the designer it was opened from.
  const reloaded = target?.sharedComponentId ? undefined : templateInUrl();
  if (reloaded && reloaded !== designer.templateKey.value && pageTypeOf(reloaded) && !deletedTemplates.value.includes(reloaded) && switcherShown.value) await switchTo(reloaded);
  else if (designer.templateKey.value) await enterTemplate();
  if (!unmounted) await offerKeptEdits();
});

const bladeStack = inject(BladeStackKey, null);
const router = useRouter();
/** Read after the designer has loaded: on a reload the shell opens this blade without its query, while the address still reads "#/". */
function templateInUrl(): string | undefined {
  const value = query.value?.template ?? router.currentRoute.value.query.template;
  return typeof value === "string" ? value : undefined;
}
/**
 * A shared component or a file page is opened by query alone, and the shell reopens a blade from the address with its param only.
 * The history's location, not the current route: the shell opens this blade while the navigation to it is still under way.
 */
function restoreQueryFromAddress(): Record<string, string> | undefined {
  const address = router.resolve(router.options.history.location).query;
  const keys = address.sharedComponentId ? ["storeId", "sharedComponentId"] : ["storeId", "path", "type", "cultureName"];
  const restored: Record<string, string> = {};
  for (const key of keys) {
    const value = address[key];
    if (typeof value === "string" && value) restored[key] = value;
  }
  if (!restored.storeId || (!restored.sharedComponentId && !restored.path)) return undefined;
  // The stack writes the address from the blades' queries, so the next reload finds it there too.
  bladeStack?.updateBladeQuery(bladeId.value, restored);
  return restored;
}
watch(designer.templateKey, (key) => {
  bladeStack?.updateBladeQuery(bladeId.value, { template: key ?? "" });
  // The stack only keeps the query for its next URL write, so the URL is written here.
  const urlQuery = { ...router.currentRoute.value.query };
  if (key) urlQuery.template = key;
  else delete urlQuery.template;
  void router.replace({ query: urlQuery });
});

let home: { groupId: string; storeId: string } | FilePage | undefined;
const themeName = ref<string>();
const templateKeyList = ref<string[]>([]);
/** What a rule or a page may pick: a deleted template is gone with the next publication. */
const usableTemplateKeys = computed(() => templateKeyList.value.filter((key) => !deletedTemplates.value.includes(key)));
const templateKeysNotice = ref<string>();
const readSavedTemplates = savedTemplatesReader();
const readSavedCustomSections = savedCustomSectionsReader();
const customSectionsNotice = ref<string>();
let themeFilesRead = 0;
// The preview reads the published theme from the snapshot it started with, so a publication reloads it.
watch(
  () => [designer.storeId.value, designer.themeStatus.value] as const,
  ([storeId, status], [storeBefore, statusBefore]) => {
    if (storeId !== storeBefore || !statusBefore || status?.publication === statusBefore.publication) return;
    reloadPreview();
    // A publication, from here or elsewhere, removes the templates its drafts delete.
    if (!designer.shared.value) void loadTemplateKeys();
  },
);
watch([() => designer.themeStatus.value, themeName], async ([status, theme]) => {
  const request = ++themeFilesRead;
  const storeId = designer.storeId.value;
  if (!status || !theme || !storeId) {
    themeTemplates.value = undefined;
    savedCustomSections.value = undefined;
    designer.customSectionTypes.value = undefined;
    customSectionsNotice.value = undefined;
    return;
  }
  const scope = `${storeId}/${theme}`;
  // A failed read keeps the files read before.
  await Promise.all([
    designer.shared.value
      ? undefined
      : readSavedTemplates(scope, status, {
          keys: () => templateKeys(storeId, theme),
          read: async (key) => (await findTemplate({ storeId, theme, type: "themes", path: templatePath(theme, key) })).doc,
          live: (key) => findLiveTemplate(storeId, templatePath(theme, key)),
        })
          .then((templates) => {
            if (request === themeFilesRead) themeTemplates.value = templates && { files: templates, drafted: draftedTemplateKeys(status).length > 0 };
          })
          .catch(() => undefined),
    readSavedCustomSections(scope, status, {
      keys: () => customSectionTypes(storeId, theme),
      read: (type) => findCustomSection(storeId, theme, type),
      live: (type) => findLiveCustomSection(storeId, theme, type),
    })
      .then((types) => {
        if (request !== themeFilesRead) return;
        savedCustomSections.value = types;
        designer.customSectionTypes.value = readSavedCustomSections.keysOf(scope, status);
        customSectionsNotice.value = undefined;
      })
      .catch(() => {
        if (request !== themeFilesRead) return;
        designer.customSectionTypes.value = readSavedCustomSections.keysOf(scope, status);
        if (!designer.customSectionTypes.value) savedCustomSections.value = undefined;
        customSectionsNotice.value = t("SITE_BUILDER.DESIGNER.CUSTOM_SECTIONS_LIST_FAILED");
      }),
  ]);
});
const catalog = ref<CatalogContext>();
watchEffect(() => {
  designer.language.value = editLanguage.value;
  designer.languages.value = { all: storeLanguages.value, default: catalog.value?.cultureName };
});
watch(editLanguage, () => {
  sendRender.cancel();
  if (!versionView) bridge.send(render());
});
const rulesOpen = ref(false);
const switcherShown = computed(() => !designer.shared.value && !!themeName.value && mayEditTemplates);
const reported = ref<Resolved>();
const rulesChoice = computed<RulesPick | undefined>(() => reported.value && rulesPick(reported.value, rules.loaded.value ? rules.rules.value : undefined));
const whyOf = (r: RulesPick) =>
  r.rule === null
    ? t("SITE_BUILDER.DESIGNER.RULES.TEST_DEFAULT")
    : t("SITE_BUILDER.DESIGNER.RULES.TEST_RULE", { number: r.rule === undefined ? (r.ruleId ?? "") : r.rule + 1 });

async function loadTemplateKeys() {
  const storeId = designer.storeId.value;
  if (!storeId || !themeName.value) return;
  try {
    templateKeyList.value = await templateKeys(storeId, themeName.value);
    templateKeysNotice.value = undefined;
  } catch {
    // The keys read before stay listed; the switcher always lists the default templates.
    templateKeysNotice.value = t("SITE_BUILDER.DESIGNER.TEMPLATES.LIST_FAILED");
  }
}

function openRules() {
  designer.selection.value = null;
  historyOpen.value = false;
  rulesOpen.value = true;
}

const previewPicks = useLocalStorage<Record<string, NamedEntity>>("vc-page-designer-preview-with", {});
const pickKey = (type: PageType) => `${designer.storeId.value}:${type}`;
const previewed = computed(() => (designer.pageType.value ? previewPicks.value[pickKey(designer.pageType.value)] : undefined));
const previewUrlOf = computed(() => {
  const type = designer.pageType.value;
  if (!type) return undefined;
  return previewed.value ? entityUrl(type, previewed.value.id) : templateEntry(designer.schemas.value, type).entry.previewUrl;
});

function pickEntity(entity: NamedEntity) {
  const type = designer.pageType.value;
  if (!type || entity.id === previewed.value?.id) return;
  previewPicks.value = { ...previewPicks.value, [pickKey(type)]: entity };
}
watch(previewUrlOf, (to) => {
  if (!to || !designer.templateKey.value) return;
  reported.value = undefined;
  sendRender.cancel();
  if (previewing.value) void previewVersion(previewing.value);
  else bridge.send(render());
});

async function firstEntity(type: PageType, ctx: CatalogContext, storeId: string): Promise<NamedEntity | undefined> {
  if (type === "product") return (await searchProducts(ctx))[0];
  if (type === "category") return (await searchCategories(ctx))[0];
  return (await searchPages(storeId)).map((x) => ({ id: x.permalink, name: x.name }))[0];
}

async function enterTemplate() {
  const type = designer.pageType.value;
  const ctx = catalog.value;
  const storeId = designer.storeId.value;
  if (!type || !ctx || !storeId) return;
  await Promise.all([
    rules.loaded.value || !themeName.value ? undefined : rules.load(storeId, themeName.value).catch(() => undefined),
    previewed.value
      ? undefined
      : (async () => {
          const first = await firstEntity(type, ctx, storeId);
          if (first) previewPicks.value = { ...previewPicks.value, [pickKey(type)]: first };
        })().catch(() => undefined),
  ]);
}

/**
 * Opens another document once the user gives up the unsaved edits, if any: their kept copies go once it is open, and the kept edits
 * of the one opened are offered. `open` answers false when it opened nothing, which leaves the edits and their copies as they were.
 */
async function leaveFor(open: () => Promise<boolean>) {
  if (unsaved.value && !(await showConfirmation(t("SITE_BUILDER.DESIGNER.TEMPLATES.CONFIRM_SWITCH")))) return;
  await leave(open);
}

async function leave(open: () => Promise<boolean>) {
  const given = keptEdits.held();
  if (!(await open())) return;
  keptEdits.drop(given);
  await offerKeptEdits();
}

async function switchTo(key: string | null) {
  const storeId = designer.storeId.value;
  const theme = themeName.value;
  if (!storeId || !theme || (key === null && !home)) return;
  await leaveFor(() => openKey(storeId, theme, key));
}

/** Unsaved edits are dropped: the caller has asked. */
async function openKey(storeId: string, theme: string, key: string | null) {
  look.revert();
  if (rules.dirty.value) await rules.load(storeId, theme).catch(() => undefined);
  historyOpen.value = false;
  endVersionPreview();
  reported.value = undefined;
  const opened = key ? await openTemplate({ storeId, theme, type: "themes", path: templatePath(theme, key) }) : await openHome();
  if (opened === "template") await enterTemplate();
  else rulesOpen.value = false;
  reloadPreview();
  return true;
}

async function openHome(): Promise<"page"> {
  await designer.open(home!);
  return "page";
}

async function openTemplate(source: FilePage): Promise<"template" | "page" | "failed"> {
  await designer.open(source);
  if (!designer.loadError.value) return "template";
  if (!home) return "failed";
  notification.error(t("SITE_BUILDER.DESIGNER.TEMPLATES.OPEN_FAILED"));
  return openHome();
}

const mayDeleteTemplates = hasAccess(PERMISSIONS.update) && mayEditTemplates;

async function notifyDeleteRefused(key: string, name: string, e: unknown) {
  if (e instanceof ApiError && e.status === 412) {
    if (designer.templateKey.value !== key) {
      notification.error(t("SITE_BUILDER.DESIGNER.TEMPLATES.DELETE_CHANGED", { name }));
      await designer.refreshThemeStatus();
      return;
    }
    // Edits of the old version would fail every save. Only the template is read again, so look and rule edits stay,
    // and the next delete sends the new version.
    const message = designer.dirty.value ? "SITE_BUILDER.DESIGNER.TEMPLATES.DELETE_CHANGED_UNSAVED" : "SITE_BUILDER.DESIGNER.TEMPLATES.DELETE_CHANGED";
    notification.error(t(message, { name }));
    await reopen().catch(() => undefined);
  } else if (e instanceof TemplateInUseError) {
    const lines = describeReferences(e.references, t);
    notification.error(
      h("div", [h("p", t("SITE_BUILDER.DESIGNER.TEMPLATES.DELETE_IN_USE", { name })), h("ul", { style: ERROR_LIST_STYLE }, lines.map((x) => h("li", x)))]),
      { timeout: false },
    );
  } else {
    notifyFailure(t("SITE_BUILDER.DESIGNER.TEMPLATES.DELETE_FAILED", { name }), e);
    if (e instanceof ApiError && e.status === 404) await Promise.all([designer.refreshThemeStatus(), loadTemplateKeys()]);
  }
}

async function deleteTemplateKey(key: string) {
  const storeId = designer.storeId.value;
  const theme = themeName.value;
  const type = pageTypeOf(key);
  if (!storeId || !theme || !type || designer.busy.value) return;
  // The switcher can open or leave the template while the versions are read.
  const isOpen = () => designer.templateKey.value === key;
  const name = templateName(key);
  const path = templatePath(theme, key);
  let version: string;
  try {
    // The version the editor shows, or else the one read before asking: a save after it refuses the deletion.
    [version] = await Promise.all([
      (isOpen() && designer.themeFileVersion(path)) || loadThemeFile(storeId, path).then((x) => x.eTag),
      designer.refreshThemeStatus(),
    ]);
  } catch (e) {
    notifyFailure(t("SITE_BUILDER.DESIGNER.TEMPLATES.DELETE_FAILED", { name }), e);
    return;
  }
  // Deleted elsewhere: the refreshed switcher shows it so.
  if (deletedTemplates.value.includes(key)) return;
  // The default template opens in place of the open one, which drops every unsaved edit.
  const dropsUnsaved = isOpen() && unsaved.value;
  const question = t(deleteConfirmation(designer.themeStatus.value, theme, path), { name });
  if (!(await showConfirmation(dropsUnsaved ? t("SITE_BUILDER.DESIGNER.TEMPLATES.CONFIRM_DELETE_UNSAVED", { question }) : question))) return;
  let published: boolean;
  designer.busy.value = "restoring";
  try {
    published = (await deleteTemplate(storeId, key, version)).published;
  } catch (e) {
    designer.busy.value = undefined;
    await notifyDeleteRefused(key, name, e);
    return;
  }
  designer.busy.value = undefined;
  // A template never published is gone at once; a published one stays listed as deleted until the theme is published.
  if (!published) {
    templateKeyList.value = templateKeyList.value.filter((x) => x !== key);
    readSavedTemplates.forget([key]);
  }
  notification.success(t(published ? "SITE_BUILDER.DESIGNER.TEMPLATES.DELETED_DRAFT" : "SITE_BUILDER.DESIGNER.TEMPLATES.DELETED_NOW", { name }));
  if (isOpen()) await leave(() => openKey(storeId, theme, type));
  else await designer.refreshThemeStatus();
}

async function restoreTemplateKey(key: string) {
  const storeId = designer.storeId.value;
  const theme = themeName.value;
  if (!storeId || !theme || designer.busy.value) return;
  const name = templateName(key);
  designer.busy.value = "restoring";
  try {
    await discardDesigner(storeId, { themeFiles: [templatePath(theme, key)] });
  } catch (e) {
    notifyFailure(t("SITE_BUILDER.DESIGNER.TEMPLATES.RESTORE_FAILED", { name }), e);
    return;
  } finally {
    designer.busy.value = undefined;
  }
  notification.success(t("SITE_BUILDER.DESIGNER.TEMPLATES.RESTORED", { name }));
  await designer.refreshThemeStatus();
}

const creating = ref<{ type: PageType; name: string }>();
const newKey = computed(() => (creating.value ? alternateKey(creating.value.type, creating.value.name) : undefined));
const newKeyTaken = computed(() => !!newKey.value && usableTemplateKeys.value.includes(newKey.value));
const newKeyError = computed(() => {
  if (newKeyTaken.value) return t("SITE_BUILDER.DESIGNER.TEMPLATES.EXISTS");
  return creating.value?.name.trim() && !newKey.value ? t("SITE_BUILDER.DESIGNER.TEMPLATES.NAME_WITHOUT_KEY") : undefined;
});
const startCreate = (type: PageType) => (creating.value = { type, name: "" });
const listTemplateKey = (key: string) => (templateKeyList.value = [...new Set([...templateKeyList.value, key])].sort(byCodeUnit));
const creatingNow = ref(false);
async function createTemplate() {
  if (creatingNow.value) return;
  creatingNow.value = true;
  try {
    await createAndOpenTemplate();
  } finally {
    creatingNow.value = false;
  }
}
async function createAndOpenTemplate() {
  const key = newKey.value;
  const storeId = designer.storeId.value;
  const theme = themeName.value;
  const target = creating.value;
  if (!key || !target || newKeyTaken.value || !storeId || !theme) return;
  const file = (k: string): FilePage => ({ storeId, theme, type: "themes", path: templatePath(theme, k) });
  await leaveFor(async () => {
    try {
      const [base, created] = await Promise.all([findFilePage(file(target.type)), loadThemeFile(storeId, file(key).path)]);
      // Someone created it meanwhile: the name is taken.
      if (created.content !== undefined) {
        listTemplateKey(key);
        return false;
      }
      const doc = startingTemplate(target.type, base && designer.withoutNotInStorefront(base), templateEntry(designer.schemas.value, target.type).entry, designer.mainItem);
      const content = filePageContent({ ...doc, settings: { ...doc.settings, name: target.name.trim() } });
      await saveDesigner(storeId, { themeFiles: [{ path: file(key).path, eTag: created.eTag, content }] }, designer.handshake.value?.hash);
    } catch (e) {
      // Someone created it since the read: the save finds it.
      if (e instanceof SaveConflictError) listTemplateKey(key);
      else notifyFailure(t("SITE_BUILDER.DESIGNER.TEMPLATES.CREATE_FAILED"), e);
      return false;
    }
    creating.value = undefined;
    listTemplateKey(key);
    look.revert();
    if (rules.dirty.value) await rules.load(storeId, theme).catch(() => undefined);
    if ((await openTemplate(file(key))) === "template") await enterTemplate();
    else rulesOpen.value = false;
    reloadPreview();
    return true;
  });
}

const inEffect = computed(() => {
  const key = designer.templateKey.value;
  const r = rulesChoice.value;
  if (!key || !r || r.pageType !== designer.pageType.value) return undefined;
  const why = whyOf(r);
  const other = r.template !== key;
  return {
    text: t("SITE_BUILDER.DESIGNER.TEMPLATES.IN_EFFECT", { name: templateName(r.template), why }),
    other,
    title: other ? t("SITE_BUILDER.DESIGNER.TEMPLATES.IN_EFFECT_OTHER", { name: previewed.value?.name ?? "", template: templateName(r.template) }) : undefined,
  };
});

// The storefront's descriptors lack these page-level fields.
watchEffect(() => {
  const type = designer.pageType.value;
  const page = !designer.shared.value && !type && (!!designer.groupId.value || designer.file.value?.type === "pages");
  const fields: Field[] = [];
  if (type === "page") {
    fields.push({
      id: "layout",
      type: "select",
      label: t("SITE_BUILDER.DESIGNER.TEMPLATES.LAYOUT"),
      required: true,
      default: "full",
      options: ["full", "minimal", "blank"].map((value) => ({ value, label: t(`SITE_BUILDER.DESIGNER.TEMPLATES.LAYOUTS.${value.toUpperCase()}`) })),
    });
  } else if (page) {
    const chosen = designer.doc.value.settings.template;
    const r = rulesChoice.value?.pageType === "page" ? rulesChoice.value : undefined;
    const own = typeof chosen === "string" && chosen ? chosen : undefined;
    let info = t("SITE_BUILDER.DESIGNER.TEMPLATES.TEMPLATE_HINT");
    // The storefront leaves a template it does not have to the rules, so the preview tells what is in effect.
    if (own && (!r || r.template === own)) info = t("SITE_BUILDER.DESIGNER.TEMPLATES.TEMPLATE_CHOSEN", { name: templateName(own) });
    else if (r)
      info = t("SITE_BUILDER.DESIGNER.TEMPLATES.TEMPLATE_IN_EFFECT", { name: templateName(r.template), why: whyOf(r) });
    fields.push({
      id: "template",
      type: "select",
      label: t("SITE_BUILDER.DESIGNER.TEMPLATES.TEMPLATE"),
      placeholder: t("SITE_BUILDER.DESIGNER.TEMPLATES.BY_RULES"),
      info,
      options: ["page", ...usableTemplateKeys.value.filter((key) => key !== "page" && pageTypeOf(key) === "page")].map((value) => ({ value, label: templateName(value) })),
    });
  }
  designer.extraPageFields.value = fields;
});
</script>

<style lang="scss" scoped>
@media (min-width: 768px) {
  .pd-full-view :deep(.vc-blade__header),
  .pd-full-view :deep(.vc-blade__toolbar),
  .pd-own-actions :deep(.vc-blade__toolbar) {
    display: none;
  }

  // The admin shell's environment ribbon holds the top-right corner, so the bar keeps clear of it.
  :global(.vc-app__main-content:has(> .as-ribbon) .pd--full-view .pd__canvas-bar) {
    padding-right: 112px;
  }

  :global(.vc-app__main-content:has(> .as-ribbon) .pd--full-view .pd-settings__head) {
    padding-right: 64px;
  }
}

.pd {
  display: flex;
  height: 100%;
  min-height: 0;
  background: var(--neutrals-50);

  &__left,
  &__right {
    flex: none;
    width: 300px;
    min-height: 0;
    overflow-y: auto;
    background: var(--additional-50);
  }

  &__left {
    border-right: 1px solid var(--neutrals-200);
  }

  &__notice {
    display: flex;
    align-items: flex-start;
    gap: 6px;
    margin: 8px 8px 0;
    padding: 8px 10px;
    border-radius: 6px;
    background: var(--primary-50);
    color: var(--primary-700);
    font-size: 12px;
    line-height: 16px;
  }

  &__modes {
    display: flex;
    gap: 4px;
    padding: 8px 8px 0;
  }

  &__mode {
    flex: 1;
    display: flex;
    align-items: center;
    justify-content: center;
    gap: 6px;
    height: 32px;
    border: 0;
    border-radius: 6px;
    background: none;
    color: var(--neutrals-500);
    font: inherit;
    font-size: 13px;
    cursor: pointer;

    &:hover {
      background: var(--neutrals-100);
    }

    &--on,
    &--on:hover {
      background: var(--primary-50);
      color: var(--primary-700);
      font-weight: 600;
    }
  }

  &__right {
    border-left: 1px solid var(--neutrals-200);
    overflow: hidden;
  }

  &--fullscreen &__left,
  &--fullscreen &__right {
    display: none;
  }

  @media (max-width: 1280px) {
    &__left,
    &__right {
      width: 260px;
    }
  }

  @media (max-width: 767px) {
    flex-direction: column;
    overflow-y: auto;

    &__left,
    &__right {
      width: auto;
      overflow: visible;
      border: 0;
      border-bottom: 1px solid var(--neutrals-200);
    }

    &__canvas {
      display: none;
    }
  }

  &__canvas {
    position: relative;
    flex: 1;
    min-width: 0;
    display: flex;
    flex-direction: column;
  }

  @media (min-width: 768px) {
    &--full-view {
      display: grid;
      grid-template: "bar bar bar" auto "left stage right" minmax(0, 1fr) / auto minmax(0, 1fr) auto;
    }

    &--full-view &__canvas {
      display: contents;
    }

    &--full-view &__canvas-bar {
      grid-area: bar;
      padding: 6px 8px;
      border-bottom: 1px solid var(--neutrals-200);
      background: var(--additional-50);
    }

    &--full-view &__left {
      grid-area: left;
    }

    &--full-view &__stage {
      grid-area: stage;
      padding-top: 12px;
    }

    &--full-view &__right {
      grid-area: right;
    }
  }

  &__crumbs {
    display: flex;
    align-items: center;
    gap: 2px;
    min-width: 0;
    white-space: nowrap;
  }

  &__crumb {
    padding: 2px 4px;
    border: 0;
    border-radius: 4px;
    background: none;
    color: var(--neutrals-500);
    font: inherit;
    font-size: 13px;
    cursor: pointer;

    &:hover {
      background: var(--neutrals-100);
      color: var(--neutrals-900);
    }
  }

  &__crumb-sep {
    flex: none;
    color: var(--neutrals-400);
  }

  &__name {
    display: flex;
    align-items: baseline;
    gap: 8px;
    min-width: 0;
    white-space: nowrap;

    strong {
      font-size: 14px;
      font-weight: 600;
    }

    small {
      overflow: hidden;
      text-overflow: ellipsis;
      color: var(--neutrals-500);
      font-size: 12px;
    }
  }

  &__actions {
    display: flex;
    align-items: center;
    gap: 4px;
    margin-left: 8px;
    padding-left: 12px;
    border-left: 1px solid var(--neutrals-200);
  }

  // a line of its own under the bar's controls, right above the preview
  &__viewing {
    flex: 1 0 100%;
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    gap: 8px;
    margin: 0;
    padding: 6px 12px;
    border-radius: 8px;
    background: var(--info-50);
    color: var(--info-700);
    font-size: 13px;
  }

  &__canvas-bar {
    // A squeezed bar spills its controls under the preview, so it keeps the height of its wrapped lines.
    flex: none;
    display: flex;
    flex-wrap: wrap;
    align-content: flex-start;
    align-items: center;
    gap: 8px;
    padding: 8px 16px;

    :deep(.vc-button) {
      flex: none;
      white-space: nowrap;
    }

    // The shell's dropdown is 100% high, which runs away in a content-sized bar once it wraps.
    :deep(.vc-dropdown) {
      height: auto;
    }
  }

  &__spacer {
    flex: 1;
  }

  &__status {
    flex: none;
    padding: 2px 10px;
    white-space: nowrap;
    border-radius: 999px;
    font-size: 12px;
    font-weight: 500;
    background: var(--neutrals-100);
    color: var(--neutrals-700);

    &--published {
      background: var(--success-50);
      color: var(--success-700);
    }

    &--shared {
      background: var(--primary-50);
      color: var(--primary-700);
    }

    &--viewing {
      display: inline-flex;
      align-items: center;
      gap: 6px;
      min-width: 0;
      overflow: hidden;
      white-space: nowrap;
      text-overflow: ellipsis;
      background: var(--primary-50);
      color: var(--primary-700);
    }

    &--pending {
      background: var(--info-50);
      color: var(--info-700);
    }

    &--changes,
    &--awaiting,
    &--behind,
    &--unsaved {
      background: var(--warning-50);
      color: var(--warning-700);
    }
  }

  &__inspector {
    display: flex;
    margin-right: 8px;
    padding: 6px 9px;
    border: 1px solid var(--neutrals-200);
    border-radius: 8px;
    background: var(--additional-50);
    color: var(--neutrals-500);
    cursor: pointer;

    &--on {
      border-color: var(--primary-200);
      background: var(--primary-50);
      color: var(--primary-700);
    }
  }

  &__schemes {
    margin-right: 8px;
  }

  &__picker {
    align-items: center;
    gap: 6px;
    font: inherit;
    font-size: 12px;
    white-space: nowrap;
  }

  &__picker-name {
    max-width: 10rem;
    overflow: hidden;
    text-overflow: ellipsis;
  }

  &__devices {
    display: flex;
    padding: 2px;
    border: 1px solid var(--neutrals-200);
    border-radius: 8px;
    background: var(--additional-50);
  }

  &__device {
    display: flex;
    padding: 5px 8px;
    border: 0;
    border-radius: 6px;
    background: none;
    color: var(--neutrals-500);
    cursor: pointer;

    &--on {
      background: var(--primary-50);
      color: var(--primary-700);
    }
  }

  &__stage {
    flex: 1;
    min-height: 0;
    display: flex;
    justify-content: center;
    padding: 0 16px 16px;
  }

  &__frame {
    position: relative;
    width: 100%;
    height: 100%;
    border-radius: 8px;
    overflow: hidden;
    background: #fff;
    box-shadow: 0 0 0 1px var(--neutrals-200);
    transition: width 0.2s;

    &--tablet {
      width: 48rem;
    }

    &--phone {
      width: 24rem;
    }

    iframe {
      display: block;
      width: 100%;
      height: 100%;
      border: 0;
    }
  }
}

.pd-dialog {
  display: flex;
  flex-direction: column;
  align-items: flex-start;
  gap: 12px;
  width: min(560px, 80vw);

  p {
    margin: 0;
    color: var(--neutrals-600);
  }

  > :deep(*) {
    align-self: stretch;
  }

  > :last-child {
    align-self: flex-end;
  }

  &--fit {
    width: auto;
  }

  &__code :deep(textarea) {
    min-height: 200px;
    font-family: ui-monospace, SFMono-Regular, Menlo, Consolas, monospace;
    font-size: 12px;
  }
}

.pd-picker__body {
  height: min(70vh, 720px);
}

.pd__frame-wait {
  position: absolute;
  inset: 0;
  display: flex;
  flex-direction: column;
  align-items: center;
  justify-content: center;
  gap: 12px;
  padding: 24px;
  background: var(--neutrals-50);
  color: var(--neutrals-500);
  font-size: 13px;
  text-align: center;

  p {
    max-width: 420px;
    margin: 0;
  }
}

.pd__spin {
  animation: pd-spin 1s linear infinite;
}

@keyframes pd-spin {
  to {
    transform: rotate(360deg);
  }
}

.pd-message {
  height: 100%;
  display: flex;
  flex-direction: column;
  align-items: center;
  justify-content: center;
  gap: 12px;
  padding: 24px;
  text-align: center;
  color: var(--neutrals-500);

  p {
    max-width: 420px;
    margin: 0;
  }
}
</style>
