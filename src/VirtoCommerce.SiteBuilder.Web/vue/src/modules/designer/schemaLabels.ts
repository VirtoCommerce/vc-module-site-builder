import { isRecord } from "./json";
import { isTranslations, resolveTranslations } from "./translatable";

/** The catalog's kinds of schema whose texts the designer shows. */
const SCHEMA_KINDS = ["sections", "blocks", "shared", "objects", "templates", "settingsSchema"] as const;

/** A schema's name, a field's label, hint, placeholder, title and tab, an option's label. */
const TEXT_KEYS = new Set(["name", "label", "info", "placeholder", "title", "tab"]);

/** Values, not texts to show: a field's default, a block's preview content, a search's request. */
const DATA_KEYS = new Set(["default", "preview", "request", "value"]);

/**
 * A schema's texts, its name or a field's label, may each be a text per language, as the storefront's built-in sections
 * and the theme's custom types name theirs. The designer shows the one for its own language, else the store's default
 * language's, else the first, which for the storefront's own is English. A name of another shape is left out.
 */
export function localizedSchemas<T extends object>(catalog: T, language: string, defaultLanguage: string): T {
  const localizedTexts = (value: unknown): unknown => {
    if (Array.isArray(value)) return value.map(localizedTexts);
    if (!isRecord(value)) return value;
    return Object.fromEntries(
      Object.entries(value).map(([key, item]) => {
        if (DATA_KEYS.has(key)) return [key, item];
        if (TEXT_KEYS.has(key) && isTranslations(item)) return [key, resolveTranslations(item, language, defaultLanguage)];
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

  const localized = { ...catalog } as Record<string, unknown>;
  for (const kind of SCHEMA_KINDS) {
    const schemas = localized[kind];
    if (Array.isArray(schemas)) localized[kind] = schemas.map(localizedSchema);
    else if (isRecord(schemas)) localized[kind] = Object.fromEntries(Object.entries(schemas).map(([key, schema]) => [key, localizedSchema(schema)]));
  }
  return localized as T;
}
