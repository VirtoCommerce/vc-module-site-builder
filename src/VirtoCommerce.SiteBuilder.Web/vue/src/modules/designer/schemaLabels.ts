import { isRecord } from "./json";
import { hasLanguage, isTranslations, resolveTranslations } from "./translatable";
import { SCHEMA_KINDS, type Schemas } from "./types";

const TEXT_KEYS = new Set(["name", "label", "info", "placeholder", "title", "tab"]);

/** Data, not texts: a row of a default, a preview or a value may hold its own label or title per language. */
const DATA_KEYS = new Set(["default", "preview", "request", "requests", "value"]);

/** The storefront writes its schemas in English, which the designer's own texts fall back to as well. */
const FALLBACK_LANGUAGE = "en";

/**
 * The catalog with each text given per language in `language`, else in English, else in `defaultLanguage`. A name of any
 * other shape is left out, so that the designer shows the type rather than an object.
 */
export function localizedSchemas<T extends Partial<Schemas>>(catalog: T, language: string, defaultLanguage: string): T {
  const localizedTexts = (value: unknown): unknown => {
    if (Array.isArray(value)) return value.map(localizedTexts);
    if (!isRecord(value)) return value;
    return Object.fromEntries(
      Object.entries(value).map(([key, item]) => {
        if (DATA_KEYS.has(key)) return [key, item];
        if (TEXT_KEYS.has(key) && isTranslations(item)) return [key, resolveTranslations(item, hasLanguage(item, language) ? language : FALLBACK_LANGUAGE, defaultLanguage)];
        return [key, localizedTexts(item)];
      }),
    );
  };

  const localizedSchema = (schema: unknown): unknown => {
    if (!isRecord(schema)) return schema;
    const texts = localizedTexts(schema) as Record<string, unknown>;
    const name = schema.name;
    return name === undefined || typeof name === "string" || isTranslations(name) ? texts : { ...texts, name: undefined };
  };

  const localized: Record<string, unknown> = { ...catalog };
  for (const kind of [...SCHEMA_KINDS, "templates"] as const) {
    const schemas = catalog[kind];
    if (isRecord(schemas)) localized[kind] = Object.fromEntries(Object.entries(schemas).map(([key, schema]) => [key, localizedSchema(schema)]));
  }
  return localized as T;
}
