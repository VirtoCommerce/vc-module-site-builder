# Preview protocol, version 2

The designer shows the storefront in an iframe and drives it with `postMessage`. Version 2 adds a handshake that
names the protocol, what the storefront can do and the template rule conditions it knows; a draft layer for the
unsaved theme; one render message; inline text editing; and the light and dark switch.

The storefront keeps every version 1 message (`page`, `changed`, `update`, `remove`, `add`, `reload`, `swap`,
`preview`, `navigate`, `select`, `hover`, `settings`, `auth`), which the Page Builder module's designer speaks, and tells
the versions apart by the `protocol` of the preview URL ([Handshake](#handshake)). The designer never sends `settings`:
it does not edit the theme settings ([theme snapshot](theme-snapshot.md#theme-settings)). A storefront whose `loaded`
has no `protocol` (an older vc-frontend, or a fork that did not update) does not work with the designer: the designer
says so and does not render. A store on such a storefront uses the Page Builder module.

## Frame and channel

- The preview URL is the storefront URL with `previewPath` joined to its own path: the storefront URL's path without
  its trailing `/`, then the path of `previewPath`, whose query and hash take the place of the storefront URL's; then
  `searchParams.set("ep", designerOrigin)` and `searchParams.set("protocol", 2)`. A storefront at a sub-path keeps it:
  `https://shop.example/b2b` previews at `https://shop.example/b2b/designer-preview?ep=…&protocol=2`. Only the path,
  query and hash of `previewPath` are taken, so it never names another host. A storefront URL that is not `http:` or `https:` has no preview. `previewPath` is the
  platform setting `StorePreviewPath`, `/designer-preview` by default.
- The iframe is `credentialless`: the preview has no cookies or storage of the admin's browser.
- The storefront takes `ep` only when it runs in a frame, keeps only its origin and accepts messages only when
  `event.source` is `window.parent` and `event.origin` is that origin. It posts to that origin only.
- The storefront's host allows framing only by the admin's origin (`frame-ancestors`).
- The designer accepts messages only when `event.source` is its iframe's window, `event.origin` is the storefront's
  origin and `data.source` is `"preview"`. It posts to the storefront's origin only, never to `"*"`.
- Each side drops a message whose `type` it does not know or whose payload does not have the shape below, and logs a
  warning.
- The storefront handles messages one at a time, in the order they arrive.

Designer to preview: `{ source: "builder", type, ...payload }`. Preview to designer: `{ source: "preview", type, data }`.

## Handshake

1. The designer loads the iframe.
2. On every iframe `load` the designer sends `connect`.
3. The storefront answers `loaded` once its schemas are ready. It also sends `loaded` unasked when it starts, in case
   `connect` came before its listener, and again whenever what the catalog carries of the custom section types, the
   plugins' section types or the kit changes: a type added or removed by a `draft`, a type's name, settings, target
   templates, limit or icon, a plugin's section types declared or withdrawn, or a kit tag or a behavior registered late.
4. On every `loaded` the designer uploads the catalog when the server does not have it or when it is not the store's
   [current catalog](theme-snapshot.md#section-schema-catalog), then sends `auth`, `inspector`, `colorScheme`, `draft`
   and `render`, in that order, then `themeSources` when the catalog has `theme` and an own
   [design](#theme-design) is open: after a reload the frame has lost them all. The server names a catalog by the SHA-256
   of the JSON text uploaded, which the designer computes too and names in its saves and publications; the catalog's
   own `hash` only tells the designer that it changed. The designer uploads it without the sections marked `custom`,
   which the server reads from the theme, so a storefront uploads one text whatever its draft holds. The designer
   uploads one catalog at a time, in the order the `loaded` messages came, so the current catalog is the last one's.
5. The storefront shows the page after the first `render`; until then the frame stays blank. Until told otherwise
   it is anonymous, light, with the inspector off: no outlines, clicks blocked.

The storefront decides what `loaded` carries from the `protocol` of the preview URL, not from `connect`: its unasked
`loaded` can go first. A page opened without `protocol=2` gets the version 1 schemas, with none of the additions below.

```ts
// designer → preview
interface Connect {
  type: "connect";
  protocol: 2;
}

// preview → designer
interface Loaded {
  type: "loaded";
  data: Catalog & {
    protocol: 2;
    capabilities: Capability[];
    conditions: ConditionDescriptor[];
    /** template keys the storefront renders without a theme file, such as `product.b2c` */
    builtInTemplates: string[];
  };
}

type Capability =
  /** renders product, category and page templates on real pages from the draft layer */
  | "templates"
  /** applies `settings.layout` of page templates and pages */
  | "layouts"
  /** renders the header and footer groups; without it the designer hides them */
  | "groups"
  /** sends `edit` for texts edited in place */
  | "inline-edit"
  /** switches between light and dark on `colorScheme` */
  | "color-scheme"
  /** turns the section outlines and the click blocker on and off on `inspector` */
  | "inspector";

interface ConditionDescriptor {
  /** as in the rules: `inCategory`, `loyalty.tier` */
  name: string;
  pageTypes: ("product" | "category" | "page")[];
  label?: string;
  /** the condition's value as a schema field: the designer builds the condition's form from it */
  value: Field;
}

/** the schemas `loaded` has always carried, plus a hash and the palette tokens */
interface Catalog {
  /** changes whenever anything else in the catalog changes */
  hash: string;
  sections: Record<string, ItemSchema>;
  blocks: Record<string, ItemSchema>;
  shared: Record<string, ItemSchema>;
  objects: Record<string, ItemSchema>;
  templates: Record<string, TemplateEntry>;
  /** the theme settings' schema, which the designer does not read */
  settingsSchema?: { settings_schema?: { name: string; icon?: string; settings: Field[] }[] };
  /** the token names a palette has, from the storefront's built-in presets */
  paletteTokens: { light: string[]; dark: string[] };
  /**
   * the style tokens a theme may set, each with the type of its value and its level; see Styles of the theme snapshot.
   * Left out by a storefront without theme styles
   */
  styleTokens?: Record<string, {
    type: "font" | "weight" | "font-style" | "text-transform" | "letter-spacing" | "length" | "size" | "width" | "color";
    level: "basic" | "advanced";
  }>;
  /**
   * the kit tags, behaviors, icon names, design facts and guide a custom section type may use: see
   * [Custom sections](custom-sections.md#catalog)
   */
  kit?: Kit;
  /**
   * what the storefront builds a theme's design with; left out by a storefront that cannot build one, which then never
   * gets `themeSources`. See [Theme design](#theme-design)
   */
  theme?: {
    /** the storefront's package version, which a build's `builtWith` names */
    frontendVersion: string;
    /** the layers a design's CSS may use */
    layers: string[];
    blocks: string[];
    tokens: string[];
    /** the storefront's built-in designs a store may show, in the order the designer offers them */
    designs?: string[];
    /** by built-in design, the files by path of the one, named `sb-example`, that a new design based on it starts from */
    examples?: Record<string, Record<string, string>>;
  };
}
```

`Field`, `ItemSchema` and `TemplateEntry` are the schema types the storefront ships today (`schemas/**/*.json`), with
the additions in [Schemas](#schemas). The Vue designer offers only the conditions in `conditions`, builds their forms
from `value`, and never
evaluates rules itself: the storefront reports what it chose in `resolved`. A descriptor's `value` is a schema field
like any other: an `object` value (`property`, `setting`: `{ name, equals }`) describes its fields under `element`.

## Designer to preview

### `draft`

The unsaved theme, whole: every template, the rules, the groups, the brand, the palette and the styles as the designer
has them, saved or not. The storefront shows it in place of the published snapshot; a part the draft leaves out comes
from the snapshot. `palette: null` says the theme has no palette (its light part has no color): the storefront's preset
shows, as it will once the theme is published. `styles: null` says the theme sets no styles: the design's own fonts and
values show. Each `draft` replaces the previous one entirely.

`templates` holds every template of the theme, or is left out: the storefront takes it in place of all the published
templates. Each is the template as last saved, its draft, else its live file; the open template is as the designer
has it, saved or not, and is in `render` too. The designer leaves `templates` out while no template has a saved draft
(the snapshot then holds them as they are live, and `render` carries the open one) and for a storefront without the
`templates` capability. It sends `customSections` whenever the theme has a custom section type, with a saved draft or
not, since the snapshot holds the types in one language and the designer takes a type's name and defaults from the
catalog; a type whose file it cannot read, or that is not JSON, is left out, as the snapshot of the live files leaves out a type
that is not JSON. It leaves `customSections` out for a theme with none, and until it has listed the theme's types: the
preview then shows the published ones.

```ts
interface Draft {
  type: "draft";
  theme: {
    rules?: TemplateRules;
    templates?: Record<string, PageDocument>;
    header?: SectionGroup;
    footer?: SectionGroup;
    brand?: Brand;
    palette?: Palette | null;
    /** null: the theme sets no styles, so the design's own show */
    styles?: ThemeStyles | null;
    /** every custom section type of the theme as last saved, its draft else its live file; replaces the published ones */
    customSections?: Record<string, CustomSectionType>;
    /**
     * the asset library's public base, as the snapshot's `assetsBaseUrl` holds it; the storefront takes it only while its
     * published snapshot has none, so a store never published shows custom section images in the designer
     */
    assetsBaseUrl?: string;
    /**
     * the built-in design open in the designer, the snapshot's `design` without CSS; null: the storefront's default.
     * Either outranks the own design the preview built from `themeSources` and the published design
     */
    design?: { name: string; fonts: [] } | null;
    /** the draft is the theme as of a version of the history; only such a draft has it */
    isVersion?: boolean;
  };
}
```

`design` names a built-in design of the storefront, one of the catalog's `theme.designs`
([Choosing a design](theme-snapshot.md#choosing-a-design)). The designer sends it while a built-in design
is open in it, whichever the store shows: the first one open is the one the drafts choose. It sends `null` while none
is open, as when the drafts choose none, so a preview that showed another design switches back to the storefront's
default, as the published snapshot without `design` shows it. It leaves `design` out while an own design is open (the
preview shows what it built from `themeSources`) and until it has read the theme's designs. For a catalog without
`designs` it sends only `null`, while no design is open and the storefront builds theme sources; otherwise it leaves
`design` out.

The designer reads the base from `GET /api/site-builder/designer/storefront`, whose answer it already reads for the
storefront's address, and sends it in every draft once it is known.

The types are those of the [theme snapshot](theme-snapshot.md#snapshot), except that translatable values may be
dictionaries: the storefront shows the current language. A menu the draft names and the published snapshot does not
carry, the storefront reads with the x-cms `menu` query. When `render.cultureName` is not the language of the snapshot
the storefront holds, it requests the snapshot in that language.

A version from the history is previewed the same way: the designer sends the theme as of that version as the draft and
its page as the render. That draft has `isVersion: true`, and no other draft has the field, the one that ends the
version's view included. The sources of a [design](#theme-design) have no history: while the last draft has
`isVersion: true` the storefront shows the published design in place of the one it built from `themeSources` and of the
draft's `design`. It keeps the CSS it built and shows it again with the next draft without the field.

### `render`

```ts
interface Render {
  type: "render";
  /** the page to show; for a template, the template, which wins over `draft.theme.templates[templateKey]` */
  document: PageDocument;
  /** set while a theme template is open: the storefront shows `document` as that template, on the page at `url` */
  templateKey?: string;
  /** the storefront route to show the page or template on; absent: the designer's own preview route */
  url?: string;
  /** what a content page's rules see when the page is not at `url` */
  page?: { permalink: string; objectType: "Pages" | "ContentFile" };
  cultureName: string;
  selection?: { sectionId: string; blockId?: string; scroll: boolean };
  /** the section shown on hover in the add-section list, appended to the end */
  model?: Item;
  /** labels of the outlines, by section id */
  sectionLabels?: Record<string, string>;
  sharedComponentBoundaries?: SharedComponentBoundary[];
}

interface SharedComponentBoundary {
  placementId: string;
  componentRef: string;
  startIndex: number;
  count: number;
  label?: string;
}
```

Navigation and rendering are one message, so no state is kept between messages: a template shows on the storefront page
at `url`; a content page shows on the designer's preview route, and its rules see `page`, else `url` as its permalink.
`document` holds the page's own sections only: header and footer sections travel in `draft`. A page from the database is
`Pages`, a file page `ContentFile`.

### Other messages

| Type | Payload | What the storefront does |
|---|---|---|
| `hover` | `{ sectionId: string \| null }` | outlines the section, `null` removes the outline |
| `inspector` | `{ enabled: boolean }` | shows or hides the outlines; while the preview renders as a user, clicks stay blocked with the inspector off |
| `colorScheme` | `{ scheme: "light" \| "dark" }` | switches the theme; without a dark palette, stays light |
| `auth` | `{ code: string, userId: string }` or `{ token: null, userId: null }` | exchanges `code` and renders as that user; `null` renders as an anonymous visitor |

The designer offers the accounts of the store setting `SiteBuilder.Store.PreviewUserIds` to an editor with
`builder:preview-as`, and sends `auth` with a one-time code from the platform's
`POST /api/site-builder/preview-auth/code` (`{ storeId, userId }` → `{ code, expiresInSeconds }`). The endpoint asks for
`builder:preview-as` in the store, and refuses a user the store does not list or who is not a customer
account (`UserType` `Customer`, not an administrator): the token reaches the platform's `/api` through the storefront. The storefront
exchanges the code at its own `/connect/token`, form-urlencoded `grant_type=site_builder_preview&code=…`: a token minted on
the storefront's host carries the issuer the storefront's `/graphql` accepts, which a token from the platform's host does not.
The answer is the access token alone, without a refresh token, naming the editor as its operator as an impersonation token
does. The storefront keeps it in memory and sends it only to its own `/graphql` and `/api`.

A code lives 60 seconds and is exchanged once. The platform remembers used codes per instance, so behind several
instances a code can be exchanged once on each within its lifetime; the instances share the Data Protection keys the
platform keeps (Redis in the cloud), without which a code made on one instance is refused on another. The grant checks
again that the store still lists the user and that the account is still a customer's. A preview is not the customer signing in: the user's last login date and
login events are left alone, and the sign-in log records it as `SiteBuilderPreview`.

The storefront still accepts `{ token: { access_token: string }, userId: string }`, which the released Page Builder
designer sends.

### Preview in a new tab

The designer's **Preview** opens `/designer-preview?pageId=…` in a new tab, where the storefront loads the page with the
x-cms `builderPage` query. That query is anonymous, so it shows a visitor only the published page the storefront would
show them (status, audience and dates), and of a page kept as a file any file of the store's pages and blogs but a
draft, as the storefront's `page` query does. For a draft, the designer first asks the platform for a preview link:
`POST /api/site-builder/preview-auth/page-link` (`{ storeId, pageId }` → `{ pageId, expiresInSeconds }`), which asks for
`builder:read` in the store. The `pageId` it returns starts with `preview.`, is signed with the platform's Data
Protection keys, and opens the page's draft in that store only, for one hour. A signed-in caller with `builder:read`
in the store gets drafts without a link.

The theme of that tab comes from the public snapshot, so the designer signs its look the same way:
`POST /api/site-builder/preview-auth/theme-link` (`{ storeId, name? }` → `{ link, expiresInSeconds }`), which asks for
`builder:read` and `builder:theme` in the store; `name` is the design open in the designer, and without it the link
shows the one chosen in the store's draft. The designer adds the link to the address as `themePreview`, with its light
or dark as `colorScheme=light|dark`, on `/designer-preview` and on the page a template opens. For a page kept in Git it
opens `GET /api/site-builder/git/preview` with the two, which passes them on to `/designer-preview`. The storefront reads
`GET /api/site-builder/theme/preview?storeId&link` once at its start and shows the design, colors and styles of the
answer in place of the snapshot's; `colorScheme` applies only with such an answer, and is not kept. For a link that is
missing, expired or of another store, and for an own design whose CSS is not built from its sources, the answer is 404
and the tab shows the published design. The link carries saved drafts only, and only the look: the header, the footer
and the templates stay the published ones. A storefront that does not know the two parameters ignores them.
The answer has `design`, `palette` and `styles` in the format of the snapshot's parts of the same names; an own design
also carries `sourcesHash`, `builtWith` and, in `css`, its CSS, as no published file holds it. `assetsBaseUrl` is the
asset library's public address, as the snapshot's field of that name; left out when the library gives none. It is for a
storefront that got no snapshot to read it from: the font files of `styles` load only from under it.
When the platform signs no such link, the designer opens the tab without it if neither the design open nor the store's
chosen or published one is an own design, and warns when the saved look is not the published one; else it opens none.

## Preview to designer

| Type | Data | When |
|---|---|---|
| `loaded` | see [Handshake](#handshake) | in answer to `connect`, once unasked, and when the catalog's custom section types, plugin section types or kit change |
| `select` | `{ sectionId: string, blockId?: string }` | the visitor clicked a section or a block while the inspector is on |
| `hover` | `{ sectionId: string \| null }` | the pointer entered or left a section |
| `edit` | `{ itemId: string, path: (string \| number)[], value: string, cultureName?: string }` | a text edited in place changed |
| `resolved` | see below | after every `render`, and when the page's data changes the choice |
| `authRenew` | `{ userId: string }` | its exchanged token is within 60 seconds of `expires_in`, or an exchange failed (it then renders as an anonymous visitor until the next `auth`) |
| `themeBuilt` | see [Theme design](#theme-design) | after each `themeSources`, once the CSS is built or the build failed |
| `sceneKit`, `sceneLook`, `presets` | see [Design gallery](#design-gallery) | in answer to the designer's message of the same type |

The designer answers `authRenew` with an `auth` carrying a new code for that user, unless the editor has picked another
since. A renewal asked for within a code's lifetime of the last code means the exchange failed: the designer answers it
after 1, 5 and 30 seconds, then shows the anonymous visitor and tells the editor; a renewal near the token's expiry
starts the count again.

```ts
interface Resolved {
  type: "resolved";
  data: {
    /** the route the choice was made for */
    url: string;
    pageType: "product" | "category" | "page";
    /** the template key the storefront rendered: while a template is open, that template */
    template: string;
    /** the rule that chose it; null for an open template, the page's own, the page type's or a built-in one */
    ruleId: string | null;
    /** what the store's rules pick for the page at `url`, the open template aside */
    rules: { template: string; ruleId: string | null };
    /** the theme fields white-labeling set for this visitor, which the theme does not change */
    overriddenByWhiteLabeling: WhiteLabelingField[];
  };
}

type WhiteLabelingField =
  | "brand.logoUrl"
  /** white-labeling sets the light logo, so the header and footer never show the theme's dark logo */
  | "brand.secondaryLogoUrl"
  | "brand.faviconUrl"
  | "palette"
  /** the white-labeling main menu replaced the header's category menu (`catalog_menu` of `site-header`) */
  | "menus.header"
  /** the white-labeling footer links replaced the footer's columns (the `footer-menu` blocks of `site-footer`) */
  | "menus.footer";
```

`rules` is the template the store's rules, as in the current draft, else the snapshot, pick for the page at `url`
(steps 1–4 of [Template rules](theme-snapshot.md#template-rules)), whichever template is open; its `ruleId` is null
when no rule chose it. Every `resolved` carries it; with no template open it equals `template` and `ruleId`. The
designer's "Site uses … (rule N)" chip, a content page's Template hint and the rules panel's Test read `rules`.

Which logo shows where is in [Brand](theme-snapshot.md#brand): the header and the footer pair the dark logo with the
light logo's source. The designer marks the fields in `overriddenByWhiteLabeling`, so the
editor sees why a change to them does not show:
the brand fields and the palette on the Theme tab, `menus.header` on the `catalog_menu` setting of `site-header`,
`menus.footer` on each of the footer's `footer-menu` blocks, which the footer links replace whole (heading, menu and
links). White-labeling replaces no other menu: the header's icons menu is the theme's.

## Theme design

A theme's [design](theme-snapshot.md#design) is a folder of sources that only the storefront can compile, so the
designer has its preview build the CSS and saves what it built. The messages use the envelopes above, and the
protocol stays 2: a storefront that can build says so with `theme` in its catalog, and one without `theme` never gets
`themeSources`.

```ts
// designer → preview: { source: "builder", type: "themeSources", theme, files }
interface ThemeSources {
  type: "themeSources";
  /** the design's name, `sb-…` */
  theme: string;
  /** the design's folder: each file's content by its path, as `designs/sb-acme/index.scss` */
  files: Record<string, string>;
}

// preview → designer: { source: "preview", type: "themeBuilt", data }
interface ThemeBuilt {
  type: "themeBuilt";
  data: {
    theme: string;
    /** the compiled CSS; "" when the build failed */
    css: string;
    /** the hash of the files it was built from, as the server computes it (theme snapshot, Design folder) */
    sourcesHash: string;
    /** the storefront's package version, the catalog's `theme.frontendVersion` */
    builtWith: string;
    /** what the storefront's own checks found, the server's rules among them */
    violations: { file: string; line: number; rule: string; message: string }[];
    /** the style rules of the storefront's own designs (`style/…`) that the CSS breaks, in the same shape; never a
     *  reason not to save it. A storefront before them sends none, read as []; a hint the designer cannot read is left out */
    hints: { file: string; line: number; rule: string; message: string }[];
    /** a Sass or Tailwind error; a violation then names its file and line when they are known */
    error?: string;
  };
}
```

- The designer sends `themeSources` after the other messages of the handshake when the catalog has `theme` and an own
  design is open in it, whichever the store shows; again when its sources change, when another own design is opened, and
  when the editor asks for a rebuild. While a version from the history is shown (`isVersion` of the [draft](#draft)) it
  sends none; it sends the sources again when the version's view ends, since they may have changed meanwhile.
- While the Theme tab has unsaved colors or styles of the open own design, the designer also sends the design's folder
  with them: 400 ms after an edit, and again 400 ms after it sent the stored sources for any of the reasons above, so the
  preview keeps showing the edits. It never saves the CSS built from such a folder; the editor's Save stores the sources
  first, which are then sent and built. When the edits are undone or dropped, it sends the stored sources again.
- The storefront compiles the files, applies the CSS to itself at once and answers `themeBuilt`. CSS that does not compile
  or breaks a rule the server refuses CSS for is answered but not applied: the last safe build of the same design stays,
  and that of another design is taken off the page.
- The designer drops a `themeBuilt` of another design, or of sources older than the last it sent. It shows the error,
  the violations and, apart from them, the `hints`; when there is no error and no violation, it saves the CSS as the
  design's draft whatever the hints (`PUT api/site-builder/theme/design/css`), unless the CSS kept was built from the same
  sources by the same version. The server checks the CSS again ([CSS rules](theme-snapshot.md#css-rules)) and refuses
  one built from other sources than it holds; the designer shows its errors. Only an editor with `builder:update` and `builder:theme` saves a build.
- The Theme tab shows whether the CSS is built, being built, stale, built by another storefront version than the
  preview's (a publication then refuses it: rebuild needed), or failed, with a Rebuild button.

## Design gallery

The Theme tab shows each design as a small static scene, and starts the colors from one of the storefront's presets.
A storefront that draws scenes announces the capability `design-scene`; the designer asks one without it for no kit and
no look, and shows its designs by their names. `presets` goes to every storefront; one that does not know it ignores it.

| Designer sends | Storefront answers with data |
|---|---|
| `{ type: "sceneKit" }`, once per storefront version | `{ builtWith: string, html: string, css: string, cssHrefs?: string[], designs: Record<string, string>, designFonts?: Record<string, string[]> }` |
| `{ type: "sceneLook", id: string, preset: Record<string, string>, darkPreset?: Record<string, string>, styles?: object, fonts?: string[] }` | `{ id: string, css: string }` |
| `{ type: "presets" }`, in the handshake of a new document | `{ presets: { name: string, light: Record<string, string>, dark?: Record<string, string> }[], active?: string }` |

- `sceneKit`: the scene's markup, rendered by the storefront's components; its CSS without the theme's variables and
  the shown design's; each built-in design's CSS by name. The font files the scene needs are in the CSS as data URLs, as
  the frame has no origin of its own to load them from. `cssHrefs` and `designFonts` name only the style sheets the CSS
  does not hold, for the scene to link: those of another origin the storefront cannot read, and the Google Fonts it
  could not embed.
- `sceneLook`: the variables of a palette and of `styles.json`, and the fonts, as CSS: embedded as in the kit, with an
  `@import` for a style sheet that could not be. `fonts`, optional: the own design's `design.json` fonts
  (`https://fonts.googleapis.com/` URLs only; others are ignored), which the CSS then holds too. The designer
  sends a design's palette over a preset of `presets`, as the storefront applies them: the store's palette, for a
  built-in design, over the one named `active`, and an own design's presets over `default`; `darkPreset` only when the
  palette has dark colors.
- The designer draws a scene in a sandboxed frame from the kit, the design's CSS (an own design's as last built,
  `GET api/site-builder/theme/design/css`) and the look.
- `presets`: the presets the storefront bundles, in its order, and the one the store's palette goes over.

## Inline editing

With `inline-edit` and the inspector on, a click on a text of a section makes it editable. Each change sends `edit`;
the designer writes it to the draft, adds it to undo, and selects the section. While a text is being edited the
storefront holds back `render` and `draft` and applies the latest of each when editing ends, the draft first, so the edit
is not overwritten by its own echo.

- The storefront edits an element only when it knows the setting: the element is marked
  `data-pb-field="{setting path}"` inside an element marked `data-pb-section="{item id}"`, or exactly one plain-text
  setting of the item has the text it shows (for a translatable setting, its text in the current language).
- `itemId` is the innermost item, the block when the text is a block's; `path` is the setting's path inside it:
  `["title"]`, `["links", 0, "label"]`.
- For a translatable setting, `cultureName` is the language edited; the designer writes that language's text only.
  When the setting still held a plain string, the designer keeps that string as the store default language's text.
- The designer applies `edit` only to a setting the item's schema declares as plain text: `string`, with or without
  `multiline`, and not a link. Rich text (`text`), `markdown` and links (`"format": "url"`) are edited in the settings
  panel.
- Outside the designer preview the storefront's markup does not change: no `data-pb-*` attributes, no editing code.

## Schemas

Schemas are data, never code.

- `visibility` is the only expression a schema runs. It is an expression of the designer's expression language
  (the `safe-expression` evaluator): literals, `this.…` members, `!`, arithmetic,
  comparisons, `&&`, `||`, `??`, `?:`, array literals and the evaluator's helper functions; or one of its known forms,
  matched as written. An expression that is none of these, or that fails, hides the field.
- A field with `request` fetches options; `request.response.result` is a dotted path to the rows, not an expression.
  On the platform's origin only two requests are made, with the admin token: `GET /api/site-builder/search` (or its deprecated
  Page Builder address `/api/pagebuilder/search`, which themes made for Page Builder name), and
  `POST /graphql` without a query string, whose filled `body.query` is a string with no `mutation` or `subscription`
  keyword outside its string literals and comments. Any other request to the platform is refused: nothing is sent, the
  field gets no options and the console has a warning. A URL on any other origin is requested without the
  `Authorization` header, and a 401 from it does not end the designer's session. The designer ignores the expression
  keys `selector`, `optionsSelector` and `previewRule`.
- A template entry's `default` is the `PageDocument` the storefront renders while the theme has no file for it
  (`previewMessage.templateKey` names the template). The designer opens such a template from it, and a template
  created as a copy of the default one starts from it.
- A field may be `"translatable": true` ([theme snapshot](theme-snapshot.md#translatable-fields)).
- A schema's `name`, a field's `label`, `info`, `placeholder`, `title` and `tab`, and an option's `label`, an `element`
  field's included, may be a text per language, keyed by culture names as a
  [translatable field](theme-snapshot.md#translatable-fields) is. The designer shows the one of its own language (any
  culture of it, such as `de-DE` for `de`), else of English, else of the store's default language, else the first, and
  leaves out a `name` of any other shape. `default`, `preview`, `request`, `requests` and `value` hold values, which it
  never resolves.
- A `string` field holding a link is `"format": "url"`.
- A section may have a `limit`: the designer adds, duplicates or pastes no more sections of its type than that on a
  page, its header and footer counted in. `site-header`, `announcement-bar` and `site-footer` have `"limit": 1`, since
  the storefront shows the first of each.
- An `object` field and a row of a `list` field hold the fields under `element`; a `list` field without `element` is a
  list of strings.
- Field types added for the theme:
  - `menu`: the name of a store link list; the designer lists the store's menus;
  - `color-token`: a palette token; the designer lists `paletteTokens`.
- `search`: a typed query (or a `button`) runs the field's `request`, or its `requests` in
  turn, with the query as `__searchQuery`; the value is `{ __nodata, __searchQuery, value }` (with `requests`, an
  answer per key) and `displayInfo` lists what of it to show. The origin rule of `request` applies.
