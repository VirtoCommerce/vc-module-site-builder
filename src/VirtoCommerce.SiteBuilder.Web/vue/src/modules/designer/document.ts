import type { Item, PageDocument } from "./types";
import { clone } from "./json";

export function toDocument(raw: unknown): PageDocument {
  if (typeof raw === "string") return toDocument(raw.trim() ? JSON.parse(raw) : {});
  if (Array.isArray(raw)) {
    const [settings, ...content] = raw as Item[];
    return toDocument({ version: 1, settings: settings ?? { type: "settings" }, content });
  }
  if (raw && typeof raw === "object" && "pageContent" in raw) return toDocument((raw as { pageContent: unknown }).pageContent);
  const doc = (raw ?? {}) as Partial<PageDocument>;
  return { ...doc, settings: doc.settings ?? ({} as Item), content: Array.isArray(doc.content) ? withPlaceIds(doc.content) : [] };
}

const hasId = (item: Item) => typeof item.id === "string" && !!item.id.trim();
const idPart = (type: unknown) => (typeof type === "string" ? type.replace(/[^a-zA-Z0-9]/g, "") : "") || "item";

/**
 * Sections and the blocks directly in them stored without an id are named by their place, as the server names them
 * (SiteBuilderPageItems.AssignMissingIds): a merge of what was saved meanwhile then matches them on every side.
 */
export function withPlaceIds(content: Item[]): Item[] {
  const used = new Set(content.flatMap((x) => [x, ...(x.blocks ?? [])]).filter(hasId).map((x) => x.id));
  const unique = (id: string) => {
    let candidate = id;
    let n = 2;
    while (used.has(candidate)) candidate = `${id}-${n++}`;
    used.add(candidate);
    return candidate;
  };
  const named = (item: Item, place: string): Item => ({ ...item, id: hasId(item) ? item.id : unique(place) });
  return content.map((x, i) => {
    const section = named(x, `${idPart(x.type)}${i + 1}`);
    return section.blocks ? { ...section, blocks: section.blocks.map((block, j) => named(block, `${section.id}-${idPart(block.type)}${j + 1}`)) } : section;
  });
}

export function fromDocument(doc: PageDocument): unknown {
  if (doc.version === 1) return [doc.settings, ...doc.content];
  return doc;
}

export function isComponentRef(item: Item): item is Item & { componentRef: string } {
  const keys = Object.keys(item);
  return (
    item.type === "componentRef" &&
    keys.length === 3 &&
    keys.every((k) => k === "id" || k === "type" || k === "componentRef") &&
    typeof item.componentRef === "string" &&
    !!item.componentRef.trim() &&
    !!item.id.trim()
  );
}

export interface SharedBoundary {
  placementId: string;
  componentRef: string;
  startIndex: number;
  count: number;
  label?: string;
}

const hex = (text: string) => [...text].map((c) => c.charCodeAt(0).toString(16)).join("");

export function resolveRefs(
  doc: PageDocument,
  components: Map<string, { content: Item[]; label?: string } | null>,
): { template: PageDocument; sharedComponentBoundaries: SharedBoundary[]; missingSharedComponentIds: string[] } {
  const content: Item[] = [];
  const boundaries: SharedBoundary[] = [];
  const missing = new Set<string>();
  for (const item of doc.content) {
    if (!isComponentRef(item)) {
      content.push(item);
      continue;
    }
    const component = components.get(item.componentRef);
    if (!component) {
      missing.add(item.componentRef);
      continue;
    }
    const prefix = `lc${hex(item.id)}`;
    const sections = component.content.map((section, i) => ({
      ...clone(section),
      id: `${prefix}s${i}`,
      ...(section.blocks ? { blocks: section.blocks.map((block, j) => ({ ...clone(block), id: `${prefix}s${i}b${j}` })) } : {}),
    }));
    if (sections.length) {
      boundaries.push({ placementId: item.id, componentRef: item.componentRef, startIndex: content.length, count: sections.length, label: component.label });
    }
    content.push(...sections);
  }
  return { template: { ...doc, content }, sharedComponentBoundaries: boundaries, missingSharedComponentIds: [...missing] };
}
