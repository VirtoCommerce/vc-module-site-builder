import { useI18n } from "vue-i18n";
import { notification, usePopup } from "@vc-shell/framework";
import { ApiError } from "./api";
import { themePublishChanges, type ThemePublishChanges, type ThemePublishLine } from "./themePublication";
import type { ThemeDesignList } from "./themeDesign";
import type { useDesigner } from "./useDesigner";
import type { ThemeDesignState } from "./useThemeDesign";

export interface ThemePublicationOptions {
  designer: Pick<ReturnType<typeof useDesigner>, "storeId" | "themeStatus" | "refreshThemeStatus" | "publishTheme">;
  design: ThemeDesignState;
  /** The user may read the theme's designs; without it they are published unnamed. */
  mayReadDesigns: boolean;
  /** The preview shows a version of the history, not the drafts. */
  versionShown: () => boolean;
  notifyFailure: (heading: string, e: unknown) => void;
}

/** Publishes the theme's drafts, those the owner confirmed. */
export function useThemePublication({ designer, design, mayReadDesigns, versionShown, notifyFailure }: ThemePublicationOptions) {
  const { t } = useI18n({ useScope: "global" });
  const { showConfirmation } = usePopup();

  function ownDesignChanges({ design: shown, changed, deleted }: ThemePublishChanges, list: ThemeDesignList | undefined): string[] {
    if (!list) {
      // which design the site will show, and which are deleted, is not known without the list
      return shown || changed.length || deleted.length ? [t("SITE_BUILDER.DESIGNER.PUBLISH_CONFIRM.DESIGNS_UNREAD")] : [];
    }
    const sentences: string[] = [];
    if (changed.length) sentences.push(t("SITE_BUILDER.DESIGNER.PUBLISH_CONFIRM.DESIGNS_CHANGED", { names: changed.join(", ") }));
    if (deleted.length) sentences.push(t("SITE_BUILDER.DESIGNER.PUBLISH_CONFIRM.DESIGNS_DELETED", { names: deleted.join(", ") }));
    return sentences;
  }

  // What goes live, by the theme's drafts, for the owner to confirm: the store's design is the whole store's, whichever is open.
  // `list` is unset for a user who may not read the designs.
  function confirmPublication(changedMeanwhile: boolean, list: ThemeDesignList | undefined) {
    const choice = list?.choice.draft;
    const own = (name: string) => {
      const stored = list?.designs.find((x) => x.name === name);
      return stored && { label: design.label(name), deleted: stored.deleted };
    };
    const changes = themePublishChanges(designer.themeStatus.value, { shown: choice ? design.label(choice) : undefined, own });
    const { parts } = changes;
    const line = ({ key, params }: ThemePublishLine) => t(key, params ?? {});
    const sentences = [t("SITE_BUILDER.DESIGNER.PUBLISH_CONFIRM.QUESTION")];
    if (changedMeanwhile) sentences.unshift(t("SITE_BUILDER.DESIGNER.PUBLISH_CONFIRM.CHANGED_MEANWHILE"));
    const designs = list && (design.designs.value.length || list.designs.length);
    // the design the site will show says a change of it as well
    if (designs && !versionShown()) {
      sentences.push(
        choice
          ? t("SITE_BUILDER.DESIGNER.PUBLISH_CONFIRM.SITE_SHOWS", { name: design.label(choice) })
          : t("SITE_BUILDER.DESIGNER.PUBLISH_CONFIRM.SITE_SHOWS_DEFAULT"),
      );
    } else if (changes.design && list) {
      sentences.push(line(changes.design));
    }
    sentences.push(...ownDesignChanges(changes, list));
    if (parts.length) sentences.push(t("SITE_BUILDER.DESIGNER.PUBLISH_CONFIRM.CHANGES", { parts: parts.map(line).join(", ") }));
    return showConfirmation(sentences.join(" "));
  }

  // without them the server would publish drafts other than those confirmed
  async function draftVersions() {
    if (!designer.themeStatus.value?.draftVersions) await designer.refreshThemeStatus();
    return designer.themeStatus.value?.draftVersions;
  }

  /** False when the drafts are no longer those confirmed, as when an agent saved one. */
  async function send(confirmed: NonNullable<Awaited<ReturnType<typeof draftVersions>>>): Promise<boolean> {
    try {
      const publication = await designer.publishTheme(confirmed);
      if (publication !== undefined) notification.success(t("SITE_BUILDER.DESIGNER.THEME_PUBLISHED", { publication }));
    } catch (e) {
      if (e instanceof ApiError && e.status === 412) return false;
      notifyFailure(t("SITE_BUILDER.DESIGNER.PUBLISH_THEME_FAILED"), e);
    }
    return true;
  }

  async function confirmAndSend(): Promise<boolean> {
    let changedMeanwhile = false;
    for (;;) {
      const confirmed = await draftVersions();
      if (!confirmed) {
        notification.error(t("SITE_BUILDER.DESIGNER.PUBLISH_THEME_FAILED"));
        return true;
      }
      // read after the versions, so that a change in between is refused by them
      const list = mayReadDesigns && designer.storeId.value ? await design.readList(designer.storeId.value) : undefined;
      if (mayReadDesigns && !list) {
        notification.error(t("SITE_BUILDER.DESIGNER.PUBLISH_THEME_DESIGNS_UNREAD"));
        return true;
      }
      if (!(await confirmPublication(changedMeanwhile, list))) return false;
      if (await send(confirmed)) return true;
      // the user is asked about the drafts as they are now, the status being read again
      changedMeanwhile = true;
      if (!designer.themeStatus.value?.drafts.length) {
        notification.error(t("SITE_BUILDER.DESIGNER.PUBLISH_CONFIRM.CHANGED_MEANWHILE"));
        return true;
      }
    }
  }

  let running = false;
  /** False when nothing was sent: the owner did not confirm it, or a publication asked for before is not over. */
  async function publishTheme(): Promise<boolean> {
    if (running) return false;
    running = true;
    try {
      return await confirmAndSend();
    } finally {
      running = false;
    }
  }

  return { publishTheme };
}
