import type { HistoryFile, ThemePart } from "./history";
import { isCustomSectionPart, type CustomSectionPart } from "./customSections";
import { refusedParts } from "./permissions";

// A theme part's draft is shared by every page and maybe saved by someone else, so the editor picks which ones go.

export type DiscardThemePart = ThemePart | CustomSectionPart;
export type DiscardPart = HistoryFile | CustomSectionPart;

export interface DiscardOption {
  part: DiscardPart;
  checked: boolean;
  allowed: boolean;
  /** the name the editor knows the part by: a custom section type's, as the section picker shows it, or an alternate template's */
  name?: string;
  /** never published: its draft is the only copy, so discarding it deletes the file (a custom section type: the type) */
  removes: boolean;
}

export function discardOptions(input: {
  page: boolean;
  theme: DiscardThemePart[];
  template: boolean;
  hasAccess: (permission: string) => boolean;
  sectionName?: (type: CustomSectionPart) => string | undefined;
  pageName?: string;
  neverPublished?: DiscardPart[];
}): DiscardOption[] {
  const allowed = (part: DiscardPart) => !refusedParts([part], input.template, input.hasAccess).length;
  const removes = (part: DiscardPart) => !!input.neverPublished?.includes(part);
  const page: DiscardOption[] = input.page
    ? [{ part: "page", checked: allowed("page") && !removes("page"), allowed: allowed("page"), ...(input.pageName ? { name: input.pageName } : {}), removes: removes("page") }]
    : [];
  return [
    ...page,
    ...input.theme.map((part) =>
      isCustomSectionPart(part)
        ? { part, checked: false, allowed: allowed(part), name: input.sectionName?.(part) || part, removes: removes(part) }
        : { part, checked: false, allowed: allowed(part), removes: removes(part) },
    ),
  ];
}

const picked = (options: DiscardOption[], ticked: DiscardPart[]) => options.filter((x) => x.allowed && ticked.includes(x.part));

export function discardChoice(options: DiscardOption[], ticked: DiscardPart[]): { page: boolean; theme: DiscardThemePart[] } {
  const parts = picked(options, ticked).map((x) => x.part);
  return { page: parts.includes("page"), theme: parts.filter((x): x is DiscardThemePart => x !== "page") };
}

export const removedParts = (options: DiscardOption[], ticked: DiscardPart[]): DiscardOption[] => picked(options, ticked).filter((x) => x.removes);
