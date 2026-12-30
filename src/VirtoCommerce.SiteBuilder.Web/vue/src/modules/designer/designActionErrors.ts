import { notification } from "@vc-shell/framework";
import type { ThemeDesignState } from "./useThemeDesign";

type Translate = (key: string) => string;

/** The server's reasons for refusing a change of the designs, or that it failed when it gave none. */
export const actionErrorLines = (errors: readonly string[], t: Translate): readonly string[] =>
  errors.length ? errors : [t("SITE_BUILDER.DESIGNER.THEME.DESIGN.ACTION_FAILED")];

/** Says why the last change of the designs was refused, where the list of designs, which says it as well, may not be in sight. */
export function notifyActionErrors({ actionErrors }: Pick<ThemeDesignState, "actionErrors">, t: Translate) {
  if (actionErrors.value) notification.error(actionErrorLines(actionErrors.value, t).join(" "));
}
