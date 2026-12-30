# Theme snapshot

The storefront gets the published theme of a store in one anonymous GraphQL request: the snapshot. It holds the
template rules, every template, the header and footer groups, the brand, the palette, the styles, the theme's custom
section types and the address of the store's asset library, with texts in one language.
The storefront does not read theme files from `/cms-content`.

Until the store's theme is first published, a read answers from the theme's live files without publishing them: the
request may be anonymous, so it writes nothing. The answer carries publication `0`; when the live files fail the shape check,
the read fails with the validation errors, kept as long as a snapshot is cached or until a publication succeeds.

## Theme files

A theme is a folder in the Content module's `themes` storage of the store. The active theme is the one named by the
store's `DefaultThemeName` property, `default` when it is empty. Paths below are relative to the theme folder. The files
below are kept in a folder of the same name in the `sitebuilder` storage (`SiteBuilder/{storeId}/` unless
`Content:PathMappings:sitebuilder` says otherwise), so that a deploy of the theme package does not take them; the API
names them by their path with the theme folder all the same. `config/settings_data.json` ships with the package too:
Site Builder keeps the copy it took from the theme folder, and a later package's settings reach it only through a
publication.

| File | What it holds |
|---|---|
| `templates/{key}.json` | a template document, one per template key |
| `config/template_rules.json` | the template rules |
| `sections/header-group.json`, `sections/footer-group.json` | the header and footer groups |
| `custom-sections/{type}.json` | a [custom section](custom-sections.md) type, one per type |
| `config/brand.json` | the logos and the favicon |
| `config/palette.json`, `config/palette.dark.json` | the light and the dark palette |
| `config/styles.json` | the fonts, the style tokens and the shadow; see [Styles](#styles) |
| `config/settings_data.json` | the theme settings; see [Theme settings](#theme-settings) |
| `snapshots/{publication}/{cultureName}.json` | a published snapshot in one language, never changed after it is written |
| `snapshots/{publication}/publication.json` | the publication's record, `{ "defaultLanguage": "en-US" }`: the store default language it was written with |
| `snapshots/current.json` | the pointer to the current publication: `{ "publication": 12 }` |
| `catalogs/{hash}.json`, `catalogs/current.json` | the storefront schema catalogs, by hash, and the latest one's hash |
| `design/{name}/meta.json` | an own [design](#design) of the theme by its name: `{ title, base, created, deleted }`, the name the owner gave it, the built-in design it started from, when it was made (ISO 8601, UTC), and `deleted: true` once it is deleted |
| `design/{name}/sources.json` | the design's sources, all in one file: `{ "files": { "{path}": "{content}" } }`, each by its path in the design's folder |
| `design/{name}/build.json` | the CSS the designer's preview built from the sources, and what it was built from and with: `{ css, sourcesHash, cssHash, builtWith }` |
| `design/published/{hash}.json` | a published design's CSS, `{ css }`, named by the SHA-256 of the CSS, never changed after it is written |
| `design/choice.json` | the design the store shows, `{ "name": "soft" }`: a built-in design of the storefront, or one of the theme's own by its name; see [Choosing a design](#choosing-a-design) |

Every file except the snapshots, the catalogs and the published CSS has a draft next to it, `{file}-draft`. Only a
publication writes `snapshots/` and `design/published/`, and only a catalog upload writes `catalogs/`: a save or a
restore naming one of them is refused with 400. The rest of `design/` is written through the
[design endpoints](#design) only, so a save, a discard or a restore naming a file of it is refused with 400 too.
The design is kept in JSON files, as the rest of the theme is, so the platform's file extensions whitelist needs no
extension of its own for it ([Install](../admin/setup.md#install)). A save of the sources writes one file and a save of
the CSS one; a design file that does not read as JSON reads as missing, so the designer saves or builds it again.
The status and a publication read no file the table does not list, so a save, a discard or a restore naming one is
refused with 400 as well.
The designer and the agents write drafts only:
the builder's save refuses a live write of a theme file (`draft=false`) with 400.
The designer saves the page and the theme files it changed in one request, all or nothing
([Save](history-api.md#save)).
When `config/brand.json` does not exist yet, the designer and a publication take the brand from the current settings
of `config/settings_data.json`: `logo_image`, `logo_inverted_image` and `favicon_image`.

A deleted template's draft holds the deletion marker `{"$deleted":true}` in place of a document. Only an alternate
template, such as `templates/product.with-video.json`, is deleted this way: in `product`, `category` or `page` the
marker is content like any other, a document with no sections. The designer reads a deleted template as no file
(`designer/theme-file` answers no `content`), so a save over it writes the template again; a save of the marker itself
is refused, as a template is deleted with `DELETE api/site-builder/theme/template`. A publication removes the live file,
and is refused while a template rule or a database page names the template, unless the storefront has the template
built in (`product.b2c`), as they then get the storefront's own; a Discard of the draft brings the template back. A
template never published has no live file and goes with its draft at once.

### Theme settings

The storefront built for Site Builder never reads the store theme's `config/settings_data.json`: it reads its
bundled `config/settings_data.json` only, and takes the brand and the palette from `config/brand.json` and
`config/palette*.json` through the snapshot. The designer therefore does not edit `config/settings_data.json`: it
neither saves nor restores it. A draft of it saved over the API is listed in the designer's Discard all with the
other theme files, and a publication takes it live. A publication reads it only for the brand of a theme without
`config/brand.json`.

## Publishing

Saves and publications of a store's theme run one at a time, under a distributed lock per store, so a save never lands
inside a publication and two publications never take the same number. A publication puts all the theme's drafts live
at once:

1. The server reads every theme file, the draft when there is one, else the live file.
2. It validates them against the section schema catalog the publication names (see
   [Section schema catalog](#section-schema-catalog)). A file that fails stops the publication; nothing is written.
3. For each store language it writes `snapshots/{n}/{cultureName}.json`, where `n` is one more than the highest
   publication of the theme; the translatable texts are resolved there
   ([Translatable fields](#translatable-fields)).
4. It writes the drafts over the live files, and removes the live file of each deleted template.
5. It writes the record, `snapshots/{n}/publication.json`.
6. It rewrites `snapshots/current.json` to `n`. This is the moment the storefront sees the new theme.
7. It deletes the drafts.

Steps 1–7 hold the lock. The publication is then recorded in the history, after the lock, as one version holding every
file it put live: the history lives on GitHub, and a slow answer from it must not hold up the store's theme saves.

The pointer is written after the snapshots, the live files and the record, so it never names a publication that is not
complete. A failure in steps 3–6 puts the live files written so far back as they were and fails the publication: the
previous publication stays current, every draft stays, and nothing is recorded in the history. Publishing again does
the whole publication, under the next number. A failure in step 7 does not fail the publication: it is recorded in the
history, and each draft left holds what its live file holds. `theme/status` lists those files as drafts until the next
publication, which puts the same content live again.

A draft and its live file hold the same content from step 4 on, so the version the designer reads for a theme file (the
draft, else the live file) does not change across a publication.

A pointer that exists but is not valid JSON (a write cut off on a file system) is read as the highest complete
publication: the highest one whose record is whole. When none is, the read answers from the live files, as before the
first publication.

To go back to an earlier theme, the editor restores its version from the history and publishes it. The header, the
footer and the rules are published this way only, not through the Content module's publishing endpoint. Publishing a
page does not publish the theme.

## Request

`index.html` sends the request with an inline script before the application JavaScript loads, so the snapshot is
usually there before the first render. The script is in `index.html` only when the storefront is built with the Page
Builder flag of its bundled `config/settings_data.json`; it is marked `data-cfasync="false"` so that Cloudflare Rocket
Loader does not defer it.

```js
fetch("/graphql", {
  method: "POST",
  headers: { "content-type": "application/json" },
  body: JSON.stringify({
    operationName: "ThemeSnapshot",
    query: THEME_SNAPSHOT_QUERY,
    variables: { domain, cultureName, permalink },
  }),
});
```

- `domain` is the value the storefront passes to `pageContext` as `domain`, in development too.
- `cultureName` is the language prefix of the URL when there is one, else the pinned locale (`localStorage`
  `pinnedLocale`), else it is left out.
- `permalink` is the path without its language prefix, its segments decoded and joined with `/` without empty ones
  (`/` for none), as the storefront's slug route looks it up. It is left out on the designer preview route.
- The request carries no token: the snapshot is the same for every visitor.

```graphql
query ThemeSnapshot($domain: String, $storeId: String, $cultureName: String, $permalink: String) {
  themeSnapshot(domain: $domain, storeId: $storeId, cultureName: $cultureName, permalink: $permalink) {
    storeId
    cultureName
    publication
    content
    menus {
      name
      items {
        title
        url
        priority
        childItems {
          title
          url
          priority
        }
      }
    }
    slug {
      objectType
      objectId
      page {
        source
        permalink
        settings
      }
    }
  }
}
```

Site Builder adds the field to the xAPI schema: `/graphql` reaches the platform on every storefront host.

| Argument | Meaning |
|---|---|
| `domain` | the store is found by domain, as for `pageContext` |
| `storeId` | the store by id; wins over `domain` |
| `cultureName` | the language asked for; optional |
| `permalink` | the page the visitor landed on; optional, see [Landing page](#landing-page) |

| Field | Meaning |
|---|---|
| `storeId` | the store the snapshot belongs to |
| `cultureName` | the language the texts are in |
| `publication` | the number of the publication |
| `content` | the snapshot JSON, [described below](#snapshot), as a string |
| `menus` | the link lists the header and footer name, with their links |
| `slug` | what is at `permalink`, see [Landing page](#landing-page); `null` without one |

The field is `null` for an unknown store. A storage failure is a GraphQL error; the
storefront then renders its built-in templates and asks again on the next navigation inside the site.

The application uses the response only when `storeId` is the store `pageContext` resolved; otherwise it requests the
snapshot again with that `storeId`. When `pageContext` gives another language (a signed-in contact with their own
language), it requests the snapshot once more with that language.

### Language

The server checks `cultureName` against the store's languages before it touches the cache:

1. a store language equal to it, ignoring case;
2. else a store language with the same language part (`de` and `de-de` give `de-DE`), the store default when it is
   one of them, else the first of them in the store's order;
3. else, and when `cultureName` is left out, the store default language.

A language the publication has no file for (added to the store after it) gets the file of the store default language;
a store default it has no file for (chosen after it), the file of the default language its record names. The response
names the language it served.

### Menus

Section settings of the type `menu` hold the name of a store link list. The snapshot lists those names in `menus`; for
each of them the response carries the list as the x-cms `menu` query returns it for the served language, under the
name the setting holds. The storefront matches a setting to `menus[].name` ignoring case. Menus are read on every
request and are not part of the cached snapshot, so a menu edited in Content shows without a new publication.

### Landing page

The storefront knows the layout of the page a visitor lands on before the page loads, as it knows its template: from
the snapshot request, which asks for the landing `permalink`. The server looks it up with the xAPI `slugInfo` query for
an anonymous visitor, in the store found and the language served, once it has read the snapshot. For a content
page it then reads the page once, as the storefront's queries do: `pageDocument` for `Pages`, `page` and its file for
`ContentFile`. Like `menus`, `slug` is read on every request and is not part of the cached snapshot.

```ts
interface ThemeSnapshotSlug {
  /** the slug's objectType: Pages, ContentFile, CatalogProduct, Category… */
  objectType: string;
  objectId: string;
  /** a content page (Pages, ContentFile) as it was read; null for other types and a page not read */
  page: {
    /** Pages: the document's source (site-builder, builder.io); null for a file page */
    source: string | null;
    permalink: string | null;
    /** a JSON object of the page's own settings named below; null when its content is not a JSON object with a settings object */
    settings: string | null;
  } | null;
}
```

`settings` holds only the settings that choose the page's template and layout: `layout`, `template` and the setting
names the snapshot's `page` rules give their `setting` condition, those the page has. The server reads the rules for
those names and never applies them. `slug` is `null` without `permalink`, with nothing at it (or a redirect), when the
store has no snapshot, and when the lookup fails; a failed lookup never fails the request.

The storefront chooses the layout from `slug` with its own template rules only when it describes the landing page: the
response asked for the permalink the landing route looks up, and the visitor's own `slugInfo` (in `pageContext`) names
the same `objectType` and `objectId`. A content page then gets its template and layout from `settings` as it does once
it loads; any other object type, and a `Pages` document of another source, gets `full`. Otherwise (no `slug`, a page
not read, no `settings`, a snapshot that arrived after the first render) the page sets its layout once it loads. A
store without a theme (`themeSnapshot` is `null`) gets `full` at once.

### Cache

The server caches the snapshot of each store and language, with its publication number, for an absolute time, the
setting `SiteBuilder:ThemeSnapshot:CacheAbsoluteExpiration`, instead of the platform's sliding expiration, under which
an entry that is read often never expires. It reads the pointer only when the entry is missing. Publishing resets the store's
entries on its own node at once and on the other nodes through Redis when it is configured; without Redis the other
nodes serve the previous theme until their entries expire.

A snapshot larger than the setting `SiteBuilder:ThemeSnapshot:SizeWarningThreshold` (gzip bytes) is published and
logged as a warning.

## Snapshot

```ts
interface ThemeSnapshot {
  /** the snapshot format; a storefront ignores a snapshot whose format it does not know */
  format: 1;
  publication: number;
  /** ISO 8601 */
  publishedDate: string;
  /** the theme folder it was built from */
  theme: string;
  /** the language of the texts */
  cultureName: string;
  /** the hash of the section schema catalog the publication was validated against; null for the snapshot of the live files (publication 0), which names no catalog */
  catalogHash: string | null;
  rules: TemplateRules;
  /** every template of the theme, by key */
  templates: Record<string, PageDocument>;
  header?: SectionGroup;
  footer?: SectionGroup;
  brand: Brand;
  palette?: Palette;
  /** left out when the theme sets none */
  styles?: ThemeStyles;
  /** the theme's published design, which outranks `palette` and `styles`; left out when the theme has none. See [Design](#design) */
  design?: ThemeDesign;
  /** the theme's custom section types, by type, their name and defaults in the snapshot's language; see [Custom sections](custom-sections.md) */
  customSections?: Record<string, CustomSectionType>;
  /**
   * the public address of the store's asset library, as the server reads it when it publishes; a custom section's image
   * starts with it, and the storefront shows no other. Left out when the library gives none
   */
  assetsBaseUrl?: string;
  /** the names held by `menu` settings of the header and footer */
  menus: string[];
}
```

### Documents and sections

```ts
interface PageDocument {
  settings: Item;
  content: Item[];
}

/** a section, or a block of a section */
interface Item {
  id: string;
  /** the schema type; never renamed once it is stored */
  type: string;
  hidden?: boolean;
  blocks?: Item[];
  /** the values of the settings the type's schema declares */
  [setting: string]: unknown;
}

interface SectionGroup {
  content: Item[];
}
```

The storefront renders only section types it registered, and the custom section types of the snapshot, and passes a
section only the settings its schema declares.
A snapshot never holds a shared component (`componentRef`): shared components are page content. A publication refuses a
theme file that places one; the snapshot of the live files leaves it out. The header group holds
`site-header` and the announcement bar, the footer group holds `site-footer`; neither has a logo setting of its own:
they show the brand's logos.

### Templates

A template key is the page type, optionally followed by a dot and a name: `product`, `product.b2c`,
`category.sale`, `page.landing`. Page types are `product`, `category` and `page`.

- `settings.layout` of a `page` template is `full` (the site header and footer), `minimal` (the logo only) or `blank`
  (nothing). A page may set its own `settings.layout`, which wins. Product, category, cart, checkout and account
  pages keep the layout of their route.
- A product template states how variations load: `variationsLayout` is `b2b` or `b2c` on its `product-info` section.
  The storefront's `product-info` schema declares its default, the value of the storefront's built-in product
  template, so a product template the designer starts states it.
- Every template holds its main section: `product-info`, `category-listing` or `page-content`. The designer does not
  let it be removed or hidden; a storefront that gets a template without it renders the main section after the other
  sections itself. The designer does not add a missing one on its own: it says so and offers to add it (or to show a
  hidden one).
- A main section the designer adds, to a template it starts or one that misses it, gets the defaults its schema
  declares, as any section added.

### Template rules

```ts
interface TemplateRules {
  /** the rules format */
  version: 2;
  /** the condition names the rules use, sorted; see below */
  conditions?: string[];
  product?: TemplateRule[];
  category?: TemplateRule[];
  page?: TemplateRule[];
}

interface TemplateRule {
  /** unique within the page type's list; stable: kept when the rule changes or moves */
  id: string;
  /** a template key of the same page type */
  template: string;
  /** condition name → value; every condition must hold; none means always */
  when?: Record<string, unknown>;
  disabled?: boolean;
}
```

Writers (the designer, the agents, a publication) always write `conditions`. Readers never depend on it: the
designer and the agents warn when a storefront does not know a condition the rules use, which they read from the rules
themselves, so a file without `conditions` is valid.

Rule ids are unique within a page type's list; writers never write two alike. A reader gives each rule it reads (one
whose `template` is a string and whose `when` is an object or absent) its id this way: a rule whose `id` is not a
string, is empty or is the id of an earlier rule of the list gets `{pageType}-{index}`, `index` being its position
among the rules read, from 0; when that id is taken too, `{pageType}-{index}-{n}` with the first `n` from 2 that is
free. The server's snapshot builder and the storefront read a list the same way, so `resolved.ruleId`
([preview protocol](preview-protocol.md#preview-to-designer)) names the same rule on both sides.

The storefront picks a page's template synchronously, from the snapshot in memory:

1. a content page's own `settings.template`, when it names a template of its page type;
2. else the first rule of the page type that is not disabled and whose every condition holds;
3. else the template keyed by the page type (`product`);
4. else its built-in template.

A rule naming a template that neither the snapshot nor the storefront's built-in templates (`product`, `product.b2c`,
`category`, `page`) have is skipped, so the default B2C rule keeps the built-in B2C template while the theme has none of
its own. A condition the storefront does not know never holds, so a rules file from a newer designer is safe for an
older storefront.

When the rules have no list for a page type, the default rules of that type apply. An empty list means no rules. The
default rules are:

```json
{
  "product": [
    {
      "id": "default-b2c",
      "template": "product.b2c",
      "when": { "property": { "name": "VirtoFrontend_UI_Layout", "equals": "B2C" } }
    }
  ]
}
```

A rules file of `version` 1 has no ids and no `conditions`; it is read the same way, so its rules get
`"{pageType}-{index}"` as their ids, and the designer writes it as `version` 2 on its next save.

### Conditions

The storefront keeps a registry of conditions, `{ name, pageTypes, value, evaluate(subject, value) }`, and announces
it in the preview handshake ([preview protocol](preview-protocol.md#handshake)). Built-in conditions:

| Name | Page types | Value | Holds when |
|---|---|---|---|
| `inCategory` | product, category | category ids, `string[]`; a string of ids separated by commas is read as that list | one of the ids is the category itself or a segment of one of the subject's outlines |
| `productType` | product | `string` | the product type equals it |
| `property` | product | `{ name, equals }` | a property with that name has the value `equals`; for a multi-value property, one of its values |
| `path` | page | `string`, `*` matches any characters | the page's permalink matches; case and the leading and trailing `/` are ignored |
| `language` | page | `string` | the page language equals it, or its language part does |
| `source` | page | `string` | the page's slug `objectType` equals it (`Pages`, `ContentFile`) |
| `setting` | page | `{ name, equals }` | the page's setting with that name has the value `equals` |

The descriptor of `inCategory` declares its value as a list of strings: a `list` field without `element`
([Schemas](preview-protocol.md#schemas)).

Values are compared exactly, case and spaces included, except for `path`: a product whose `VirtoFrontend_UI_Layout`
is `b2c` or `B2C ` does not match the default rule, as in production today.

The subject of a product is the product with all its outlines, not only the outline of the path it was reached by,
so the template does not depend on where the visitor came from. The subject of a category is the category and its
outline from the slug. The subject of a content page is its permalink, language, settings and slug `objectType`.

Plugins add conditions under their own prefix (`loyalty.tier`) through the same registry.

### Translatable fields

A setting whose schema field has `"translatable": true` holds, in the theme files and drafts, either a string, the
same in every language, or a dictionary from language to text:

```json
{ "text": { "en-US": "Free shipping", "de-DE": "Kostenloser Versand" } }
```

The keys of a dictionary are culture names as the store's languages list them (`en-US`, `sr-Latn-RS`). A reader takes
an object for a dictionary when its keys are all culture names of BCP-47 shape, `^[a-z]{2,3}(-[a-z0-9]{2,8})*$`
ignoring case, one of them with a subtag, and its values are all texts: a row such as `{ "sku": "X1" }` stays a row.
The designer keeps a plain string until a language other than the store default gets a text of its own; an emptied
text removes that language's entry, and a dictionary left with the default language's text alone is a string again.
The publication resolves every dictionary: in the snapshot of a language it is a string, the text of that language,
else of its language part (`de` for `de-AT`), else of a culture of the same language (`de-DE`), else of the store
default language, else the first text of the dictionary; culture names are compared ignoring case. A snapshot never
holds one.

Only templates, the header and footer groups and the custom section types keep texts per language. A section or block
the designer puts into a page's own sections or a shared component (a paste, Save as shared component, Detach) has
each dictionary in it replaced by the text of the language being edited, picked as the publication picks it.

### Brand

```ts
interface Brand {
  /** the logo on light backgrounds: the header in the light theme */
  logoUrl?: string;
  /** the logo on dark backgrounds: the footer, and the header in the dark theme */
  secondaryLogoUrl?: string;
  faviconUrl?: string;
}
```

White-labeling wins over the theme: the organization's white-labeling, then the store's (merged in `pageContext`), then
the theme, then the storefront's bundled `config/settings_data.json` (`logo_image`, `logo_inverted_image`). The field
names are the white-labeling ones.

- `logoUrl`, the header's logo, goes field by field: the storefront takes the theme's only when white-labeling left it
  empty. The theme's `faviconUrl` shows when white-labeling has no favicons.
- The logo for dark backgrounds, in the header in the dark theme and in the footer, comes from the source of the light
  logo: white-labeling's `secondaryLogoUrl` when white-labeling sets `logoUrl`, else the theme's when the theme sets
  `logoUrl`, else the bundled `logo_inverted_image`. A light logo of one source is never paired with a dark logo of
  another: when white-labeling sets `logoUrl`, the theme's `secondaryLogoUrl` never shows, and a white-labeling
  `secondaryLogoUrl` without a white-labeling `logoUrl` never shows either. When that source has no dark logo, or
  white-labeling's `logoUrl` is the organization's (its `secondaryLogoUrl` may be the store's), the light logo shows
  on dark backgrounds too.

### Palette

```ts
interface Palette {
  light: Record<string, string>;
  /** without it, the storefront has no dark theme */
  dark?: Record<string, string>;
}
```

The keys are the tokens of the storefront's built-in presets (`client-app/assets/presets/{name}.json` and
`{name}.dark.json`); the storefront lists them in the handshake (`paletteTokens`). A token a palette leaves out keeps
the color of the preset; a publication keeps a palette only when its light part has a color. The storefront applies it in place of the preset, as it applies a preset, in
`<style id="vc-theme-variables">`: the light part under `:root:not(.dark)`, the dark part under `html.dark`.

A white-labeling preset (`themePresetName`) replaces the whole palette; the two are never mixed. Without a palette
the storefront's preset works as now.

Section settings of the type `color-token` hold a palette token name, not a color, so that a section such as the
announcement bar follows the light and dark theme.

### Styles

```ts
interface ThemeStyles {
  /** at most 4 */
  fonts?: (GoogleFont | FileFont)[];
  /** a style token's name and its value */
  tokens?: Record<string, string>;
  /** without it, the storefront's own shadows show */
  shadow?: "none" | "strong";
}

interface GoogleFont {
  source: "google";
  family: string;
  /** 100 to 900, by 100, each once; the regular weight when left out */
  weights?: number[];
  italic?: boolean;
}

interface FileFont {
  source: "file";
  family: string;
  /** 1 to 8 */
  files: { url: string; weight?: number; style?: "normal" | "italic" }[];
}
```

The storefront lists the tokens it takes in the handshake (`styleTokens`), each with the `type` of its value and a
`level`: `basic` for what a person would set by hand, `advanced` for a single component or a step of a scale, mostly for
agents. The level changes nothing in the checks. A token that the storefront's own components set is not listed.

| Type | Value |
|---|---|
| `font` | a family of `fonts` |
| `weight` | 100 to 900, by 100 |
| `font-style` | `normal` or `italic` |
| `text-transform` | `none`, `uppercase`, `lowercase` or `capitalize` |
| `letter-spacing` | `0`, or -0.2em to 0.2em |
| `length` | `0`, or up to `64px` or `4rem` |
| `size` | `8px` to `160px`, or `0.5rem` to `10rem` |
| `width` | `640px` to `2560px`, or `40rem` to `160rem` |
| `color` | a token of the palette, such as `color_body_bg`; the storefront sets its variable, so the dark theme keeps its own color |

A save and a publication refuse a token the storefront does not list and a value that is not of its type; without the
list, only the shape of both is checked, as for a palette. MCP's `edit_theme_draft` saves no styles without the list,
not even fonts or the shadow alone. A family is up to 64 letters, digits and spaces, and starts and ends with a letter
or digit. A font file is a `.woff2`, `.woff`, `.ttf` or `.otf` of the asset library. A theme names no stylesheet: the storefront
builds the address of a Google font from its family and weights, and loads a file only from under `assetsBaseUrl`. The
server asks Google for nothing, so it accepts a family that Google does not have, and the fallback font shows.

The storefront sets the tokens as CSS custom properties (`vc_radius` is `--vc-radius`) in `<style id="vc-theme-styles">`,
over a design's value of the same token; a component radius that a design sets itself stays. `shadow` also covers a
design's own widget shadow. A publication refuses drafted styles that fail and keeps live ones, as it does a palette: the
snapshot carries the fonts with a family of the right shape and a `google` or `file` source, their weights and files as they are, the tokens
whose name and value have the right shape, and a `shadow` of `none` or `strong`, and leaves out any other part. Before
the first publication, the snapshot of the live files leaves out styles that are not JSON; a publication refuses them until
they are fixed or a styles draft replaces them, as it does a palette. White-labeling does not replace them. The designer's Theme tab has the fonts,
the `basic` tokens and the shadow; agents set every token, and the designer keeps what it has no field for.

### Contrast pairs

The server checks a palette against the pairs of colors the storefront puts on one another, by WCAG 2.2 relative
luminance: text needs 4.5:1, icons and controls 3:1 (`ModuleConstants.Palette`). A publication refuses a drafted palette
that fails, unless the store shows an own design, whose preset hides the palette: its dry run then only warns. The list is
`ThemePaletteService.GetContrastPairs` (Data), which a module can override with the token rules. Each side of a pair is a token and the token the storefront's stylesheets
(`_colors.scss`, `_ui-kit-tokens.scss`) fall back to when the preset does not define it.

| Pair | Text (fallback) | Background (fallback) | Ratio |
|---|---|---|---|
| `body-text` | `color_body_text` (`color_neutral_950`) | `color_body_bg` (`color_neutral_50`) | 4.5 |
| `link`, `link-hover` | `color_link` (`color_accent_600`), `color_link_hover` (`color_accent_700`) | `color_body_bg` (`color_neutral_50`) | 4.5 |
| `price` | `color_price` (`color_neutral_900`) | `color_additional_50` | 4.5 |
| `shape-icon` | `color_shape_icon` (`color_additional_50`) | `color_shape_icon_bg` (`color_secondary_500`) | 3 |
| `empty-list-icon` | `color_empty_list_icon` (`color_primary_500`) | `color_body_bg` (`color_neutral_50`) | 3 |
| `header-top-{text,link,link-hover,link-active}` | `color_header_top_*` (`additional_50`, `accent_300`, `additional_50`, `accent_300`) | `color_header_top_bg` (`color_secondary_900`) | 4.5 |
| `header-bottom-…` | `color_header_bottom_*` (`neutral_900`, `secondary_700`, `neutral_900`, `neutral_900`) | `color_header_bottom_bg` (`color_additional_50`) | 4.5 |
| `footer-top-…` | `color_footer_top_*` (`additional_50`, `neutral_400`, `additional_50`, `additional_50`) | `color_footer_top_bg` (`color_secondary_900`) | 4.5 |
| `footer-bottom-…` | `color_footer_bottom_*` (`additional_50`, `accent_300`, `additional_50`, `additional_50`) | `color_footer_bottom_bg` (`color_secondary_950`) | 4.5 |
| `mobile-menu-{text,link,link-active,navigation}` | `color_mobile_menu_*` (`additional_50`, `secondary_200`, `additional_50`, `primary_400`) | `color_mobile_menu_bg` (`color_secondary_900`) | 4.5 |
| `mobile-menu-{icon,icon-active,control}` | `color_mobile_menu_*` (`secondary_600`, `additional_50`, `primary_500`) | `color_mobile_menu_bg` (`color_secondary_900`) | 3 |
| `button-solid-{c}` | `color_vc_text_solid_{c}` (`additional_50`; warning: `warning_900`) | `color_vc_background_solid_{c}` (`{c}_500`) | 4.5 |
| `button-soft-{c}`, `button-tonal-{c}` | `color_vc_text_{soft,tonal}_{c}` (`{c}_800`) | `color_vc_background_{soft,tonal}_{c}` (`{c}_100`) | 4.5 |
| `button-outline-{c}`, `button-surface-{c}` | `color_vc_text_{outline,surface}_{c}` (`{c}_500`; secondary: `secondary_600`; warning: `warning_700`) | `color_vc_background_{outline,surface}_{c}` (`additional_50`) | 4.5 |
| `button-ghost-{c}` | `color_vc_text_ghost_{c}` (as outline) | `color_body_bg` (`color_neutral_50`) | 4.5 |

`{c}` is each of primary, secondary, accent, neutral, success, warning, danger and info; fallbacks are token names
without the `color_` prefix. Badges and chips use the button tokens.

A side takes the palette's color for its token. When the palette leaves the token out, it takes the fallback's color
only if the storefront did not announce the token (its preset does not define it, so the stylesheet falls back); a
token the storefront announced and the palette leaves out keeps the preset's color, which the server does not know,
and the pair is not checked. A value that is not `#rrggbb` or `#rgb` is not checked either. The light and the dark
part are checked each with its own tokens; a part without colors is not checked.

The publication also checks the two colors an announcement bar sets for itself (4.5:1), in the light and the dark
palette. While an own design is shown, its presets take the place of both, as they do in the storefront. A file whose
draft is published is checked, and every file when those colors change: with a palette's draft, or, with an own design,
with the draft of its sources or a change of the design shown.

### Palette generation

The generator builds both parts over every announced token from one or two colors: the primary, and an optional
second color for the secondary and accent families. With one color the secondary is the primary's hue, muted, and the
accent is the primary. Neutral, success, warning, danger and info start from the default preset's colors. Each family
gets shades 50–950 around its color as 500; the dark shades invert unevenly, as the storefront's dark presets do.
The other tokens take the shade the storefront's fallbacks name (light) or its default dark preset uses (dark); the text
on a solid fill is white or near black, whichever contrasts more. Then shades move in lightness, towards black or white,
until every pair passes; a move is kept only when the pairs fall short by less in total, and a color's own shade 500
moves only when no other shade can. The white and black (`color_additional_50`, `color_additional_950`) never move.
A token the generator has no rule for is left out and keeps the preset's color.

## Design

A theme may carry a design: a folder of sources in the storefront's own design format, which the storefront's preview
compiles into one CSS file. The server never compiles. It keeps the sources, checks the CSS the designer's preview
built from them, and a publication serves that CSS to the storefront. A theme without a design publishes as before.

### Design folder

Paths are relative to the design's folder, as the storefront keeps its own designs; `{name}` is the design's name.

| Path | What it holds |
|---|---|
| `assets/presets/{name}.json`, `assets/presets/{name}.dark.json` | the light and the dark colors, `{ token: color }` as the storefront's presets; both required |
| `assets/presets/{name}.scss` | the preset's styles, compiled into the layer `vc.preset`; optional |
| `designs/{name}/index.scss` | the design's entry; required |
| `designs/{name}/design.json` | `{ "fonts": string[] }`, the style sheets of its fonts: `https://fonts.googleapis.com/` URLs only, as no check sees a style sheet; a font file of the store's asset library goes in an `@font-face` of the design; optional |
| `designs/{name}/_tokens.scss` | the shape tokens |
| `designs/{name}/styles.json` | the design's fonts and basic styles, `{ "fonts": [...], "tokens": {...}, "shadow": ... }` as the theme's `config/styles.json`, which the designer's Theme tab edits for this design; optional |
| `designs/{name}/blocks/*.scss`, `designs/{name}/dark/*.scss` | the looks of the blocks and their dark values |

- The name is `sb-`, then lowercase letters, digits and single hyphens (`^sb-[a-z0-9]+(-[a-z0-9]+)*$`), at most 40
  characters, without `-draft`; `sb-` keeps it apart from the designs the storefront ships. The name is the slug of the
  title the owner gives the design, made unique with `-2`, `-3`… and never changed after: a rename changes the title.
  The sources of a design hold that one design, named by the folder of its one `designs/{name}/index.scss`.
- A theme keeps as many own designs as the store's `SiteBuilder.Store.DesignLimit` setting allows, 50 by default;
  deleted ones count until the next publication removes them. A new design past it is refused with 400.
- Only the paths above, with `/`; a file of `blocks/` or `dark/` is named `_?[a-z0-9]+([-_][a-z0-9]+)*.scss`.
- Each file is UTF-8 text without a byte order mark or a NUL, at most 256 KiB; the folder at most 2 MiB.
- The `.json` files are standard JSON, as `JSON.parse` reads it: no comments, trailing commas or single quotes.
- The sources hash is the SHA-256, in lowercase hex, of the UTF-8 bytes of `path + "\0" + content + "\0"` over the
  files in the ordinal order of their paths, each content as stored.

What the storefront's designs are built with is in its catalog: see [Section schema catalog](#section-schema-catalog).

### Building the CSS

1. The sources are saved as drafts, all of them in one request (`PUT theme/design/sources`), and checked as above.
2. The designer sends them to its preview when the preview's catalog has `theme`
   ([`themeSources`](preview-protocol.md#theme-design)); the preview compiles them and answers `themeBuilt` with the
   CSS, the sources hash and its version.
3. The designer saves a build that has no error and no violations (`PUT theme/design/css`). The server computes the hash of
   the sources it holds: a CSS built from other sources is refused with 409. It then checks the CSS (below) and keeps
   it, without a leading byte order mark, with `{ sourcesHash, builtWith, cssHash }`.

The CSS is stale when it is missing or was built from other sources. Only the designer's preview builds it, so sources
saved elsewhere, as by an agent, are built the next time the designer opens the theme.

### CSS rules

The server checks the CSS when it is saved and again when it is published. Each error reads `line N: rule: message`,
at most 50, then `and N more`; the rule is one of these:

- `size`: the CSS is at most 1 MiB of UTF-8.
- `layer`: every style rule stands in an `@layer` block that names one of `theme`, `vc.design.app`, `vc.design.kit`
  and `vc.preset`; an `@layer a, b;` statement names only those. Outside a layer the CSS holds only `@charset` (first)
  and `@keyframes`; in a layer, style rules, `@media`, `@supports`, `@container`, `@keyframes` and `@font-face`. Every
  other at-rule is refused.
- `selector`: the first compound of each selector of a rule is `html` with `[data-design="{name}"]`; in `vc.preset`,
  with `[data-preset="{name}"]`. The compound may hold more conditions on `html` (`.dark`, `:not()`, other attributes),
  which only narrow it; the rest of the selector is not checked. Keyframe steps are exempt.
- `syntax`: the rules are flat, as Sass writes them, and every block is closed.
- `url`: `url()`, `src()` and the strings of image functions name a file of the store's asset library or a
  `data:image/` URL of `svg+xml`, `png`, `webp`, `gif` or `jpeg` without `#`.
- `forbidden`: `expression(`, `behavior:`, `-moz-binding` and `javascript:` appear nowhere, comments included, as a
  name of their own; inside a longer name they are fine (`scroll-behavior:`).

### Choosing a design

`design/choice.json` names the design the store shows, as a draft like the rest:

- a built-in design of the storefront (`classic`, `soft`), which the catalog's `designs` names: the snapshot's
  `design` is then `{ name, fonts: [] }`, and an own design the theme still has is neither checked nor shown,
  though its drafts go live with the rest;
- the theme's own design, by its `sb-` name: the snapshot's `design` is the own design.

Without the file, or with one that names none, the store shows the storefront's default (no `design`), whatever own
designs the theme has; the services answer it as a `null` choice. Naming an own design that is deleted, the store shows
the design's base, or the default when the base is not a built-in design; a publication then writes that base as the
choice, or removes the file.

Only a choice writes the file, `PUT theme/design/choice` or a creation without `keepChoice`: no save, copy, deletion or
restore of a design does.

- `PUT theme/design/choice` writes the choice; a built-in name the catalog does not offer, or an own name that is not
  one of the theme's designs or is deleted, is refused with 400.
- An empty `name` (`null` or white space the same) takes the choice back to the storefront's default: its draft makes
  the next publication remove the file. It needs no catalog, so it is also the way back when the storefront no longer
  offers the built-in design chosen and the publication is refused for it.
- `POST theme/design` creates an own design from `examples[base]` of the catalog: its name is `sb-` and the slug of
  the title the owner gave it, which `meta.json` keeps with the base; the example's `sb-example` is renamed in every
  path and every file where it stands as a whole name. It is chosen at once, unless `keepChoice: true` (the designer
  opens it without choosing it), and has no CSS until the designer's preview builds it. With `copyOf` instead of `base`
  it copies that own design under a new name, renamed the same way; the title defaults to the copied one's with
  " (copy)", the choice stays, and the copy has no CSS until it is built.
- `PUT theme/design/sources` of a design the theme has not leaves what was chosen as it is, so the new design is not shown
  until `PUT theme/design/choice` chooses it.
  Each creation counts against the store's `SiteBuilder.Store.DesignLimit` (50 by default), deleted designs included
  until a publication removes them.
- `PATCH theme/design` changes a design's title in the draft of its `meta.json`; its name stays, as its CSS is scoped
  to it. A title in `PUT theme/design/sources` does the same with the save, and names a design the save creates.
- `DELETE theme/design` deletes a design as the draft of its `meta.json` (`deleted: true`), which keeps its files; a
  store that showed it then shows its base. `POST theme/design/restore` brings it back as it was. A publication removes
  the folders of the deleted designs, so a design is restorable until the theme is published.
- A design whose sources are missing or do not read as JSON is listed with the status `broken` and no `sourcesHash`:
  it can only be deleted (with an empty `baseHash`, and it does not come back), or its sources saved again. When only
  its draft does not read and the live sources do, `POST theme/design/reset` takes those back (with an empty `baseHash`).
- `canUndoDelete` of a design listed says whether a restore would bring it back after a deletion made now: false for a
  `broken` one, whose deletion is for good. For a deleted one it says whether a restore can bring it back now.
- `POST theme/design/reset` discards the changes of a published design: its sources go back to the live ones, and its
  CSS to the live one built from them; its title stays.
- A request about one design names it by `?name=`, or `name` in the body; one that names none is about the design
  the store shows by the drafts, else the only own design. Restoring without a name brings back the chosen design when
  it is deleted, else the only deleted one. `GET theme/designs` lists them all.

### Publishing a design

Besides the rest, a publication of a theme that shows an own design checks that the design:

- the sources pass the checks of a save;
- the CSS is there and was built from these sources;
- the CSS passes the rules above;
- the catalog the publication names has `theme.frontendVersion`, and it is the build's `builtWith`: a storefront of
  another version has other breakpoints and utilities, so the CSS needs a rebuild;
- the store's id is one the CSS's address holds as it is: `[A-Za-z0-9][A-Za-z0-9_.-]{0,127}`, without `..`.

With a built-in design chosen, the publication checks only that the catalog it names offers that design.
A failure refuses the publication like any other, each error starting with `design:`. The
publication then writes the CSS to `design/published/{cssHash}.json`, unless it is there already with that content,
and puts the drafts of every design live with the rest: those of the designs the store does not show are not checked
beyond reading as JSON (one whose sources or title do not read keeps its drafts, and does not hold back the rest; the
dry run names it in a warning), and
the folders of the deleted designs are removed. A published CSS file stays when a later step of the publication
fails: it is named by its content and nothing names it. The history's version and the change events leave the design's
files out, so a restore does not bring back a design. The snapshot of the live files (publication 0) has no design.

### In the snapshot

```ts
interface ThemeDesign {
  /** the value the storefront sets `html[data-design]` and `html[data-preset]` to */
  name: string;
  /** `/api/site-builder/theme/css/{storeId}/{cssHash}.css`: a path, which the storefront resolves against its own origin */
  cssUrl: string;
  sourcesHash: string;
  /** the version of the storefront that built the CSS */
  builtWith: string;
  /** the style sheets of the design's fonts, from `design.json` */
  fonts: string[];
  /** the colors of `{name}.json` and `{name}.dark.json` */
  preset: { light: Record<string, string>; dark: Record<string, string> };
  /** the fonts, style tokens and text shadow of `styles.json`, in the format of `styles`; left out when it sets none */
  styles?: ThemeStyles;
}
```

- A built-in design chosen is `{ name, fonts: [] }` without `cssUrl`, `sourcesHash`, `builtWith` and `preset`: the
  storefront shows its own design of that name. The designer's preview gets the same shape in its draft theme ([preview protocol](preview-protocol.md#draft)).
- `cssUrl` is a path on the storefront's own origin, as `/graphql` and the platform's other endpoints are, never on
  the host of `assetsBaseUrl`, which may be a CDN's or a blob store's. The storefront loads it only when it is such a
  path (it starts with one `/`); otherwise it ignores `design`.
- With a `design` the storefront ignores `palette` and `styles`, which stay in the snapshot for older storefronts. An
  own design's `preset` and `styles` stand for them while it is shown; a built-in design shows the theme's `palette`
  and `styles`, which Classic and Soft share.
- A published design outranks the design of `config/settings_data.json`; white-labeling still wins over its preset,
  as it wins over the palette.
- `design` is optional in format 1, as the other fields added to it: a storefront that does not know it reads the
  rest of the snapshot and applies `palette` and `styles` as before. The publication refuses a design when the catalog
  it names has no `theme.frontendVersion`, so a design is published only from the preview of a storefront that knows
  designs.

`GET api/site-builder/theme/css/{storeId}/{cssHash}.css` is anonymous, as the snapshot is. It serves only a file a
publication wrote, and only when the CSS it holds has that hash, as `text/css; charset=utf-8` with
`Cache-Control: public, max-age=31536000, immutable`, `X-Content-Type-Options: nosniff` and
`Access-Control-Allow-Origin: *`; 404 otherwise.

## Section schema catalog

The catalog is the storefront's section, block, template and palette schemas, the `loaded` data of the
[preview protocol](preview-protocol.md#handshake), named by its hash: the SHA-256 of its JSON text as uploaded, in
lowercase hex, whatever the catalog's own `hash` says. The same text always has the same name, and no other text can
take it.

- The designer uploads the catalog of the storefront it previews when the server does not have that hash, and when
  that hash is not the one of the store's current catalog, even if the server has it, so that the current catalog is
  the one previewed last. The designer reads the current catalog's hash on open; when its preview loads before that
  read answers, it checks again once the read answers. Uploading takes `builder:update`, the designer's own
  permission, so an editor of templates or a publisher is not blocked by a new storefront. The server keeps every
  catalog by its hash and never changes one; the latest upload is the store's current catalog, which agents read, and
  which the designer uses until its preview sends `loaded`.
- A save and a publication name the hash of the catalog the designer previewed. The server validates the theme files
  against that catalog with the same rules and answers 400 `{ error, errors }` when one does not fit or the hash is
  unknown; each error names the file, the item and the field. The rules:
  - Every section and block is of a type the storefront has.
  - In a template, the header or the footer, a section or block of another type is kept only when the live version of
    the same file holds the same item: same kind, same id, the same content apart from its blocks (a number by its value,
    so `3` equals `3.0`), and one placement per live item. So the sections of a storefront plugin that is off or removed stay as they are live. A custom section
    type is checked as the theme holds it.
  - A theme file places no shared component.
  - Every value of a field with a closed set of values is one of them.
  A publication records the hash in the snapshot; one that names none is refused. A designer Save with theme files
  that names none is refused (400 `{ error }`); `api/site-builder/save` that names none is not checked against a
  catalog: it checks only what can run script, the [custom section types](custom-sections.md#validation) it writes,
  which may then use no kit tag or behavior, and that a header or footer group places none. The snapshot of the live files, answered
  before the first publication, names none and checks the shape only, but for the custom section types: it checks them against the
  store's current catalog and leaves out those that fail, as it leaves out styles that are not JSON. It finds the menus through the store's current catalog, when
  there is one.
- The fields with a closed set of values, checked in sections and blocks and in the rows of their `list` and `object`
  fields: a `color-token` holds a token of the catalog's `paletteTokens` (light or dark; not checked when the catalog
  has none), a `select` one of its `options` values, each of them when it is `multiple` (one with a `request` has
  remote options and is not checked). An empty value (none, `null`, `""`, `[]`) passes unless the field is `required`;
  a required field left out passes when it has a `default`.
- The server checks section and block types, required fields, `select` options and `color-token` values. A section
  schema's `limit`, `groups` and `targetTemplates` are kept by the designer only: Add section offers the section
  types that fit all three, Duplicate and Paste refuse a section already at its `limit`, and Paste one outside its
  `groups`. A theme file saved or published through the API is not checked against them. The storefront does not
  read `limit` either: from the header and footer groups it takes, for each section type it renders there, the first
  section of that type that is not hidden, and from a template only the first section of the template's main type;
  every other section that is not hidden is shown.
- A schema is data: see [Schemas](preview-protocol.md#schemas).

The storefront's catalog says what its designs are built with in the optional `theme`:
`{ frontendVersion, layers, blocks, tokens, designs, examples }`. `designs` names the storefront's built-in
designs a store may show, in the order the designer offers them (`["classic", "soft"]`).
`examples` holds, by built-in design, a design's files by path, named `sb-example`, that a new design based on
it starts from. The catalog upload refuses a `theme` that is not an object, a `frontendVersion` that is not text of
at most 100 characters, `designs` that are not names (`^[a-z0-9]+(-[a-z0-9]+)*$`, not starting with `sb-`), and
`examples` that are not texts by path; each of them may be left out or null, and the rest is not checked.

The saves of pages, shared components and theme files, a restore and a publication also refuse content that can run
script in the storefront, with 400 and an error naming the content and the JSON path: a `javascript:` or `vbscript:`
URL in a link or image field of the catalog or under a key that names a URL (`url`, `link`, `href`, `src`, `image`,
`images`, or a name ending in one of them, such as `logoUrl` or `permalink`), a `data:` URL in a link field of the
catalog (`format: "url"`), and a palette token the storefront does not have or a value that is not a hex, `rgb()` or
`hsl()` color. A text such as a title is never read as a URL. The HTML they store (the `html` of a markdown
value, and, with the catalog, `text`, `html` and HTML `markdown` fields) is sanitized instead, with the profile of the
storefront's sanitizer. Content that reaches the storage around the API is not checked: a pull request merged on
GitHub, and pages and theme files written before these checks. A theme file of that kind is checked again by its next
publication, a page by its next save; until then the storefront's own sanitizing is what stands between it and a
visitor.

## Endpoints

All take `storeId` and check the store as the other Site Builder endpoints do.

| Method and route | Permission | Returns |
|---|---|---|
| `POST api/site-builder/theme/publish?storeId&catalogHash` | `builder:publish` | `{ publication }`; 400 `{ error, errors }` when it names no catalog or the theme does not fit it. An optional body `{ expectedVersions }`, the `draftVersions` of `theme/status`, publishes only the drafts reviewed: 412, and nothing goes live, when one changed, appeared or went; 400 for a body without `expectedVersions`. Without a body the drafts go live as they are |
| `GET api/site-builder/theme/templates?storeId&theme` | `builder:read` | `[{ key, type, isDefault, published, hasDraft, deleted }]`: the theme's templates by key, the store's theme without `theme`; a template with a draft only has `published` false, one its draft deletes `deleted` true |
| `GET api/site-builder/theme/custom-sections?storeId&theme` | `builder:read` | the theme's custom section types, those with a draft only included |
| `GET api/site-builder/theme/status?storeId` | `builder:read` | `{ publication, drafts, newDrafts, deletedDrafts, draftVersions }`: the current publication, left out before the first, the theme files with a draft by their path in the theme (`templates/product.json`, `config/template_rules.json`), those of them with no live file, whose Discard deletes the file, a custom section type's the type ([Discard](history-api.md#discard)), and those that delete a template ([Theme files](#theme-files)). `draftVersions` has the version of each draft a publication would put live, by its path with the theme folder, for the publication's `expectedVersions` |
| `DELETE api/site-builder/theme/template?storeId&key&eTag` | `builder:read` for the store, `builder:update`, `builder:templates` | `{ key, path, published, references }`: deletes an alternate template in the theme's draft ([Theme files](#theme-files)); `eTag` is the version `designer/theme-file` answered, and only that version is deleted. 400 for `product`, `category` or `page`, a key that is not a template key, or an `eTag` that is not a version at all; 404 when the theme has no such template or its draft deletes it already; 409 `{ error, errors, references[] }` while a template rule (`{ kind: "rule", id, pageType, position, published: false }`) or a database page (`{ kind: "page", id, name, permalink, cultureName, published }`) names it, and nothing is deleted, unless the storefront has the template built in (`product.b2c`); 412 when the template is not at `eTag`, as it changed since it was read; 428 without `eTag` |
| `POST api/site-builder/save?storeId&theme&draft&catalogHash`, the files as the body | `builder:update`; `builder:templates` or `builder:theme` by theme file | 200; 400 `{ error, errors }` when a theme file does not fit the catalog it names; 400 `{ error }` for a live theme write, for a theme file outside the store's theme folder, for a file under `snapshots/` or `catalogs/`, or for any other file the [table](#theme-files) does not list; a live write of a page needs `builder:publish` |
| `GET api/site-builder/designer/theme-file?storeId&path` | `builder:read` | `{ path, content?, eTag }`: a theme file as the designer edits it and its version, see [Save](history-api.md#save) |
| `POST api/site-builder/designer/save?storeId&catalogHash` | see [Save](history-api.md#save) | the designer's Save: the page and the theme files as drafts, all or nothing, one version; 400 when theme files go without `catalogHash`; 412 when one was saved by someone else since it was read |
| `POST api/site-builder/designer/discard?storeId` | see [Discard](history-api.md#discard) | the designer's Discard: the drafts of the page and the theme files go, all or nothing, one version |
| `PUT api/site-builder/catalog?storeId`, the catalog as the body | `builder:update` | `{ hash }`, the SHA-256 of the body's UTF-8 text in lowercase hex, which names the catalog stored as sent; 400 when it is larger than 8 MB, or breaks a rule of its shape, such as `paletteTokens` other than `light` and `dark` lists of at most 1,000 token names, or a schema's name or label of more than 256 characters |
| `GET api/site-builder/catalog?storeId&hash` | `builder:read` | the catalog with that hash, the current one without it; 404 when there is none |
| `POST api/site-builder/theme/palette?storeId`, `{ primary, secondary?, tokens: { light, dark } }` as the body | `builder:theme` | `{ light, dark, failures }`: the generated palettes and the pairs they still fail (none so far); 400 when a color is not `#rrggbb`/`#rgb` or no light tokens are named |
| `POST api/site-builder/theme/palette/check?storeId`, `{ palette: { light, dark? }, tokens: { light, dark } }` as the body | `builder:theme` | `{ failures, unchecked }`: the pairs the palette fails and how many pairs could not be checked; 400 without a palette or tokens |
| `GET api/site-builder/theme/designs?storeId` | `builder:theme` | `{ choice: { draft, live, deleted }, limit, builtIns: [{ name }], designs: [{ name, title, base, created, deleted, canUndoDelete, hasDraft, isLive, stale, sourcesHash, status }] }`: the design the store shows by the drafts and live (a built-in name, an own name, or null for the storefront's default), the own design chosen and deleted since, in whose place `draft` is its base, how many own designs the store keeps, the catalog's built-in designs (none without a catalog) and every own design, deleted ones included; `status` is `new` (never published), `changed` (drafts over a published design), `published`, `deleted` or `broken` (its sources do not read) |
| `GET api/site-builder/theme/design/sources?storeId&name` | `builder:theme` | `{ name, files, sourcesHash, build, stale, isLive, title, base, choice, deleted }`: the [design](#design)'s name and sources by path, drafts over live files, their hash, `{ sourcesHash, builtWith, cssHash }` of the CSS kept, whether the CSS is missing or of other sources, and whether a publication put the design live; `name`, `sourcesHash` and `build` are null without a design; the name the owner gave it and its base, the [choice](#choosing-a-design), and `{ name, title }` of a deleted design that can be brought back, each null when there is none |
| `PUT api/site-builder/theme/design/sources?storeId&name`, `{ name, title, files, baseHash }` as the body | `builder:update`, `builder:theme` | the same as the GET, after the save: the folder replaces the design's sources in the draft, a design the theme has not is created (within the limit), and `title` names or renames it; 400 `{ error, errors }` when the query and the body name different designs, `files` is missing or empty (`DELETE theme/design` deletes a design), a file breaks a rule of the [folder](#design-folder), or the platform's file extensions whitelist refuses the draft's extension; 412 `{ error }` when `baseHash` is not the hash of the sources held (`""` for none), unless the folder is what is held already; 428 `{ error }` without `baseHash`; 400 `{ error }` for a body over 6 MB |
| `PUT api/site-builder/theme/design/css?storeId&name`, `{ name, css, sourcesHash, builtWith }` as the body | `builder:update`, `builder:theme` | `{ sourcesHash, builtWith, cssHash }`: the CSS is the design's draft; 400 `{ error, errors }` without such a design or for a deleted one, when the CSS breaks a [rule](#css-rules), or when the whitelist refuses the draft's extension; 409 `{ error }` when `sourcesHash` is not the hash of the sources held; 400 `{ error }` for a body over 3 MB |
| `GET api/site-builder/theme/design/css?storeId&name` | `builder:theme` | `text/css`: the CSS last built of the own design, its draft over the live one, for the designer's small scene of it; it may be older than the sources; 404 without such a design or a build |
| `GET api/site-builder/theme/css/{storeId}/{cssHash}.css` | anonymous | a published design's CSS ([In the snapshot](#in-the-snapshot)); 404 for any other |
| `GET api/site-builder/theme/preview?storeId&link` | anonymous, with a [signed link](preview-protocol.md#preview-in-a-new-tab) | `{ design, palette, styles, assetsBaseUrl? }` by the saved drafts, each in the format of the snapshot; `design` is `{ name, css, fonts, preset, styles }` of an own design, its CSS inline, `{ name }` of a built-in one, or null for the storefront's default; `no-store`; 404 for a link that is missing, expired or of another store, no such own design, or one whose CSS is not built from its sources |
| `PUT api/site-builder/theme/design/choice?storeId`, `{ name, catalogHash }` as the body | `builder:update`, `builder:theme` | the same as `GET theme/design/sources`, after the save: the [choice](#choosing-a-design) is the draft; 400 `{ error, errors }` for a name the catalog (the current one without `catalogHash`) does not offer, or an own name that is not the theme's. An empty `name` is the storefront's default and needs no catalog. It takes no version: the last choice saved wins |
| `POST api/site-builder/theme/design?storeId`, `{ base, title, catalogHash, keepChoice? }` or `{ copyOf, title }` as the body | `builder:update`, `builder:theme` | the same, after the own design is created from the catalog's example of `base` and chosen (unless `keepChoice`), or copied from `copyOf` and not chosen; 400 when the base is not offered or has no example, `copyOf` is not an own design or is deleted, the title is empty or longer than 60 characters, or the store keeps as many designs as its limit |
| `PATCH api/site-builder/theme/design?storeId&name`, `{ name, title, baseHash }` as the body | `builder:update`, `builder:theme` | the same, after the design's title is the draft; 412 when `baseHash` is not the hash of its sources; 428 without `baseHash`; 400 for an empty or long title, no such design, a deleted one, or a query and a body that name different designs |
| `DELETE api/site-builder/theme/design?storeId&name&baseHash` | `builder:update`, `builder:theme` | the same, after the design is deleted as drafts and kept to bring back; 400 without such a design; 412 when `baseHash` is not the hash of its sources; 428 without `baseHash`, unless the design is broken |
| `POST api/site-builder/theme/design/restore?storeId&name` | `builder:update`, `builder:theme` | the same, after the deleted design is back as drafts; 400 when no design was deleted, or several and none is named |
| `POST api/site-builder/theme/design/reset?storeId&name&baseHash` | `builder:update`, `builder:theme` | the same, after every file of the design's sources is back to the live one, its title as it was; 400 without such a design, for a deleted one, or one never published; 412 when `baseHash` is not the hash of its sources, unless they are the live ones already; 428 without `baseHash`, unless the design is broken, as its draft does not read over a live design that does |

A failure is `{ scheme, pair, text, background, textColor, backgroundColor, ratio, minimumRatio }`: `text` and
`background` are the tokens whose colors were compared (the pair's own or its fallback), `ratio` is rounded down to two
decimals. `tokens` are the storefront's `paletteTokens` ([handshake](preview-protocol.md#handshake)).
