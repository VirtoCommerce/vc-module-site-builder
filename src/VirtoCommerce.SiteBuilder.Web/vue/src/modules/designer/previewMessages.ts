import { SCHEMA_KINDS, type Field, type Item, type PageDocument, type Schemas, type SectionGroup, type Selection } from "./types";
import type { SharedBoundary } from "./document";
import { isRecord, isText, isTextList } from "./json";
import { rulesOf, type TemplateRules } from "./rules";
import { PAGE_TYPES, type PageType } from "./templates";
import type { Brand, Palette } from "./themeLook";
import type { CustomSectionType } from "./customSections";
import { readStyleTokens, type StyleTokens, type ThemeStyles } from "./themeStyles";

export const PREVIEW_PROTOCOL = 2;

export type Capability = "templates" | "layouts" | "groups" | "inline-edit" | "color-scheme" | "inspector" | "design-scene";

export interface ConditionDescriptor {
  name: string;
  pageTypes: string[];
  label?: string;
  value: Field;
}

export interface PaletteTokens {
  light: string[];
  dark: string[];
}

export type Catalog = Schemas & { hash: string; paletteTokens: PaletteTokens; [key: string]: unknown };

/** A storefront whose catalog describes its theme builds a design's CSS from its sources; an older one does not. */
export const buildsThemes = (catalog: Catalog | undefined) => isRecord(catalog?.theme);

/** The version of the storefront that builds a design, which a publication requires its CSS to be built with. */
export function catalogFrontendVersion(catalog: Catalog | undefined): string | undefined {
  const theme = catalog?.theme;
  return isRecord(theme) && isText(theme.frontendVersion) ? theme.frontendVersion : undefined;
}

export interface ThemeSourcesMessage {
  type: "themeSources";
  theme: string;
  /** The design's folder by path, as "designs/sb-acme/index.scss". */
  files: Record<string, string>;
}

export interface ThemeViolation {
  file: string;
  line: number;
  rule: string;
  message: string;
}

/** The CSS the preview built from a design's sources, and applied to itself. */
export interface ThemeBuilt {
  theme: string;
  /** Empty when the sources did not compile. */
  css: string;
  sourcesHash: string;
  builtWith: string;
  violations: ThemeViolation[];
  /** Style rules of the storefront's own designs that the CSS breaks: shown, never a reason not to save it. */
  hints: ThemeViolation[];
  error?: string;
}

/** What every design's small scene is made of, as the storefront renders and styles itself. */
export interface SceneKit {
  /** The storefront's version, as a build's `builtWith`. */
  builtWith: string;
  /** The scene's markup, rendered by the storefront's own components. */
  html: string;
  /** The storefront's style sheets but its theme's and its designs'. */
  css: string;
  /** The addresses of its style sheets the CSS does not hold, as those of other origins, which the preview cannot read: the scene links them. */
  cssHrefs: string[];
  /** Each built-in design's CSS by its name. */
  designs: Record<string, string>;
  /** The style sheets of a built-in design's fonts, by its name, which its CSS does not hold: the scene links them. */
  designFonts: Record<string, string[]>;
}

/** A color preset the storefront bundles, which the Theme tab starts the colors from. */
export interface StorefrontPreset {
  name: string;
  light: Record<string, string>;
  /** Without it, the preset has no dark theme. */
  dark?: Record<string, string>;
}

export interface StorefrontPresets {
  presets: StorefrontPreset[];
  /** The preset the store's palette goes over. */
  active?: string;
}

/** A design's colors, fonts and basic styles as CSS, as the storefront writes them. */
export interface SceneLook {
  id: string;
  css: string;
  /** The style sheets of its fonts, which a storefront may give apart from the CSS. */
  fonts: string[];
}

/** Asks for a design's look as CSS: its palette over the storefront's active preset, the dark one, and its styles. */
export interface SceneLookMessage {
  type: "sceneLook";
  id: string;
  preset: Record<string, string>;
  /** Without it, the design has no dark scheme. */
  darkPreset?: Record<string, string>;
  styles?: ThemeStyles;
  /** An own design's fonts, from its design.json, for the CSS to hold; a storefront that does not know the field leaves them out of it. */
  fonts?: string[];
}

export interface Handshake {
  /** The name the server stores the previewed catalog under, which saves and publications send; unset until `ensureCatalog` has it. */
  hash?: string;
  capabilities: string[];
  conditions: ConditionDescriptor[];
  builtInTemplates: string[];
  paletteTokens: PaletteTokens;
  /** Empty for a storefront without theme styles. */
  styleTokens: StyleTokens;
}

export interface Loaded extends Handshake {
  /** The storefront's own hash of its catalog. */
  hash: string;
  catalog: Catalog;
}

export type ColorScheme = "light" | "dark";

export const COLOR_SCHEMES: readonly { id: ColorScheme; icon: string; label: string }[] = [
  { id: "light", icon: "lucide-sun", label: "SITE_BUILDER.DESIGNER.LIGHT" },
  { id: "dark", icon: "lucide-moon", label: "SITE_BUILDER.DESIGNER.DARK" },
];

export interface ThemeDraft {
  rules?: TemplateRules;
  templates?: Record<string, PageDocument>;
  header?: { content: Item[] };
  footer?: { content: Item[] };
  brand?: Brand;
  /** null: the theme has no palette, so the storefront's preset shows. */
  palette?: Palette | null;
  /** null: the theme sets no styles, so the design's own show. */
  styles?: ThemeStyles | null;
  customSections?: Record<string, CustomSectionType>;
  /** The asset library's base, which the storefront takes while its published snapshot has none. */
  assetsBaseUrl?: string;
  /**
   * The built-in design the drafts choose, as the published snapshot's `design`; null: the storefront's default. Either outranks the own design
   * built and the published one; left out, those show.
   */
  design?: { name: string; fonts: string[] } | null;
  /** The theme as of a version of the history: the storefront shows its published design, not the one built from the sources. */
  isVersion?: boolean;
}

export interface DraftMessage {
  type: "draft";
  theme: ThemeDraft;
}

export interface PageSubject {
  permalink: string;
  objectType: "Pages" | "ContentFile";
}

export interface RenderMessage {
  type: "render";
  document: PageDocument;
  templateKey?: string;
  url?: string;
  page?: PageSubject;
  cultureName: string;
  selection?: { sectionId: string; blockId?: string; scroll: boolean };
  model?: Item;
  sectionLabels?: Record<string, string>;
  sharedComponentBoundaries?: SharedBoundary[];
}

export type DesignerMessage =
  | { type: "connect"; protocol: typeof PREVIEW_PROTOCOL }
  | { type: "auth"; code: string; userId: string }
  | { type: "auth"; token: null; userId: null }
  | { type: "inspector"; enabled: boolean }
  | { type: "colorScheme"; scheme: ColorScheme }
  | DraftMessage
  | RenderMessage
  | { type: "hover"; sectionId: string | null }
  | ThemeSourcesMessage
  | { type: "sceneKit" }
  | SceneLookMessage
  | { type: "presets" };

export interface TemplateChoice {
  template: string;
  ruleId: string | null;
}

export interface Resolved extends TemplateChoice {
  url: string;
  pageType: string;
  rules: TemplateChoice;
  overriddenByWhiteLabeling: string[];
}

/** null: no rule chose (the page type's default). undefined: a rule the designer does not have. */
export interface RulesPick extends TemplateChoice {
  url: string;
  pageType: string;
  rule: number | null | undefined;
}

export interface TextEdit {
  itemId: string;
  path: (string | number)[];
  value: string;
  cultureName?: string;
}

export type PreviewEvent =
  | { type: "loaded"; loaded: Loaded | "unsupported" }
  | { type: "select"; sectionId: string; blockId?: string }
  | { type: "hover"; sectionId: string | null }
  | ({ type: "edit" } & TextEdit)
  | { type: "resolved"; resolved: Resolved }
  | { type: "authRenew"; userId: string }
  | { type: "themeBuilt"; built: ThemeBuilt }
  | { type: "sceneKit"; kit: SceneKit }
  | { type: "sceneLook"; look: SceneLook }
  | { type: "presets"; presets: StorefrontPresets };

const isSchemas = (data: unknown): data is Schemas & Record<string, unknown> =>
  isRecord(data) && SCHEMA_KINDS.every((kind) => isRecord(data[kind])) && (data.templates === undefined || isRecord(data.templates));

const isCondition = (value: unknown): value is ConditionDescriptor =>
  isRecord(value) && isText(value.name) && isTextList(value.pageTypes) && (value.label === undefined || typeof value.label === "string") && isRecord(value.value);

export function parseLoaded(data: unknown): Loaded | "unsupported" | undefined {
  if (!isRecord(data)) return undefined;
  if (data.protocol !== PREVIEW_PROTOCOL) return "unsupported";
  const { protocol: _protocol, capabilities, conditions, builtInTemplates, ...catalog } = data;
  const tokens = catalog.paletteTokens;
  if (
    !isSchemas(catalog) ||
    !isText(catalog.hash) ||
    !isRecord(tokens) ||
    !isTextList(tokens.light) ||
    !isTextList(tokens.dark) ||
    !isTextList(capabilities) ||
    !Array.isArray(conditions)
  )
    return undefined;
  // A condition the designer cannot read is left out, and the storefront stays usable.
  const known = conditions.filter(isCondition);
  if (known.length !== conditions.length) console.warn("[site-builder] Left out template rule conditions the preview announced in an unknown shape");
  return {
    catalog: catalog as Catalog,
    hash: catalog.hash,
    capabilities,
    conditions: known,
    builtInTemplates: isTextList(builtInTemplates) ? builtInTemplates : [],
    paletteTokens: { light: tokens.light, dark: tokens.dark },
    styleTokens: readStyleTokens(catalog.styleTokens),
  };
}

/** A catalog the server stored from an earlier `loaded`, with the storefront's hash of it; undefined for anything else. */
export function parseStoredCatalog(data: unknown): (Schemas & { hash?: string }) | undefined {
  return isSchemas(data) && (data.hash === undefined || isText(data.hash)) ? (data as Schemas & { hash?: string }) : undefined;
}

const templateChoice = (data: Record<string, unknown>): TemplateChoice | undefined =>
  isText(data.template) && (data.ruleId === null || isText(data.ruleId)) ? { template: data.template, ruleId: data.ruleId } : undefined;

function parseEdit(data: unknown): PreviewEvent | undefined {
  if (!isRecord(data) || !isText(data.itemId) || typeof data.value !== "string") return undefined;
  const path = data.path;
  if (!Array.isArray(path) || !path.length || !path.every((x) => typeof x === "string" || typeof x === "number")) return undefined;
  if (data.cultureName !== undefined && typeof data.cultureName !== "string") return undefined;
  return { type: "edit", itemId: data.itemId, path, value: data.value, ...(data.cultureName !== undefined ? { cultureName: data.cultureName } : {}) };
}

function parseResolved(data: unknown): PreviewEvent | undefined {
  if (!isRecord(data) || typeof data.url !== "string" || typeof data.pageType !== "string" || !isTextList(data.overriddenByWhiteLabeling)) return undefined;
  const rendered = templateChoice(data);
  const rules = isRecord(data.rules) ? templateChoice(data.rules) : undefined;
  return rendered && rules
    ? { type: "resolved", resolved: { url: data.url, pageType: data.pageType, ...rendered, rules, overriddenByWhiteLabeling: data.overriddenByWhiteLabeling } }
    : undefined;
}

const isViolation = (value: unknown): value is ThemeViolation =>
  isRecord(value) && typeof value.file === "string" && Number.isInteger(value.line) && typeof value.rule === "string" && typeof value.message === "string";

function parseThemeBuilt(data: unknown): PreviewEvent | undefined {
  if (!isRecord(data) || !isText(data.theme) || typeof data.css !== "string" || typeof data.sourcesHash !== "string" || typeof data.builtWith !== "string")
    return undefined;
  if (!Array.isArray(data.violations) || !data.violations.every(isViolation) || (data.error !== undefined && typeof data.error !== "string")) return undefined;
  const built: ThemeBuilt = {
    theme: data.theme,
    css: data.css,
    sourcesHash: data.sourcesHash,
    builtWith: data.builtWith,
    violations: data.violations.map(({ file, line, rule, message }) => ({ file, line, rule, message })),
    // a storefront before hints sends none; a hint it cannot read is left out, as it blocks nothing
    hints: (Array.isArray(data.hints) ? data.hints : []).filter(isViolation).map(({ file, line, rule, message }) => ({ file, line, rule, message })),
    ...(data.error ? { error: data.error } : {}),
  };
  return { type: "themeBuilt", built };
}

const isTextRecord = (value: unknown): value is Record<string, string> => isRecord(value) && Object.values(value).every((x) => typeof x === "string");

const isTextListRecord = (value: unknown): value is Record<string, string[]> => isRecord(value) && Object.values(value).every(isTextList);

function parseSceneKit(data: unknown): PreviewEvent | undefined {
  if (
    !isRecord(data) ||
    typeof data.builtWith !== "string" ||
    typeof data.html !== "string" ||
    typeof data.css !== "string" ||
    !isTextRecord(data.designs) ||
    (data.cssHrefs !== undefined && !isTextList(data.cssHrefs)) ||
    (data.designFonts !== undefined && !isTextListRecord(data.designFonts))
  )
    return undefined;
  const designFonts = Object.fromEntries(Object.entries(data.designFonts ?? {}).map(([name, hrefs]) => [name, [...hrefs]]));
  return {
    type: "sceneKit",
    kit: {
      builtWith: data.builtWith,
      html: data.html,
      css: data.css,
      cssHrefs: [...(data.cssHrefs ?? [])],
      designs: { ...data.designs },
      designFonts,
    },
  };
}

function parseSceneLook(data: unknown): PreviewEvent | undefined {
  if (!isRecord(data) || !isText(data.id) || typeof data.css !== "string" || (data.fonts !== undefined && !isTextList(data.fonts))) return undefined;
  return { type: "sceneLook", look: { id: data.id, css: data.css, fonts: data.fonts ?? [] } };
}

const isPreset = (value: unknown): value is StorefrontPreset =>
  isRecord(value) && isText(value.name) && isTextRecord(value.light) && (value.dark === undefined || isTextRecord(value.dark));

function parsePresets(data: unknown): PreviewEvent | undefined {
  if (!isRecord(data) || !Array.isArray(data.presets) || (data.active !== undefined && typeof data.active !== "string")) return undefined;
  // a preset the designer cannot read is left out
  const presets = data.presets.filter(isPreset).map(({ name, light, dark }) => ({ name, light: { ...light }, ...(dark ? { dark: { ...dark } } : {}) }));
  return { type: "presets", presets: { presets, ...(data.active ? { active: data.active } : {}) } };
}

function parseEvent(type: unknown, data: unknown): PreviewEvent | undefined {
  switch (type) {
    case "loaded": {
      const loaded = parseLoaded(data);
      return loaded && { type, loaded };
    }
    case "select":
      return isRecord(data) && isText(data.sectionId) && (data.blockId === undefined || isText(data.blockId))
        ? { type, sectionId: data.sectionId, ...(data.blockId ? { blockId: data.blockId } : {}) }
        : undefined;
    case "hover":
      return isRecord(data) && (data.sectionId === null || isText(data.sectionId)) ? { type, sectionId: data.sectionId } : undefined;
    case "edit":
      return parseEdit(data);
    case "resolved":
      return parseResolved(data);
    case "authRenew":
      return isRecord(data) && isText(data.userId) ? { type, userId: data.userId } : undefined;
    case "themeBuilt":
      return parseThemeBuilt(data);
    case "sceneKit":
      return parseSceneKit(data);
    case "sceneLook":
      return parseSceneLook(data);
    case "presets":
      return parsePresets(data);
    default:
      return undefined;
  }
}

export function parsePreviewMessage(message: unknown): PreviewEvent | undefined {
  if (!isRecord(message) || message.source !== "preview") return undefined;
  const event = parseEvent(message.type, message.data);
  if (!event) console.warn("[site-builder] Dropped a preview message that does not match the preview protocol", message.type);
  return event;
}

/** Only the path, query and hash are taken, so "//evil.example" or "https://evil.example" cannot change the host. */
export function storefrontPath(path: string): URL {
  const url = new URL(`/${path.replace(/^[/\\]+/, "")}`, "https://storefront.invalid");
  // dot segments the parser resolves can leave "//host" at the start
  url.pathname = url.pathname.replace(/^\/+/, "/");
  return url;
}

export function storefrontRoute(path: string): string | undefined {
  try {
    const url = storefrontPath(path);
    return url.pathname + url.search + url.hash;
  } catch {
    return undefined;
  }
}

export interface RenderInput {
  preview: { template: PageDocument; sharedComponentBoundaries: SharedBoundary[] };
  cultureName: string;
  templateKey?: string;
  url?: string;
  page?: PageSubject;
  selection?: Selection | null;
  scroll?: boolean;
  model?: Item;
  sectionLabels?: Record<string, string>;
}

function selectionOf(input: RenderInput): RenderMessage["selection"] {
  const sel = input.selection;
  if (!sel || sel.kind === "page") return undefined;
  const id = sel.kind === "block" ? sel.sectionId : sel.id;
  // A shared component's placement is not in the document, so its first section stands for it.
  const placement = input.preview.sharedComponentBoundaries.find((x) => x.placementId === id);
  const sectionId = placement ? input.preview.template.content[placement.startIndex]?.id : id;
  return sectionId ? { sectionId, ...(sel.kind === "block" ? { blockId: sel.id } : {}), scroll: !!input.scroll } : undefined;
}

export function renderMessage(input: RenderInput): RenderMessage {
  const { template, sharedComponentBoundaries } = input.preview;
  const url = input.url === undefined ? undefined : storefrontRoute(input.url);
  const selection = selectionOf(input);
  return {
    type: "render",
    document: { settings: template.settings ?? ({} as Item), content: template.content },
    ...(input.templateKey ? { templateKey: input.templateKey } : {}),
    ...(url ? { url } : {}),
    ...(input.page ? { page: input.page } : {}),
    cultureName: input.cultureName,
    ...(selection ? { selection } : {}),
    ...(input.model ? { model: input.model } : {}),
    ...(input.sectionLabels ? { sectionLabels: input.sectionLabels } : {}),
    ...(sharedComponentBoundaries.length ? { sharedComponentBoundaries } : {}),
  };
}

export interface DraftInput {
  rules?: TemplateRules;
  groups?: Partial<Record<SectionGroup, Item[]>>;
  templates?: Record<string, PageDocument>;
  look?: { brand?: Brand; palette?: Palette | null; styles?: ThemeStyles | null };
  customSections?: Record<string, CustomSectionType>;
  assetsBaseUrl?: string;
  /** The built-in design the drafts choose, by its name; null: the storefront's default. */
  design?: string | null;
  capabilities: string[];
}

export function draftMessage(input: DraftInput): DraftMessage {
  const groups = input.capabilities.includes("groups") ? input.groups : undefined;
  const templates = input.capabilities.includes("templates") ? input.templates : undefined;
  return {
    type: "draft",
    theme: {
      ...(input.rules ? { rules: input.rules } : {}),
      ...(templates ? { templates } : {}),
      ...(groups?.header ? { header: { content: groups.header } } : {}),
      ...(groups?.footer ? { footer: { content: groups.footer } } : {}),
      ...(input.look?.brand ? { brand: input.look.brand } : {}),
      ...(input.look?.palette !== undefined ? { palette: input.look.palette } : {}),
      ...(input.look?.styles !== undefined ? { styles: input.look.styles } : {}),
      ...(input.customSections ? { customSections: input.customSections } : {}),
      ...(input.assetsBaseUrl ? { assetsBaseUrl: input.assetsBaseUrl } : {}),
      ...(input.design !== undefined ? { design: input.design === null ? null : { name: input.design, fonts: [] } } : {}),
    },
  };
}

export type AuthMessage = Extract<DesignerMessage, { type: "auth" }>;

export const ANONYMOUS: AuthMessage = { type: "auth", token: null, userId: null };

export const authMessage = (userId: string, code: string): AuthMessage => ({ type: "auth", code, userId });

/** Sent in this order after every `loaded`, because a reloaded frame has lost all of it. */
export function handshakeMessages(state: {
  auth?: AuthMessage;
  inspector: boolean;
  colorScheme: ColorScheme;
  draft: DraftMessage;
  render: RenderMessage;
}): DesignerMessage[] {
  return [state.auth ?? ANONYMOUS, { type: "inspector", enabled: state.inspector }, { type: "colorScheme", scheme: state.colorScheme }, state.draft, state.render];
}

export function selectionFrom(doc: PageDocument, event: { sectionId: string; blockId?: string }): Selection {
  const blockId = event.blockId;
  const section = blockId ? doc.content.find((x) => x.blocks?.some((b) => b.id === blockId)) : undefined;
  return section && blockId ? { kind: "block", sectionId: section.id, id: blockId } : { kind: "section", id: event.sectionId };
}

export function ruleIndex(rules: TemplateRules | undefined, pageType: string, ruleId: string | null): number | null | undefined {
  if (ruleId === null) return null;
  if (!rules || !(PAGE_TYPES as string[]).includes(pageType)) return undefined;
  const index = rulesOf(rules, pageType as PageType).findIndex((rule) => rule.id === ruleId);
  return index < 0 ? undefined : index;
}

export function rulesPick(resolved: Resolved, rules: TemplateRules | undefined): RulesPick {
  const { url, pageType } = resolved;
  const { template, ruleId } = resolved.rules;
  return { url, pageType, template, ruleId, rule: ruleIndex(rules, pageType, ruleId) };
}

export interface CatalogApi {
  has(storeId: string, hash: string): Promise<boolean>;
  upload(storeId: string, catalog: string): Promise<void>;
  /** The storefront's hash of the catalog the server holds as current, as far as the caller knows: another one replaces it. */
  current?: string;
}

/** Of each store, the storefront's hash of a catalog and the server's name for it. */
const knownCatalogs = new Map<string, Map<string, string>>();

export async function sha256(text: string): Promise<string> {
  const digest = new Uint8Array(await crypto.subtle.digest("SHA-256", new TextEncoder().encode(text)));
  return Array.from(digest, (x) => x.toString(16).padStart(2, "0")).join("");
}

/**
 * The server checks the theme against this catalog, under the SHA-256 of the text uploaded, which this answers. A catalog other than the
 * current one is uploaded even when the server has it, which makes it current. `settled` is false when an upload failed other than for want
 * of permission: the catalog is not current then, and the next `loaded` tries again.
 */
export async function ensureCatalog(storeId: string, catalog: Catalog, api: CatalogApi, known = knownCatalogs): Promise<{ hash: string; settled: boolean }> {
  const hashes = known.get(storeId) ?? new Map<string, string>();
  known.set(storeId, hashes);
  const replaces = api.current !== undefined && api.current !== catalog.hash;
  const knownHash = hashes.get(catalog.hash);
  if (knownHash && !replaces) return { hash: knownHash, settled: true };
  // the server reads a custom type from the theme, so one storefront uploads one text whatever types the preview's draft holds
  const text = JSON.stringify({ ...catalog, sections: Object.fromEntries(Object.entries(catalog.sections).filter(([, schema]) => !schema.custom)) });
  const hash = await sha256(text);
  try {
    if (replaces || !(await api.has(storeId, hash))) await api.upload(storeId, text);
    hashes.set(catalog.hash, hash);
  } catch (e) {
    // An editor without the update permission leaves the upload to one who has it.
    if ((e as { status?: unknown } | undefined)?.status !== 403) {
      console.warn("[site-builder] The storefront's schema catalog was not uploaded; it is tried again when the preview reloads", e);
      return { hash, settled: false };
    }
    hashes.set(catalog.hash, hash);
  }
  return { hash, settled: true };
}
