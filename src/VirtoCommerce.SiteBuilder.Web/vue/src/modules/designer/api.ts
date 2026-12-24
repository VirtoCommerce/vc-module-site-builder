import type { DesignerSaveResult } from "../../api_client/virtocommerce.sitebuilder";
import type { Item, PageDocument, SectionGroup } from "./types";
import { fromDocument, toDocument, withPlaceIds } from "./document";
import { isTemplateKey } from "./templates";
import { byCodeUnit, isRecord } from "./json";
import { customSectionPath, isCustomSectionPart, type CustomSectionType } from "./customSections";
import { groupPath, historyStatusUrl, historyUrl, parseHistoryPage, parseHistoryStatus, restoreUrl, versionUrl, type HistoryStatus } from "./history";
import {
  CatalogPendingError,
  designerDiscardBody,
  designerDiscardUrl,
  designerSaveBody,
  designerSaveUrl,
  type DesignerDiscardPage,
  type DesignerSaveFile,
  type DesignerSavePage,
} from "./designerSave";
import { storefrontPage } from "./preview";
import { parseSaveConflict, SaveConflictError } from "./saveConflict";
import { storeMenusUrl } from "./storeMenus";
import { previewCodeBody, previewCodeUrl, previewUserIds, previewUsers, readPreviewCode, type PreviewUser } from "./previewUsers";
import { parseThemeStatus, publishThemeUrl, type ThemeStatus } from "./themePublication";
import {
  parseThemeDesign,
  parseThemeDesignBuild,
  parseThemeDesignList,
  themeDesignUrl,
  themeQuery,
  type ThemeDesign,
  type ThemeDesignBuild,
  type ThemeDesignList,
} from "./themeDesign";
import { checkBody, checkPaletteUrl, generateBody, generatePaletteUrl, parseCheck, parseGenerated, type GeneratedPalettes, type PaletteCheck } from "./paletteContrast";
import type { PaletteTokens } from "./previewMessages";
import type { ThemeLook } from "./themeLook";
import { deleteTemplateUrl, parseDeletion, parseReferences, type TemplateDeletion, type TemplateReference } from "./templateDelete";

// The generated client types the content endpoints as void, so these calls are written by hand.

export async function call(url: string, init: RequestInit = {}) {
  const res = await fetch(url, init);
  if (!res.ok) throw new ApiError(res.status, await res.text().catch(() => ""));
  return res;
}

export class ApiError extends Error {
  constructor(
    readonly status: number,
    readonly body: string,
  ) {
    super(`${status} ${body}`);
  }
}

async function find(url: string): Promise<Response | undefined> {
  try {
    return await call(url);
  } catch (e) {
    if (e instanceof ApiError && e.status === 404) return undefined;
    throw e;
  }
}

const jsonOf = async (res: Response): Promise<unknown> => {
  const text = await res.text();
  return text.trim() ? JSON.parse(text) : undefined;
};

const groupUrl = (groupId: string) => `/api/site-builder-pages/grouped/${encodeURIComponent(groupId)}`;

/** A page that cannot be read throws: an unknown page is not an empty one. */
export async function loadPage(groupId: string): Promise<{ doc: PageDocument; eTag?: string }> {
  const res = await call(`${groupUrl(groupId)}/content?includeVersion=true`);
  const body = (await res.json()) as { content?: string; eTag?: string };
  return { doc: toDocument(body.content ?? ""), eTag: body.eTag ?? res.headers.get("etag") ?? undefined };
}

export async function savePage(groupId: string, doc: PageDocument, eTag: string): Promise<string | undefined> {
  const res = await call(`${groupUrl(groupId)}/content?includeVersion=true`, {
    method: "POST",
    headers: { "Content-Type": "application/json", "If-Match": eTag },
    body: JSON.stringify(fromDocument(doc), null, 2),
  });
  const body = (await res.json().catch(() => ({}))) as { eTag?: string };
  return body.eTag ?? res.headers.get("etag") ?? undefined;
}

export interface PublishStatus {
  published?: boolean;
  hasChanges?: boolean;
  /** git flow: a pull request is open and will merge on its own. */
  pending?: boolean;
  /** git flow: a pull request is open but needs Publish again to merge. */
  awaitingMerge?: boolean;
  flow?: "git" | "blob";
  production?: { published?: boolean; behind?: boolean; pending?: boolean; awaitingMerge?: boolean } | null;
  /** git flow: the live page is not where the production branch puts it, after a merge done on GitHub. */
  liveBehind?: boolean;
}

export async function publishStatus(groupId: string): Promise<PublishStatus> {
  return ((await (await call(`/api/site-builder-pages/grouped/publish-status/${encodeURIComponent(groupId)}`)).json()) ?? {
    published: true,
    hasChanges: false,
  }) as PublishStatus;
}

export async function setPublished(groupId: string, publish: boolean, unpublishConflicting = false) {
  const query = `publish=${publish}${unpublishConflicting ? "&unpublishConflicting=true" : ""}`;
  await call(`/api/site-builder-pages/grouped/publishing/${encodeURIComponent(groupId)}?${query}`, { method: "POST" });
}

export interface SharedComponent {
  id: string;
  name?: string;
  usageCount?: number;
}

export async function searchSharedComponents(storeId: string, keyword?: string): Promise<SharedComponent[]> {
  const res = await call("/api/site-builder-shared-components/search", {
    method: "POST",
    headers: { "Content-Type": "application/json" },
    body: JSON.stringify({ storeId, keyword: keyword?.trim() || undefined, skip: 0, take: 20 }),
  });
  return ((await res.json()) as { results?: SharedComponent[] }).results ?? [];
}

export async function createSharedComponent(storeId: string, name: string, content: PageDocument): Promise<SharedComponent> {
  const res = await call("/api/site-builder-shared-components", {
    method: "POST",
    headers: { "Content-Type": "application/json" },
    body: JSON.stringify({ storeId, name: name.trim(), content }),
  });
  return (await res.json()) as SharedComponent;
}

export async function sharedComponent(id: string): Promise<SharedComponent> {
  return (await (await call(`/api/site-builder-shared-components/${encodeURIComponent(id)}`)).json()) as SharedComponent;
}

export async function sharedComponentContent(id: string): Promise<PageDocument> {
  return toDocument(await (await call(`/api/site-builder-shared-components/${encodeURIComponent(id)}/content`)).text());
}

export async function saveSharedComponentContent(id: string, doc: PageDocument) {
  await call(`/api/site-builder-shared-components/${encodeURIComponent(id)}/content`, {
    method: "PUT",
    headers: { "Content-Type": "application/json" },
    body: JSON.stringify(fromDocument(doc)),
  });
}

interface Store {
  defaultLanguage?: string;
  defaultCurrency?: string;
  languages?: unknown;
  settings?: { name?: string; value?: unknown }[];
  dynamicProperties?: { name?: string; values?: { value?: unknown }[] }[];
}

const storeReads = new Map<string, Promise<Store>>();

// Only reads under way are shared, so a designer opened later sees the store as it is then.
function loadStore(storeId: string): Promise<Store> {
  let read = storeReads.get(storeId);
  if (!read) {
    read = call(`/api/stores/${encodeURIComponent(storeId)}`)
      .then((res) => res.json() as Promise<Store>)
      .finally(() => storeReads.delete(storeId));
    storeReads.set(storeId, read);
  }
  return read;
}

export async function loadStorefront(storeId: string) {
  const [store, storefront] = (await Promise.all([
    // the store adds only the catalog context and the languages, so a user who may not read it still gets the preview
    loadStore(storeId).catch((): Store => ({})),
    call(`/api/site-builder/designer/storefront?${new URLSearchParams({ storeId })}`).then((res) => res.json()),
  ])) as [Store, { url?: string; previewPath: string; assetsBaseUrl?: string }];
  return {
    url: storefront.url || undefined,
    previewPath: storefront.previewPath,
    assetsBaseUrl: storefront.assetsBaseUrl || undefined,
    catalog: { storeId, cultureName: store.defaultLanguage || "en-US", currencyCode: store.defaultCurrency || "USD" } as CatalogContext,
    languages: Array.isArray(store.languages) ? store.languages.filter((x): x is string => typeof x === "string") : [],
  };
}

export async function loadPreviewUsers(storeId: string): Promise<PreviewUser[]> {
  const ids = previewUserIds(await loadStore(storeId));
  if (!ids.length) return [];
  const found = await call("/api/platform/security/users/search", {
    method: "POST",
    headers: { "Content-Type": "application/json" },
    body: JSON.stringify({ objectIds: ids, take: ids.length }),
  })
    .then(async (res) => ((await res.json()) as { results?: { id?: string; userName?: string; email?: string }[] }).results ?? [])
    .catch(() => []);
  return previewUsers(ids, found);
}

/** A one-time code the preview exchanges at the storefront's own token endpoint, so the storefront accepts the token's issuer. */
export async function previewCode(storeId: string, userId: string): Promise<string> {
  const res = await call(previewCodeUrl, { method: "POST", headers: { "Content-Type": "application/json" }, body: previewCodeBody(storeId, userId) });
  const code = readPreviewCode(await res.json());
  if (!code) throw new ApiError(res.status, "The preview code endpoint gave no code");
  return code;
}

export interface FilePage {
  storeId: string;
  theme: string;
  path: string;
  type: string;
}

const fileArgs = (page: FilePage, extra: Record<string, string> = {}) =>
  new URLSearchParams({ storeId: page.storeId, path: page.path, type: page.type, ...extra }).toString();

export async function storeTheme(storeId: string): Promise<string> {
  const store = await loadStore(storeId);
  const value = store.dynamicProperties?.find((x) => x.name === "DefaultThemeName")?.values?.[0]?.value;
  return (typeof value === "string" && value) || "default";
}

const catalogUrl = (query: Record<string, string>) => `/api/site-builder/catalog?${new URLSearchParams(query)}`;

export async function hasCatalog(storeId: string, hash: string): Promise<boolean> {
  return !!(await find(catalogUrl({ storeId, hash })));
}

/** The store's current catalog, the one uploaded last, as the server stores it; undefined when the store has none. */
export async function currentCatalog(storeId: string): Promise<unknown> {
  const res = await find(catalogUrl({ storeId }));
  return res && jsonOf(res);
}

/** The server names the catalog by the SHA-256 of this exact text. */
export async function uploadCatalog(storeId: string, catalog: string) {
  await call(catalogUrl({ storeId }), { method: "PUT", headers: { "Content-Type": "application/json" }, body: catalog });
}

export async function generatePalette(storeId: string, tokens: PaletteTokens, primary: string, secondary?: string | null): Promise<GeneratedPalettes> {
  const res = await call(generatePaletteUrl(storeId), {
    method: "POST",
    headers: { "Content-Type": "application/json" },
    body: JSON.stringify(generateBody(tokens, primary, secondary)),
  });
  return parseGenerated(await res.json());
}

export async function checkPalette(storeId: string, tokens: PaletteTokens, look: ThemeLook): Promise<PaletteCheck> {
  const res = await call(checkPaletteUrl(storeId), {
    method: "POST",
    headers: { "Content-Type": "application/json" },
    body: JSON.stringify(checkBody(tokens, look)),
  });
  return parseCheck(await res.json());
}

export interface ThemeFile {
  content: unknown;
  /** A file the theme lacks has one too. */
  eTag: string;
}

export async function loadThemeFile(storeId: string, path: string): Promise<ThemeFile> {
  const res = await call(`/api/site-builder/designer/theme-file?${new URLSearchParams({ storeId, path })}`);
  const body = ((await jsonOf(res)) ?? {}) as { content?: string | null; eTag?: string };
  return { content: body.content?.trim() ? JSON.parse(body.content) : undefined, eTag: body.eTag ?? "" };
}

async function findLiveThemeFile(storeId: string, path: string): Promise<unknown> {
  const res = await find(`/api/site-builder/template?${new URLSearchParams({ storeId, type: "themes", path })}`);
  return res && jsonOf(res);
}

export class TemplateInUseError extends Error {
  constructor(readonly references: TemplateReference[]) {
    super("The template is in use");
  }
}

export async function deleteTemplate(storeId: string, key: string, eTag: string): Promise<TemplateDeletion> {
  const res = await fetch(deleteTemplateUrl(storeId, key, eTag), { method: "DELETE" });
  if (res.status === 409) {
    const body = await res.json().catch(() => undefined);
    const references = parseReferences(body);
    if (references.length) throw new TemplateInUseError(references);
  }
  if (!res.ok) throw new ApiError(res.status, await res.text().catch(() => ""));
  return parseDeletion(await res.json().catch(() => undefined), key);
}

export async function themeStatus(storeId: string): Promise<ThemeStatus> {
  return parseThemeStatus(await (await call(`/api/site-builder/theme/status?${new URLSearchParams({ storeId })}`)).json());
}

/** The theme's designs: the built-in and the own ones, what the store shows and how many own designs it keeps. */
export async function listThemeDesigns(storeId: string): Promise<ThemeDesignList> {
  return parseThemeDesignList(await jsonOf(await call(themeDesignUrl("designs", storeId))));
}

/** An own design's sources by its slug; without one, the design the store shows, or the only one. */
export async function loadThemeDesign(storeId: string, theme?: string): Promise<ThemeDesign> {
  return parseThemeDesign(await jsonOf(await call(themeDesignUrl("sources", storeId, themeQuery(theme)))));
}

/** The CSS last built of an own design, its draft over the live one; undefined when it has none. */
export async function loadThemeDesignCss(storeId: string, theme: string): Promise<string | undefined> {
  return (await find(themeDesignUrl("design/css", storeId, themeQuery(theme))))?.text();
}

/** The server checks the CSS and that it was built from the sources it stores before it keeps it as the design's draft. */
export async function saveThemeDesignCss(
  storeId: string,
  built: { css: string; sourcesHash: string; builtWith: string },
  theme?: string,
): Promise<ThemeDesignBuild | undefined> {
  const res = await call(themeDesignUrl("css", storeId), {
    method: "PUT",
    headers: { "Content-Type": "application/json" },
    body: JSON.stringify({ ...themeQuery(theme), css: built.css, sourcesHash: built.sourcesHash, builtWith: built.builtWith }),
  });
  return parseThemeDesignBuild(await jsonOf(res));
}

async function writeThemeDesign(url: string, method: string, body?: unknown): Promise<ThemeDesign> {
  const res = await call(url, {
    method,
    ...(body === undefined ? {} : { headers: { "Content-Type": "application/json" }, body: JSON.stringify(body) }),
  });
  return parseThemeDesign(await jsonOf(res));
}

/** Chooses the design the store shows, as a draft: a built-in design of the catalog's storefront, or the own design by its name. */
export const saveThemeDesignChoice = (storeId: string, name: string, catalogHash?: string) =>
  writeThemeDesign(themeDesignUrl("design/choice", storeId), "PUT", { name, catalogHash });

/** Creates an own design from the storefront's example of a built-in one, named after the title; it chooses it, unless `keepChoice`. */
export const createThemeDesign = (storeId: string, base: string, title: string, catalogHash?: string, keepChoice = false) =>
  writeThemeDesign(themeDesignUrl("design", storeId), "POST", { base, title, catalogHash, ...(keepChoice ? { keepChoice } : {}) });

/** Copies an own design under a new slug made from the title; the choice stays, and the copy's CSS is to be built. */
export const copyThemeDesign = (storeId: string, copyOf: string, title?: string) =>
  writeThemeDesign(themeDesignUrl("design", storeId), "POST", { copyOf, ...(title ? { title } : {}) });

/** Renames an own design: its title only, as its slug scopes its CSS. */
export const renameThemeDesign = (storeId: string, theme: string, title: string) =>
  writeThemeDesign(themeDesignUrl("design", storeId), "PATCH", { theme, title });

/** Deletes an own design as a draft; the next theme publication makes it final. Without a slug, the one the store shows, or the only one. */
export const deleteThemeDesign = (storeId: string, baseHash: string, theme?: string) =>
  writeThemeDesign(themeDesignUrl("design", storeId, { baseHash, ...themeQuery(theme) }), "DELETE");

/** Brings back an own design deleted since the last theme publication; without a slug, the chosen one deleted, or the only one deleted. */
export const restoreThemeDesign = (storeId: string, theme?: string) => writeThemeDesign(themeDesignUrl("design/restore", storeId, themeQuery(theme)), "POST");

/** Replaces an own design's sources with the folder, as a draft; 412 when they changed since `baseHash`. */
export const saveThemeDesignSources = (storeId: string, theme: string, files: Record<string, string>, baseHash: string) =>
  writeThemeDesign(themeDesignUrl("sources", storeId, themeQuery(theme)), "PUT", { theme, files, baseHash });

/** Takes an own design back to how it was published, but its name, as a draft; 412 when its sources changed since `baseHash`. */
export const resetThemeDesignLook = (storeId: string, theme: string, baseHash: string) =>
  writeThemeDesign(themeDesignUrl("design/reset", storeId, { baseHash, ...themeQuery(theme) }), "POST");

/** 412 when the theme's drafts are not `expectedVersions` any more. */
export async function publishTheme(storeId: string, catalogHash?: string, expectedVersions?: Record<string, string>): Promise<number> {
  const body = expectedVersions && { headers: { "Content-Type": "application/json" }, body: JSON.stringify({ expectedVersions }) };
  const res = await call(publishThemeUrl(storeId, catalogHash), { method: "POST", ...body });
  return ((await res.json()) as { publication: number }).publication;
}

export async function loadSectionGroup(storeId: string, theme: string, group: SectionGroup): Promise<{ items?: Item[]; eTag: string }> {
  const file = await loadThemeFile(storeId, groupPath(theme, group));
  const content = file.content as { content?: unknown } | undefined;
  if (content === undefined) return { eTag: file.eTag };
  return { items: Array.isArray(content?.content) ? withPlaceIds(content.content as Item[]) : [], eTag: file.eTag };
}

export const sectionGroupFiles = (
  theme: string,
  groups: Partial<Record<SectionGroup, Item[]>>,
  eTags: Readonly<Record<string, string>>,
): DesignerSaveFile[] =>
  Object.entries(groups).map(([group, content]) => {
    const path = groupPath(theme, group as SectionGroup);
    return { path, eTag: eTags[path] ?? "", content: { type: group, name: group === "header" ? "Header" : "Footer", content } };
  });

/** A 412 that tells what was saved meanwhile throws a {@link SaveConflictError}. */
export async function saveDesigner(
  storeId: string,
  save: { page?: DesignerSavePage; themeFiles: DesignerSaveFile[]; merge?: boolean },
  catalogHash?: string,
): Promise<DesignerSaveResult> {
  if (save.themeFiles.length && !catalogHash) throw new CatalogPendingError();
  let res: Response;
  try {
    res = await call(designerSaveUrl(storeId, catalogHash), {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify(designerSaveBody(save)),
    });
  } catch (e) {
    const conflict = e instanceof ApiError && e.status === 412 ? parseSaveConflict(e.body) : undefined;
    throw conflict ? new SaveConflictError(conflict) : e;
  }
  return ((await res.json().catch(() => ({}))) ?? {}) as DesignerSaveResult;
}

/** A theme file never published is deleted with its draft, its only copy. */
export async function discardDesigner(storeId: string, discard: { page?: DesignerDiscardPage; themeFiles: string[] }) {
  await call(designerDiscardUrl(storeId), {
    method: "POST",
    headers: { "Content-Type": "application/json" },
    body: JSON.stringify(designerDiscardBody(discard)),
  });
}

export async function storeMenus(storeId: string): Promise<unknown[]> {
  const text = await (await call(storeMenusUrl(storeId))).text();
  const lists: unknown = text.trim() ? JSON.parse(text) : [];
  return Array.isArray(lists) ? lists : [];
}

async function themeList(storeId: string, theme: string, list: "templates" | "custom-sections"): Promise<unknown[]> {
  const res = await find(`/api/site-builder/theme/${list}?${new URLSearchParams({ storeId, theme })}`);
  const items: unknown = res ? await res.json() : [];
  return Array.isArray(items) ? items : [];
}

const sortedKeys = <T extends string>(keys: (T | undefined)[]): T[] => [...new Set(keys.filter((x): x is T => !!x))].sort(byCodeUnit);

export const templateKeys = async (storeId: string, theme: string) =>
  sortedKeys((await themeList(storeId, theme, "templates")).map((x) => (isRecord(x) && typeof x.key === "string" && isTemplateKey(x.key) ? x.key : undefined)));

export const customSectionTypes = async (storeId: string, theme: string) =>
  sortedKeys((await themeList(storeId, theme, "custom-sections")).map((x) => (typeof x === "string" && isCustomSectionPart(x) ? x : undefined)));

const customSectionOf = (content: unknown) => (isRecord(content) ? (content as unknown as CustomSectionType) : undefined);

export async function findCustomSection(storeId: string, theme: string, type: string): Promise<CustomSectionType | undefined> {
  return customSectionOf((await loadThemeFile(storeId, customSectionPath(theme, type))).content);
}

export async function findLiveCustomSection(storeId: string, theme: string, type: string): Promise<CustomSectionType | undefined> {
  return customSectionOf(await findLiveThemeFile(storeId, customSectionPath(theme, type)));
}

export async function gitFlowOf(storeId: string, theme: string): Promise<{ on: boolean }> {
  const res = await fetch(`/api/site-builder/settings?${new URLSearchParams({ storeId, theme })}`, );
  if (!res.ok) return { on: false };
  const settings = (await res.json().catch(() => ({}))) as { history?: unknown };
  return { on: !!settings.history };
}

export async function loadFilePage(page: FilePage): Promise<PageDocument> {
  return (await findFilePage(page)) ?? toDocument({ settings: { type: "settings" }, content: [] });
}

export async function findFilePage(page: FilePage): Promise<PageDocument | undefined> {
  const res = await find(`/api/site-builder/template?${fileArgs(page, { theme: page.theme, draft: "true" })}`);
  return res && toDocument(await res.text());
}

export async function findTemplate(page: FilePage): Promise<{ doc?: PageDocument; eTag: string }> {
  const file = await loadThemeFile(page.storeId, page.path);
  return { doc: file.content === undefined ? undefined : toDocument(file.content), eTag: file.eTag };
}

export async function findLiveTemplate(storeId: string, path: string): Promise<PageDocument | undefined> {
  const content = await findLiveThemeFile(storeId, path);
  return content === undefined ? undefined : toDocument(content);
}

/** git validates the envelope, whose settings item must have a type. */
export const filePageContent = (doc: PageDocument) =>
  fromDocument(doc.version === 1 ? doc : { ...doc, settings: { ...doc.settings, type: doc.settings.type || "settings" } });

export async function filePublishStatus(page: FilePage): Promise<PublishStatus> {
  return ((await (await call(`/api/site-builder/git/publish-status?${fileArgs(page)}`)).json()) ?? { published: true, hasChanges: false }) as PublishStatus;
}

/** Goes through the builder, which checks the publish permission for every store. */
export async function setFilePublished(page: FilePage, publish: boolean, rebase = false) {
  await call(`/api/site-builder/git/${publish ? "publish" : "unpublish"}?${fileArgs(page, rebase ? { rebase: "true" } : {})}`, { method: "POST" });
}

export async function promoteFilePage(page: FilePage) {
  await call(`/api/site-builder/git/promote?${fileArgs(page)}`, { method: "POST" });
}

export interface PageVersion {
  sha: string;
  shortSha?: string;
  date?: string;
  message?: string;
  author?: { name?: string; email?: string; login?: string };
  vcUser?: string;
  branches?: string[];
  published?: boolean;
  mine?: boolean;
  bulk?: boolean;
}

export interface PageHistory {
  versions: PageVersion[];
  truncated?: boolean;
  endCursor?: string;
  otherDraftCount?: number;
}

export async function fileHistory(page: FilePage, after?: string): Promise<PageHistory> {
  const res = await call(`/api/site-builder/git/history?${fileArgs(page, after ? { after } : {})}`);
  return ((await res.json()) ?? { versions: [] }) as PageHistory;
}

export async function historyStatus(storeId: string): Promise<HistoryStatus> {
  return parseHistoryStatus(((await (await call(historyStatusUrl(storeId))).json()) as { status?: unknown })?.status);
}

export async function contentHistory(storeId: string, items: string[], cursor?: string) {
  return parseHistoryPage(await (await call(historyUrl(storeId, items, cursor))).json());
}

export async function contentVersion(storeId: string, versionId: string, item: string): Promise<unknown> {
  const res = await find(versionUrl(storeId, versionId, item));
  return res && JSON.parse(await res.text());
}

export async function restoreContentVersion(storeId: string, versionId: string, items: string[]) {
  await call(restoreUrl(storeId, versionId, items), { method: "POST" });
}

export async function restoreFileVersion(page: FilePage, sha: string) {
  await call(`/api/site-builder/git/restore-version?${fileArgs(page, { sha })}`, { method: "POST" });
}

export function filePreviewUrl(page: FilePage, git: boolean, storefront?: { url?: string; previewPath: string }, draft = false, sha?: string) {
  if (git) return `/api/site-builder/git/preview?${fileArgs(page, sha ? { ref: sha } : {})}`;
  const url = storefront && storefrontPage(storefront.url, storefront.previewPath);
  if (!url) return undefined;
  // Must match the content module's document id.
  const path = page.path.replace(/\\/g, "/").replace(/^\/+/, "");
  const raw = `${page.storeId}::${page.type || "pages"}::${path}${draft && !path.endsWith("-draft") ? "-draft" : ""}`;
  const id = btoa(Array.from(new TextEncoder().encode(raw), (byte) => String.fromCharCode(byte)).join("")).replace(/=/g, "-");
  url.searchParams.set("pageId", id);
  return url.toString();
}

export const previewPageLinkUrl = "/api/site-builder/preview-auth/page-link";

/** The storefront's preview page shows a draft only for a page id the server signed, so the page's own id is swapped for one. */
export async function signPreviewUrl(storeId: string, href: string): Promise<string> {
  const url = new URL(href);
  const pageId = url.searchParams.get("pageId");
  if (!pageId) return href;
  const res = await call(previewPageLinkUrl, { method: "POST", headers: { "Content-Type": "application/json" }, body: JSON.stringify({ storeId, pageId }) });
  const body = (await jsonOf(res)) as { pageId?: string };
  if (!body?.pageId) throw new ApiError(res.status, "The server gave no preview link.");
  url.searchParams.set("pageId", body.pageId);
  return url.toString();
}

export const previewThemeLinkUrl = "/api/site-builder/preview-auth/theme-link";

/** Outside the designer the storefront shows the published look, so the link carries the saved one: of `theme`, else of the store's draft choice. */
export async function signThemePreviewUrl(storeId: string, href: string, theme: string | undefined, colorScheme: "light" | "dark"): Promise<string> {
  const res = await call(previewThemeLinkUrl, { method: "POST", headers: { "Content-Type": "application/json" }, body: JSON.stringify({ storeId, theme }) });
  const body = (await jsonOf(res)) as { link?: string };
  if (!body?.link) throw new ApiError(res.status, "The server gave no preview link.");
  const url = new URL(href);
  url.searchParams.set("themePreview", body.link);
  url.searchParams.set("colorScheme", colorScheme);
  return url.toString();
}

export interface CatalogContext {
  storeId: string;
  cultureName: string;
  currencyCode: string;
}

export interface NamedEntity {
  id: string;
  name: string;
}

async function graphql<T>(query: string, variables: Record<string, unknown>): Promise<T> {
  const res = await call("/graphql", { method: "POST", headers: { "Content-Type": "application/json" }, body: JSON.stringify({ query, variables }) });
  const body = (await res.json()) as { data?: T; errors?: unknown[] };
  if (!body.data) throw new ApiError(res.status, JSON.stringify(body.errors ?? []));
  return body.data;
}

export async function searchProducts(ctx: CatalogContext, keyword?: string, ids?: string[]): Promise<NamedEntity[]> {
  const data = await graphql<{ products: { items: NamedEntity[] } }>(
    `query ($storeId: String!, $cultureName: String, $currencyCode: String!, $query: String, $ids: [String]) {
      products(storeId: $storeId, cultureName: $cultureName, currencyCode: $currencyCode, query: $query, productIds: $ids, first: 20) { items { id name } }
    }`,
    { ...ctx, query: keyword?.trim() || undefined, ids: ids?.length ? ids : undefined },
  );
  return data.products.items;
}

export async function searchCategories(ctx: CatalogContext, keyword?: string, ids?: string[]): Promise<NamedEntity[]> {
  const data = await graphql<{ categories: { items: NamedEntity[] } }>(
    `query ($storeId: String!, $cultureName: String, $query: String, $ids: [String], $first: Int) {
      categories(storeId: $storeId, cultureName: $cultureName, query: $query, categoryIds: $ids, first: $first) { items { id name } }
    }`,
    // Every category asked for by id comes back, however many; a search lists its first page.
    { storeId: ctx.storeId, cultureName: ctx.cultureName, query: keyword?.trim() || undefined, ids: ids?.length ? ids : undefined, first: ids?.length || 20 },
  );
  return data.categories.items;
}

export async function childCategories(ctx: CatalogContext, parentId?: string): Promise<(NamedEntity & { hasChildren: boolean })[]> {
  const data = await graphql<{ childCategories: { childCategories?: (NamedEntity & { childCategories?: unknown[] })[] } }>(
    `query ($storeId: String!, $cultureName: String, $categoryId: String) {
      childCategories(storeId: $storeId, cultureName: $cultureName, categoryId: $categoryId, maxLevel: 2) { childCategories { id name childCategories { id } } }
    }`,
    { storeId: ctx.storeId, cultureName: ctx.cultureName, categoryId: parentId },
  );
  return (data.childCategories.childCategories ?? []).map((x) => ({ id: x.id, name: x.name, hasChildren: !!x.childCategories?.length }));
}

export interface ProductFacts extends NamedEntity {
  productType?: string;
  categories: NamedEntity[];
  properties: { name: string; label?: string; value: unknown }[];
}

export async function productFacts(ctx: CatalogContext, id: string): Promise<ProductFacts | undefined> {
  const data = await graphql<{
    product?: {
      id: string;
      name: string;
      productType?: string;
      outlines?: { items?: (NamedEntity & { seoObjectType?: string })[] }[];
      properties?: { name: string; label?: string; value: unknown; propertyType?: string }[];
    };
  }>(
    `query ($storeId: String!, $cultureName: String, $currencyCode: String!, $id: String!) {
      product(id: $id, storeId: $storeId, cultureName: $cultureName, currencyCode: $currencyCode) {
        id name productType outlines { items { id name seoObjectType } } properties { name label value propertyType }
      }
    }`,
    { ...ctx, id },
  );
  const product = data.product;
  if (!product) return undefined;
  const categories = new Map<string, NamedEntity>();
  // Each path starts with its catalog and ends with the product itself, so the categories are between.
  for (const outline of product.outlines ?? [])
    for (const item of outline.items ?? []) if (item.seoObjectType === "Category") categories.set(item.id, { id: item.id, name: item.name });
  const properties = (product.properties ?? []).filter((x) => x.propertyType !== "VARIATION" && x.value != null && x.value !== "");
  return { id: product.id, name: product.name, productType: product.productType, categories: [...categories.values()], properties };
}

/** Active pages only: a draft has no storefront address to preview a template at. */
export async function searchPages(storeId: string, keyword?: string): Promise<{ name: string; permalink: string }[]> {
  const res = await call("/api/site-builder-pages/search", {
    method: "POST",
    headers: { "Content-Type": "application/json" },
    body: JSON.stringify({ storeId, keyword: keyword?.trim() || undefined, lifecycle: "active", skip: 0, take: 20 }),
  });
  const results = ((await res.json()) as { results?: { name?: string; permalink?: string }[] }).results ?? [];
  return results.filter((x) => x.permalink).map((x) => ({ name: x.name || x.permalink!, permalink: `/${x.permalink!.replace(/^\/+/, "")}` }));
}
