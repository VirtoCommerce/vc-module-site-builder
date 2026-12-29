import { nextTick, onBeforeUnmount, watch } from "vue";
import { debounce } from "lodash-es";
import { useI18n } from "vue-i18n";
import { notification, usePopup } from "@vc-shell/framework";
import { ApiError } from "./api";
import type { HistoryFile } from "./history";
import type { ThemeDesignState } from "./useThemeDesign";
import type { ThemeLookState } from "./useThemeLook";

export interface DesignLookOptions {
  look: ThemeLookState;
  design: ThemeDesignState;
  storeId: () => string | undefined;
  /** The unsaved edits kept for a session that ends are written again, as after a save. */
  flushKept: () => void;
  notifyFailure: (heading: string, e: unknown) => void;
  notifyForbidden: (parts: HistoryFile[]) => void;
}

const PREVIEW_DELAY_MS = 400;
// Edits made while a save is on its way take another one; those made during the last are kept unsaved.
const LEAVE_SAVES = 3;
// Stays until it is closed or the edits are saved after all.
const CONFLICT_NOTIFICATION = "design-look-conflict";

/** The open own design's colors and styles as the Theme tab edits them: shown in the preview, saved, reset, and saved before another design opens. */
export function useDesignLook({ look, design, storeId, flushKept, notifyFailure, notifyForbidden }: DesignLookOptions) {
  const { t } = useI18n({ useScope: "global" });
  const { showConfirmation } = usePopup();

  // While an own design is open, the Theme tab edits its colors and styles.
  watch(() => design.design.value, look.setDesign, { immediate: true });

  // They show once the preview has built the design with them: not on every keystroke, and again after it was sent the stored sources.
  const preview = debounce(() => void design.preview(look.designPreview.value), PREVIEW_DELAY_MS);
  watch([() => look.designPreview.value, () => design.storedSends.value], preview);
  onBeforeUnmount(() => preview.cancel());

  let saving: Promise<boolean> | undefined;

  // Kept edits of a design not open, given back or its deletion undone: it opens, unless the open one has edits of its own.
  const waitingDesign = () => look.waitingDesigns.value.find((x) => design.openable(x));
  watch(waitingDesign, async (name) => {
    // it may store an edit undone since, which is then one of the open design's own
    while (saving) await saving;
    if (name && name === waitingDesign() && !look.designPreview.value && !look.styles.outOfRange.value) void design.open(name);
  });
  watch(
    () => design.list.value,
    (list) => {
      if (list) look.forgetGone((theme) => list.designs.some((x) => x.name === theme));
    },
  );

  /** A styles field still shows text its token did not take: says so, for nothing to be saved or left without it. */
  function refusesOutOfRange(): boolean {
    const style = look.styles.outOfRange.value;
    if (style) notification.error(t("SITE_BUILDER.DESIGNER.THEME.STYLE_RANGE_SAVE", { style }));
    return !!style;
  }

  /**
   * Saves the own design's colors and styles as edited, with the sources they were made over; false when that was refused. Refused because
   * the sources changed elsewhere, as by an agent, the edits stay over the sources as they are now, for a save that puts them over that.
   */
  async function save(): Promise<boolean> {
    // The one on its way changes the sources the next is made over; refused, it has told the user of a change they are to see first.
    while (saving) if (!(await saving)) return false;
    saving = write().finally(() => (saving = undefined));
    return saving;
  }

  async function write(): Promise<boolean> {
    const pending = look.pendingDesign();
    if (!pending) return true;
    try {
      const next = await design.saveSources(pending);
      if (next) pending.saved(next);
      notification.remove(CONFLICT_NOTIFICATION);
      flushKept();
      return true;
    } catch (e) {
      if (e instanceof ApiError && e.status === 412) {
        const id = storeId();
        const next = id ? await design.load(id) : undefined;
        if (next) look.rebaseDesign(next);
        notification.error(t("SITE_BUILDER.DESIGNER.THEME.DESIGN.LOOK_CONFLICT"), { timeout: false, notificationId: CONFLICT_NOTIFICATION });
      } else if (e instanceof ApiError && e.status === 403) notifyForbidden(["styles"]);
      else notifyFailure(t("SITE_BUILDER.DESIGNER.THEME.DESIGN.LOOK_SAVE_FAILED"), e);
      return false;
    }
  }

  /** Saves the open design's edits for another to open, as they belong to that one; false when it has to stay open. */
  async function leave(): Promise<boolean> {
    let refused = false;
    // it may store an edit undone since, which is then one to save
    while (saving) refused = !(await saving);
    if (refusesOutOfRange() || (refused && look.designPreview.value)) return false;
    for (let i = 0; i < LEAVE_SAVES && look.designPreview.value; i++) {
      if (!(await save()) || refusesOutOfRange()) return false;
    }
    return true;
  }

  async function open(name: string) {
    if (await leave()) await design.open(name);
  }

  /** Takes the own design back to how it was published, its unsaved edits included. */
  async function reset() {
    const edited = look.design.value;
    if (!edited) return;
    const name = design.label(edited.theme);
    if (!(await showConfirmation(t("SITE_BUILDER.DESIGNER.THEME.DESIGN.CONFIRM_RESET_LOOK", { name })))) return;
    await saving;
    // an action started while the question was open: the button is locked only for one that ran before it
    if (design.acting.value) {
      notification.error(t("SITE_BUILDER.DESIGNER.THEME.DESIGN.RESET_LOOK_BUSY"));
      return;
    }
    // another design may be open by now, as when this one was deleted elsewhere: that one was not confirmed
    if (design.design.value?.name !== edited.theme) return;
    if (!(await design.resetLook())) {
      // the list of designs, which says it as well, is not by the button
      const errors = design.actionErrors.value;
      if (errors) notification.error(errors.join(" ") || t("SITE_BUILDER.DESIGNER.THEME.DESIGN.ACTION_FAILED"));
      return;
    }
    // the look takes the sources read again first, for the edits to be dropped to those
    await nextTick();
    if (look.design.value?.theme === edited.theme) look.revertDesign();
  }

  return { refusesOutOfRange, save, leave, open, reset };
}
