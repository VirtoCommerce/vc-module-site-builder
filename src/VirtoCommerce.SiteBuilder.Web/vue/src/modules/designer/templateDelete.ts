import { isRecord } from "./json";
import { isTemplateKey } from "./templates";
import { hasThemeDraft, isNewThemeDraft, type ThemeStatus } from "./themePublication";

// Deleting an alternate template: the server puts a deletion marker in the template's draft, which the theme's next publication puts
// live and a Discard takes back. A rule or a page that names the template keeps it.

export interface TemplateReference {
  kind: "rule" | "page";
  /** the rule's id, or the page's */
  id: string;
  /** the rule's page type, or the page's name */
  name?: string;
  /** a rule's number in its list, from 1 */
  position?: number;
  permalink?: string;
  cultureName?: string;
  /** a page whose published version names the template, not only its draft */
  published?: boolean;
}

export interface TemplateDeletion {
  key: string;
  path: string;
  /** a template never published has no draft left to bring back */
  published: boolean;
}

/** Only an alternate template: the storefront has product, category and page whatever the theme holds. */
export const isDeletableTemplate = (key: string) => isTemplateKey(key) && key.includes(".");

/** A template never published has no copy left to bring back; one with a draft loses its unpublished changes. */
export function deleteConfirmation(status: ThemeStatus | undefined, theme: string, path: string) {
  if (isNewThemeDraft(status, theme, path)) return "SITE_BUILDER.DESIGNER.TEMPLATES.CONFIRM_DELETE_NEW";
  if (hasThemeDraft(status, theme, path)) return "SITE_BUILDER.DESIGNER.TEMPLATES.CONFIRM_DELETE_CHANGES";
  return "SITE_BUILDER.DESIGNER.TEMPLATES.CONFIRM_DELETE";
}

export function deleteTemplateUrl(storeId: string, key: string, eTag?: string) {
  const query = new URLSearchParams({ storeId, key });
  if (eTag) query.set("eTag", eTag);
  return `/api/site-builder/theme/template?${query}`;
}

const text = (value: unknown) => (typeof value === "string" && value ? value : undefined);

/** The references of a 409 answer, those that can be read. */
export function parseReferences(body: unknown): TemplateReference[] {
  const list = isRecord(body) && Array.isArray(body.references) ? body.references : [];
  return list.flatMap((x): TemplateReference[] => {
    if (!isRecord(x) || (x.kind !== "rule" && x.kind !== "page") || !text(x.id)) return [];
    return [
      {
        kind: x.kind,
        id: x.id as string,
        name: text(x.name),
        position: typeof x.position === "number" ? x.position : undefined,
        permalink: text(x.permalink),
        cultureName: text(x.cultureName),
        published: x.published === true,
      },
    ];
  });
}

export function parseDeletion(body: unknown, key: string): TemplateDeletion {
  const value = isRecord(body) ? body : {};
  return { key, path: text(value.path) ?? "", published: value.published !== false };
}

/** The references a notification lists; the rest are counted in one more line. */
export const LISTED_REFERENCES = 10;

/** The rules first, then the pages: at most `max` lines, and one more that counts the others. */
export function describeReferences(
  references: TemplateReference[],
  t: (key: string, values?: Record<string, unknown>) => string,
  max = LISTED_REFERENCES,
): string[] {
  const rules = references.filter((x) => x.kind === "rule");
  const pages = references.filter((x) => x.kind === "page");
  const lines = [
    ...rules.map((x) => t("SITE_BUILDER.DESIGNER.TEMPLATES.DELETE_REF_RULE", { number: x.position ?? x.id })),
    ...pages.map((x) =>
      t(x.published ? "SITE_BUILDER.DESIGNER.TEMPLATES.DELETE_REF_PAGE" : "SITE_BUILDER.DESIGNER.TEMPLATES.DELETE_REF_PAGE_DRAFT", {
        name: x.name ?? x.id,
        permalink: [x.permalink, x.cultureName].filter(Boolean).join(", "),
      }),
    ),
  ];
  return lines.length > max ? [...lines.slice(0, max), t("SITE_BUILDER.DESIGNER.TEMPLATES.DELETE_REF_MORE", { count: lines.length - max })] : lines;
}
