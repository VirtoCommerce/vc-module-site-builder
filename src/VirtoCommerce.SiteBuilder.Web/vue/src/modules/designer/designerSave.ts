import type { DesignerDiscardRequest, DesignerSaveRequest } from "../../api_client/virtocommerce.sitebuilder";
import type { ThemePart } from "./history";

/** `base` is the content the edit started from: with it, a save refused for a version saved meanwhile tells what each side changed, and a merge is possible. */
export interface MergeArgs {
  base?: unknown;
  resolutions?: Record<string, MergeSide>;
}

export type MergeSide = "mine" | "theirs";

export type DesignerSavePage = ({ groupId: string; eTag: string; content: unknown } | { path: string; type: string; content: unknown }) & MergeArgs;

export interface DesignerSaveFile extends MergeArgs {
  path: string;
  eTag: string;
  content: unknown;
}

export interface PendingThemeFile {
  part: ThemePart;
  file: DesignerSaveFile;
  saved: (eTag?: string) => void;
}

export class CatalogPendingError extends Error {
  constructor() {
    super("Theme files are saved with the catalog of the storefront previewed, which has not loaded yet.");
  }
}

/** The server checks theme files against the catalog named here. */
export function designerSaveUrl(storeId: string, catalogHash?: string) {
  const query = new URLSearchParams({ storeId });
  if (catalogHash) query.set("catalogHash", catalogHash);
  return `/api/site-builder/designer/save?${query}`;
}

// Sent as text because the server saves the bytes as they are and the history identifies the published version by them.
const text = (content: unknown) => JSON.stringify(content, null, 2);

const mergeArgs = ({ base, resolutions }: MergeArgs) => ({
  ...(base !== undefined ? { baseContent: text(base) } : {}),
  ...(resolutions && Object.keys(resolutions).length ? { resolutions } : {}),
});

function pageBody({ base, resolutions, ...page }: DesignerSavePage) {
  return { ...page, content: text(page.content), ...mergeArgs({ base, resolutions }) };
}

/** `merge` merges what was saved meanwhile, by each part's base content and the sides its resolutions pick. */
export function designerSaveBody(save: { page?: DesignerSavePage; themeFiles: DesignerSaveFile[]; merge?: boolean }): DesignerSaveRequest {
  return {
    page: save.page && pageBody(save.page),
    themeFiles: save.themeFiles.map((x) => ({ path: x.path, eTag: x.eTag, content: text(x.content), ...mergeArgs(x) })),
    ...(save.merge ? { merge: true } : {}),
  };
}

export type DesignerDiscardPage = { groupId: string } | { path: string; type: string };

export const designerDiscardUrl = (storeId: string) => `/api/site-builder/designer/discard?${new URLSearchParams({ storeId })}`;

export function designerDiscardBody(discard: { page?: DesignerDiscardPage; themeFiles: string[] }): DesignerDiscardRequest {
  return { ...(discard.page ? { page: discard.page } : {}), themeFiles: [...new Set(discard.themeFiles)] };
}
