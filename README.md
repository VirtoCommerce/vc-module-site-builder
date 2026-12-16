# Site Builder

Site Builder lets a merchandiser build the storefront's pages, catalog templates and theme in a visual designer, next to a live preview of the real storefront.

It replaces Page Builder ([vc-module-pagebuilder](https://github.com/VirtoCommerce/vc-module-pagebuilder)). The two cannot be installed together, and Site Builder uses Page Builder's database as it is, so existing pages stay after the switch. Page Builder now gets fixes only: see [Moving from Page Builder to Site Builder](docs/switch-from-page-builder.md), or [Staying on Page Builder for now](docs/stay-on-page-builder.md).

![A landing page in the Site Builder designer](docs/media/site-builder-designer.png)

## What it does
* **Pages from sections.** Landing pages, content pages and blog articles are built from sections: add, reorder, copy, paste and hide them, and edit their settings while the preview updates.
* **Catalog templates and rules.** Product, category and other storefront templates are edited the same way. Template rules decide which template a page gets, by category, product type or property, and the rule panel shows which rule a previewed product matches.
* **Theme.** Header, footer, light and dark palettes, logos and favicon, fonts (Google Fonts or your own files), corner radii, letter case, content width, spaces and the shadow of blocks. See [Fonts, styles and menus](docs/theme-styles.md). The palette generator builds both palettes from one or two brand colors, with every text and background pair at WCAG 2.2 AA contrast.
* **Theme publishing.** One action puts every theme draft live as a versioned theme per language. A publication that fails validation leaves the previous one live.
* **Multilanguage pages,** with per-language values for translatable fields. See [Multilanguage Pages](docs/multilanguage-pages.md).
* **Version history on GitHub.** Each store can have its own repository: every save is a commit, any version can be restored, and pages can go live through a pull request. See [Version history](docs/version-history.md) and [Sites on GitHub](docs/sites-on-github.md).
* **AI assistant (Virto OZ)** generates, edits, diagnoses and bulk-updates pages from a text prompt. See [AI Assistant for Site Builder](docs/ai-assistant.md).
* **AI agents (MCP).** With the MCP module, Claude, ChatGPT or any MCP client works on pages, templates and the theme through the same checks as the designer. See [AI agents (MCP)](#ai-agents-mcp).

![A product template with its template rules](docs/media/site-builder-template-rules.png)

## Requirements

* **Storefront.** vc-frontend with the theme snapshot and preview protocol 2 ([VCST-6572](https://virtocommerce.atlassian.net/browse/VCST-6572)), and `"site_builder_enabled": true` in its `client-app/config/settings_data.json`. A platform whose storefront lacks them stays on the Page Builder module.
* **Modules.** The dependencies in `module.manifest`, among them Content, XCMS and xAPI. The **Pages** module (`VirtoCommerce.Pages`) is optional: it indexes database pages, so the storefront finds them by their address.
* **File extensions whitelist.** Site Builder saves theme drafts as `.json-draft` files. If the platform setting **Settings › Platform › Security › File extensions whitelist** lists any extension, add `.json-draft`, or every theme draft save fails. Uploading images and fonts to the asset library goes through the same list: add the extensions the store uses, of `.jpg`, `.jpeg`, `.png`, `.gif`, `.webp`, `.ico`, `.woff2`, `.woff`, `.ttf` and `.otf`, or their uploads, the theme's font files among them, are refused.
* **Preview.** The designer shows the storefront in a frame. Its address is the global setting `SiteBuilder.General.StoreUrl`, or else the store's secure URL, or else its URL, followed by `SiteBuilder.General.StorePreviewPath` (`/designer-preview` by default). The storefront must let the platform's origin frame it:

  ```http
  Content-Security-Policy: frame-ancestors 'self' https://<platform>
  ```

* **Pages stored as files** live in `Pages/{storeId}/` of the content storage by default. To edit the pages a vc-frontend theme ships in its `content/pages` folder, point the Content module's `pages` path there:

  ```json
  "Content": {
    "PathMappings": {
      "pages": [ "Themes", "_storeId", "_theme", "content/pages" ]
    }
  }
  ```

## Switching from Page Builder

The step-by-step guide, from the storefront update to moving page headings and breadcrumbs to sections, is [Moving from Page Builder to Site Builder](docs/switch-from-page-builder.md). This section is a summary of what carries over.

On its first start, Site Builder copies Page Builder's settings to its own names in a background job:

* the global settings `StoreUrl`, `StorePreviewPath` and `OzAgentUrl`;
* each store's `PreviewUserIds`, `GitContentEnabled` and `GitContentRepository`;
* the saved GitHub App connection, encrypted again for Site Builder.

A setting that already has a stored Site Builder value keeps it. The copy runs once: if you later switch back to Page Builder and then to Site Builder again, Site Builder keeps its own values. If this server cannot decrypt the GitHub App connection (its data protection keys were not kept), the log has a warning naming the setting, and the connection has to be set up again.

The `PageBuilder:GitContent` and `PageBuilder:ThemeSnapshot` configuration sections (`PageBuilder__…` environment variables included) and the `VirtoCommerce.PageBuilderModule` connection string still work when the Site Builder name is not set. They are deprecated, and a warning at startup lists them: rename them to `SiteBuilder:…` and `VirtoCommerce.SiteBuilder`.

Roles keep working: the permissions are the same `builder:*` ones.

Settings forced in configuration under `VirtoCommerce:Settings:Override` are keyed by setting name, and Site Builder's settings have names of their own: `VirtoCommerce.PageBuilderModule.General.StoreUrl` is `SiteBuilder.General.StoreUrl`, and so on for the settings listed above. An override under a Page Builder name no longer applies, so rename it with the switch. A startup warning lists each one it finds, in either form (dots, or underscores as Virto Cloud writes them), with the key to rename it to.

### Moving page settings to sections

Pages keep their H1 and breadcrumbs in the page settings (`header`, `hideBreadcrumbs`): a page shows breadcrumbs unless its settings hide them, pages made in Site Builder included. A storefront with Site Builder draws the H1 and breadcrumbs only as sections, so these pages show neither until they are moved. A move turns the settings into a `page-heading` and a `breadcrumbs` section at the top of the page, so that the page looks as it did and the designer can edit them. It runs once per store, in a background job, and needs `builder:update` and `builder:publish`, and `builder:read` in the store. Open it with **Move page settings** above the store's page list.

* **Before it.** The storefront needs the `page-heading` and `breadcrumbs` sections: update it, then open the designer once, which uploads the storefront's section catalog. Until then the move is refused. The check trusts the catalog the designer uploaded last, so update every storefront that shows the store first: one that is not updated shows no H1 or breadcrumbs after the move. Once the catalog has both sections, a new blank page is made as a move would leave it, with a `breadcrumbs` section and the breadcrumbs of its settings off, and the move leaves it alone. Move right after the update all the same: a page made before the designer uploads the catalog, or stored as a file, gets the breadcrumbs section too.
* **Check.** A dry run that writes nothing and reports, page by page, what the move would change or skip and why.
* **Move.** Changes the draft and the published version of every database page, each from its own content, and of every page and blog article stored as a file. The published versions change in place: nothing has to be published again. A page in the repository Site Builder created for the store is committed on the base branch and its live copy written. A page saved by someone in between is skipped; a second move picks it up and changes nothing else.
* **Rollback.** Restores the pages of every move since the last completed rollback. A page edited after the move is left alone and reported. A rollback that failed or was interrupted can be run again.
* **After it.** A version from before the move, restored from the history or imported, brings the old settings back, and the storefront shows that page without its H1 and breadcrumbs: run the move again.
* **What it leaves alone.** Archived versions, unpublished drafts on editors' branches, pages in git with changes not live yet (such as a merge waiting for its publication, which the move would publish), file pages in a repository assigned by hand, all file pages while the store's repository cannot be used, and the theme's `content/templates/product.json`, which the storefront does not read. The report names them, except archived versions and pages that exist only on an editor's branch.

The API is `api/site-builder/page-settings-migration`: `GET` for the state, `GET …/documents` for the report, `POST` to check (`dryRun=true`) or move, `POST …/rollback` to roll back.

## Getting started

1. **Install** Site Builder in **Modules** of the back office, in place of Page Builder if it is installed. [Switching from Page Builder](#switching-from-page-builder) tells what carries over.
2. **Open the designer.**
   * Admin Shell: **Sites**, a store, the **Pages** tab: **New page** creates a page, and a page in the list opens in the designer. The store's **Site Builder** widget opens the store's page list, where **Add** creates a Landing Page, or a Multilanguage Page when the store has more than one language.
   * Classic Manager: **Content**, a store, **Pages**, **Add**, **Design page** creates a page stored as a file (file name, language and permalink) and opens it in the designer in a new tab. The store's **Site Builder** widget opens the designer for the store.
3. **Edit and publish.** **Save** keeps the changes as a draft, which the preview shows; **Publish** puts the draft live. Publishing the theme puts every theme draft live together.

### How published content reaches the storefront

* **Database pages** (Landing and Multilanguage Pages). With the Pages module, a page is indexed at once on publication. The storefront finds it by its address (`slugInfo`) and reads it through xAPI (`pageDocument`); there is no cache to clear.
* **Theme.** The storefront reads the published theme through `themeSnapshot`. The platform caches it, and a theme publication clears that cache on every instance.
* **Pages stored as files.** The Content module indexes them. A new or renamed file page is found by its address once the Content module indexes it again.

## Store access

A role can hold `builder:read`, `builder:shared-components:read` and `builder:preview-as` for selected stores only (the **Only for selected stores** scope). Every Site Builder endpoint checks the store it addresses: besides its own permission, the user needs the read permission in that store, for every store or through the scope. An account bound to a store reaches that store only.

`builder:preview-as` lets an editor preview pages as one of the store's preview users (the store setting **Preview user IDs**), in the stores the role holds it for: the preview code endpoint checks it in the store in place of the read permission. Only customer accounts can be previewed: an administrator or a manager listed there is refused.

The Vue designer lists a theme's templates and custom section types through `GET api/site-builder/theme/templates` and `GET api/site-builder/theme/custom-sections`, which need `builder:read` in the store.

## AI agents (MCP)

The module adds a Site Builder toolset to the back-office MCP endpoint of the [MCP module](https://github.com/VirtoCommerce/vc-module-mcp), `/admin/mcp`. It is for two kinds of work:

* **The content author**, a marketer or content manager: landing pages, content pages, translations, SEO, and who sees a page.
* **The site designer**, who owns how the site looks: product, category and page templates, the rules that choose a template, header, footer, brand, palette and styles.

They ask an AI agent (Claude, ChatGPT, VS Code or any MCP client) in plain words, and the agent works through the same checks as the designer: the store access of the user, page and theme validation, drafts and version history. Customers see nothing an agent publishes until a second person approves it.

### Features

- **Orientation.** One call tells what a store's site holds: pages by status and language, what waits for publication, recent changes with who made them, translation coverage, the theme's drafts, and whether history and the schema catalog are available.
- **Pages from a request.** Create a landing page with its sections, or as a copy of another page; edit sections, blocks, texts, SEO and layout of a draft; place and detach Shared Components.
- **Languages.** Turn a landing page into a Multilanguage Page, link and unlink language versions, create the missing ones and fill them with translations bound to the version of the source they were made from.
- **Content gaps.** Missing and outdated translations and pages without an SEO title or description, as findings with evidence and a fix.
- **Bulk changes.** One change of a section on every page that matches a filter, and translations of many pages, run as background jobs.
- **Templates and theme.** Create, edit and delete templates, reorder, enable and disable template rules, edit the header, footer and brand, generate the light and dark palette from brand colors with a contrast check, and change the menus that the header and footer name.
- **Files.** Upload a logo, a favicon, a picture or a font file to the store's asset library from the user's computer (a file on the web is downloaded first, with the user's approval), and use its link in the theme or a page. A file is checked by its content and never written over another one.
- **Before publishing.** What a publication would put live, who changed each part, what would refuse it, and who would see it, from the dry run of the publication itself.
- **Safe changes.** Every change has a dry run. Publishing a page or the theme, and changing what a published page or a menu shows or who sees a page, wait for a second person's approval. Restoring a version and discarding a draft ask the user to confirm.

### Quick setup

To try the toolset with Claude Code, Claude Desktop or claude.ai and one administrator account:

1. **Install the modules** in **Modules** of the back office: Site Builder, the [MCP module](https://github.com/VirtoCommerce/vc-module-mcp) and Background Jobs (`VirtoCommerce.BackgroundJobs`). Background Jobs runs the bulk tools, `update_sections_bulk` and `set_translations`; without it they answer that jobs are not available and change nothing. Without the MCP module, Site Builder works as before and serves no tools.
2. **Open the endpoint** in `appsettings.json`, then restart the platform. Without `MCP:PublicOrigin` the endpoint refuses every token with `invalid_token`.

   ```json
   "Authorization": { "Resources": [ "https://<platform>/admin/mcp" ] },
   "MCP": { "PublicOrigin": "https://<platform>" }
   ```

3. **Connect the agent** to `https://<platform>/admin/mcp`, sign in with the back-office account and allow access. These agents register themselves, so no OAuth application is needed.
   - Claude Code: `claude mcp add --transport http virto https://<platform>/admin/mcp`, then `/mcp` → **Authenticate**.
   - Claude Desktop or claude.ai: **Settings → Connectors → Add custom connector** with the endpoint URL.
4. **Let the account approve its own changes**: set the MCP module's setting `MCP.Approval.AllowSelfApproval` to true, and approve publications in **Agent approvals**. An administrator has every permission the tools need.

The agent works as the signed-in user and sees only the tools that user's permissions allow.

### Production setup

**Roles.** Site Builder declares the roles of the content author and the site designer, each with the permissions its work needs. Every tool needs `builder:read` in the store it works in.

<!-- SiteBuilderRoleReadmeTests compares the description and the json block under each role heading below with the role Site Builder declares (ContentAuthorRole, SiteDesignerRole). Keep each heading as the role's name. -->

#### Content author

Works on the site's content through an AI agent: landing pages and content pages, their translations and SEO, the Shared Components they place, and who sees a page.

```json
[
  "builder:access",
  "builder:read",
  "builder:update",
  "builder:create",
  "builder:publish",
  "builder:shared-components:read",
  "builder:shared-components:create",
  "builder:shared-components:update",
  "platform:asset:read",
  "platform:asset:create",
  "platform:setting:read",
  "customer:read",
  "mcp:audit:read"
]
```

#### Site designer

Owns how the site looks, through an AI agent: product, category and page templates and the rules that choose them, the header, footer, brand, palette and styles, and the menus that the header and footer name.

```json
[
  "builder:access",
  "builder:read",
  "builder:update",
  "builder:publish",
  "builder:templates",
  "builder:theme",
  "content:read",
  "content:update",
  "platform:asset:read",
  "platform:asset:create",
  "platform:setting:read",
  "customer:read",
  "mcp:audit:read"
]
```

The MCP module's **Agent setup** screen (Admin Shell, **Configuration → AI agents (MCP) → Agent setup**) creates the missing roles with one action and shows what each opens; a role it creates holds its permissions for every store, and `builder:read` and `builder:shared-components:read` may be limited to some stores in **Security → Roles** (**Only for selected stores**), so that the agent reads and changes those stores only, as in the designer.

| Permission | Gives |
| --- | --- |
| `builder:access` | Access to Site Builder: the module's access permission, which both roles hold |
| `builder:read` | Every read tool, the prompts, and the schema and rule-condition resources, in the stores it covers |
| `builder:update` | Editing page drafts, page settings, language links, translations, bulk changes, restoring versions and discarding drafts |
| `builder:create` | `create_page`; with `builder:update`, `convert_page_to_multilanguage` |
| `builder:publish` | `publish_page`, `unpublish_page` and `publish_theme`, as requests for approval |
| `builder:templates` | With `builder:update`: `edit_template`, `delete_template` and `edit_template_rules` |
| `builder:theme` | With `builder:update`: `edit_theme_draft`, `create_section_type` and `change_section_type` |
| `builder:shared-components:read`, `:create`, `:update` | `search_shared_components`; with it, `create_shared_component` and `change_shared_component` |
| `platform:asset:read` | `search_assets` |
| `platform:asset:create` | With `builder:update`: `upload_asset` |
| `content:read`, `content:update` | `search_link_lists`, `change_link_lists`: the store's link lists belong to the Content module |
| `platform:setting:read` | The store settings and user groups resources |
| `customer:read` | The organizations resource, granted for every organization |
| `mcp:audit:read` | The MCP module's **Agent audit log**: what the agent did, and why it was refused |

**Approvers.** Approvers hold the MCP module's **Agent approver** role (`mcp:approve`) together with the role of the changes they approve, since an approved change runs as its approver. Keep `MCP.Approval.AllowSelfApproval` off, so that a second person approves every change.

**Other agents.** ChatGPT, VS Code and other agents that do not register themselves need an OAuth application, which the MCP module's **Agent setup** registers with one action, as its [Set up the platform for agents](https://github.com/VirtoCommerce/vc-module-mcp#set-up-the-platform-for-agents) describes; their users enter its client id, and **How to connect** on the agent's row says where. [Connect an AI agent](https://github.com/VirtoCommerce/vc-module-mcp#connect-an-ai-agent) has the steps for each agent.

### Tools

| Layer | Tool | What it does | Permission | Safeguard |
| --- | --- | --- | --- | --- |
| Orientation | `get_site_overview` | Start here: pages, drafts, recent changes, language coverage, theme state, history, schema catalog and publication flow of a store or of every store you read | `builder:read` | — |
| Search | `search_site_pages` | Pages from the database and, per store and folder, pages stored as files: the list, one page with its sections and version token, or the pages that use a section type | `builder:read` | — |
| Search | `search_templates` | Templates, their drafts, the rules that give them pages, and every rule in order | `builder:read` | — |
| Search | `search_assets` | Images and files of a folder with their public links, and where they are used | `platform:asset:read` | — |
| Search | `search_link_lists` | The store's link lists, the menus that the header and footer name, with their links and sub-links | `content:read` | — |
| Search | `search_shared_components` | Shared Components, their content and the pages they are placed on | `builder:shared-components:read` | — |
| Search | `list_versions` | Saved versions of a page or of theme files, from the store's GitHub history; the commits of a page stored as a file in git | `builder:read` | — |
| Analysis | `get_preview` | A storefront link to a draft or a version, and which template and rule a page, product pages or category pages get | `builder:read` | — |
| Analysis | `find_content_gaps` | Missing and outdated translations, pages without SEO title or description | `builder:read` | — |
| Analysis | `get_publish_readiness` | What a page or theme publication would put live, who changed it, what blocks it, who sees it | `builder:read` | — |
| Content | `create_page` | A landing page with sections or as a copy, a missing language version, a copy of a Multilanguage Page | `builder:create` | Dry run |
| Content | `edit_page_draft` | Sections, blocks, texts, SEO, layout and Shared Components of a draft; a database page holds one text per setting, its language versions hold the others | `builder:update` | Dry run, version token |
| Content | `change_page_settings` | Name, language, address, audience and dates | `builder:update` | Approval bound to the reviewed versions, of every language version a Multilanguage Page change reaches; none with `unpublished_only` for a page never published |
| Content | `convert_page_to_multilanguage` | A landing page becomes a Multilanguage Page | `builder:create`, `builder:update` | Approval bound to the reviewed versions; none with `unpublished_only` for a page never published |
| Content | `link_page_language`, `unlink_page_language` | A page becomes a language version, or a landing page again | `builder:update` | Approval bound to the reviewed versions; none with `unpublished_only` for a page never published |
| Content | `reset_language_overrides` | Language versions take the values of the Multilanguage Page again | `builder:update` | Approval bound to the reviewed versions; none with `unpublished_only` when no version is published |
| Content | `publish_page`, `unpublish_page` | Publish a draft, or take a page off the storefront; in git the requester's own draft branch is shipped | `builder:publish` | Approval bound to the reviewed versions (of a database page: its draft and its settings) and, in git, the draft owner |
| Content | `restore_version` | A saved version of a page or of theme files becomes the draft | `builder:update` and the part's permission | Confirmation, expected versions |
| Content | `discard_draft` | Drop the draft of a page or of a theme file; a theme file or custom section type never published is deleted | `builder:update` and the part's permission | Confirmation, expected versions |
| Bulk | `set_translations` | Translations of many pages, bound to the source version | `builder:update` | Background job, dry run |
| Bulk | `update_sections_bulk` | One change of a section on every page of a filter; the pages are fixed when the job is queued | `builder:update` | Background job, dry run |
| Design | `edit_template` | Create a template as a copy, edit its sections and layout; the main section stays, and only sections the designer offers for the template go in | `builder:update`, `builder:templates` | Dry run, version token |
| Design | `delete_template` | Delete an alternate template in the theme draft; refused while a rule or a page names it, unless the storefront has it built in (`product.b2c`); the live site keeps it until `publish_theme`, and `discard_draft` brings it back | `builder:update`, `builder:templates` | Confirmation (refused by a client that cannot ask), dry run with the references, version token |
| Design | `edit_template_rules` | Add, change, reorder, enable or disable rules; a rule points to an existing template only | `builder:update`, `builder:templates` | Dry run, version token |
| Design | `edit_theme_draft` | Header, footer, brand, a palette generated from brand colors with a contrast check, and the styles: fonts (Google Fonts, or files of the asset library), corner radii, content width, spaces, letter case and shadow, from the closed list of tokens the storefront announces, basic ones for everyday use and advanced ones mostly for agents | `builder:update`, `builder:theme` | Dry run, version token |
| Design | `upload_asset` | One image (JPEG, PNG, GIF, WebP, ICO) or font file (WOFF2, WOFF, TTF, OTF) into the store's asset library, checked by its first bytes, SVG refused; answers its public link for the brand, the styles or a section. Another file under a taken name, or under the name of a missing file that a page or a Shared Component names, is kept under that name with a content hash | `builder:update`, `platform:asset:create` | Dry run; does not write over a file it finds under the name, and changes nothing customers see until a publication names it, unless the live theme, a file page or another store's page already names a missing file of that name |
| Design | `change_link_lists` | Creates and changes menus in one call: the links of every list with one level of sub-links, per language; a list has no draft, so the links show once approved | `content:update` | Approval bound to the reviewed lists |
| Design | `create_section_type` | A custom section type: an HTML template, its CSS and its settings, which pages then place like any section | `builder:update`, `builder:theme` | Dry run with the errors and warnings |
| Design | `change_section_type` | Replace a custom section type; every page that places it changes with it | `builder:update`, `builder:theme` | Dry run with the errors and warnings, version token |
| Design | `publish_theme` | Publish every theme draft; refused when the palette, the header icons or a section's own colors fall below WCAG 2.2 AA contrast | `builder:publish` | Approval bound to the reviewed drafts |
| Shared Components | `create_shared_component` | A new component, not placed anywhere yet | `builder:shared-components:create` | Dry run |
| Shared Components | `change_shared_component` | New content or name; the content changes everywhere the component is placed | `builder:shared-components:update` | Approval bound to the reviewed content when the content changes |

Bulk jobs are followed with the MCP module's `get_job_status`. Tool calls are audited by the MCP module, and **Agent tools** switches any of them off.

**Files from the computer.** `upload_asset` takes the file's bytes in base64 as `file`, which a model cannot type for a real file. In Claude Code, the [file hook](samples/claude-code-file-hook/README.md) lets the agent name a file of the user's computer as `file_path` instead. The hook reads only images and fonts, and asks the user before it sends a file, naming it with its type, size and store, and sends none where it cannot ask (the hook's README lists the permission modes). A file on the web is saved on the computer first, by a download the user approves (such as `curl -o`), and given as `file_path`: the platform and the hook download nothing. A call is limited by the platform's `MCP:MaxRequestBodySize`; every answer of `upload_asset` gives that limit as `max_request_bytes` and the largest file a call carries as `max_file_bytes`. A file is at most 10 MB, and with the platform's default 1 MB `MCP:MaxRequestBodySize` a call carries one of up to about 765 KB.

### Prompts and resources

MCP clients show the prompts as slash commands, for example `/mcp__virto__weekly_content_review` in Claude Code. Review prompts change nothing and ask before any action.

| Prompt | For | What it does |
| --- | --- | --- |
| `weekly_content_review` | Content author | What waits for publication, what changed this week, what is missing, with a short action list |
| `launch_landing_page` | Content author | From a brief to a landing page draft, its preview and its publication check |
| `translate_site` | Content author | Missing and outdated translations of a language, created and translated once you agree |
| `review_template_rules` | Site designer | Which template each kind of page gets, rules that never fire or point nowhere |
| `rebrand_site` | Site designer | Palette from a brand color, logos, fonts and styles, header, footer and their menus, up to the theme's publication check |
| `design_custom_section` | Site designer | From a description to a custom section type, placed on a page and checked for publication |
| `review_theme_release` | Site designer | Every draft the theme's publication would take, who changed it, and what blocks it |
| `review_site_change` | Approver | What a requested change would do, who made it, and what to check before approving |

| Resource | What it holds | Permission |
| --- | --- | --- |
| `site-builder://stores/{store_id}/schemas` | Section, block, object, shared settings and template types the storefront sent, and the theme's custom section types; not available until the storefront has sent its catalog | `builder:read` |
| `site-builder://stores/{store_id}/schemas/{kind}/{key}` | One schema with its settings | `builder:read` |
| `site-builder://stores/{store_id}/section-kit` | What a custom section type may hold: elements, bindings, setting types, CSS rules, palette tokens, the storefront's kit tags and behaviors, its guide and design tokens, the design rules, and an example | `builder:read` |
| `site-builder://stores/{store_id}/section-kit/icons` | The storefront's icon names, which a kit attribute with `optionsFrom: "icons"` takes | `builder:read` |
| `site-builder://stores/{store_id}/custom-sections/{type}` | A custom section type as its draft holds it, else as it is live, with its version token | `builder:read` |
| `site-builder://template-rule-conditions` | The conditions a template rule can use, and the shape of their values | `builder:read` |
| `site-builder://stores/{store_id}/settings` | Languages, time zone and publication flow (git or blob) of a store | `builder:read`, `platform:setting:read` |
| `site-builder://user-groups` | User groups a page's audience can name, paged | `builder:read`, `platform:setting:read` |
| `site-builder://organizations` | Organizations a page's audience can name, by keyword, paged | `builder:read`, `customer:read` |

### What agents cannot do

These stay in the designer or with an administrator, on purpose:

- Delete or archive pages, or delete an empty Multilanguage Page: it cannot be undone.
- Delete Shared Components: it takes effect at once on every page.
- Delete link lists: a header or footer may still name them.
- Promote content to the production branch of a store's repository (`builder:promote`).
- Overwrite or delete assets and asset folders, or upload anything but an image or a font file: SVG, documents and scripts stay with the designer.
- Write free CSS into the theme, or load a font from anywhere but Google Fonts and the asset library.
- Connect a store to GitHub, install the GitHub App, or clean up old drafts.
- Preview the storefront as another user: it needs `loginOnBehalf`.
- Check links to deleted products and categories, or section settings against the schemas: `find_content_gaps` says these are not checked, and why.
- Publish anything, or change what customers see, without a second person's approval.

## For integrators

### Page content and versions

Grouped-page content saves require the version the author read. `GET /api/site-builder-pages/grouped/{groupId}/content?draft=true` returns an `ETag`; send that exact value in `If-Match` when posting the edited document to the same URL. A successful save returns `204` and the next `ETag`. A stale version returns `412` without changing content or reference indexes. A missing version returns `428`; wildcard and weak tokens are refused.

JSON clients can read `?draft=true&includeVersion=true` to receive `{ "content": "<page JSON>", "eTag": "<version>" }`, then post both fields to `/api/site-builder-pages/grouped/{groupId}/content-json`; a successful post returns `200` with `{ eTag }`. Use this form behind proxies that change HTTP `ETag` headers. An existing group without content has its own empty-state version: the raw GET returns `404` with an `ETag`, the versioned GET a blank document and that token. A missing group has no token. An identical retry of an accepted document succeeds with its current version, without a second write.

The designer keeps local edits after a conflict and asks the author to copy them before reloading. Integrations handle `412` the same way: read the new document and apply the edit again, rather than attach a fresh token to stale content.

`POST /api/site-builder-pages/create-group-page` takes a JSON object with a `content` array. Empty objects, `{ pageContent: ... }` envelopes, null content and sections without a type return `400`. A page is created with its settings, draft, and component and asset reference indexes in one transaction.

`POST /api/site-builder-shared-components` requires an existing store. Store access is checked first: a request outside the user's stores returns `403`. An authorized request with an unknown `storeId` returns `400` naming that store, before anything is written.

The REST API is in the platform's Swagger UI (`/docs`), under `VirtoCommerce.SiteBuilder`.

### Extending

* `IGroupedPageContentService` is registered separately from `IGroupedPageService`. The default registration uses a grouped-page service that implements it, or the built-in authoring implementation, so decorators of `IGroupedPageService` keep working. A replacement that changes how page content is stored registers `IGroupedPageContentService` too.
* Settings saves from the Admin Shell go through `SaveGroupSettingsAsync`; override it to customize them. They read the current document inside the same write lock, and a visibility-only change keeps the document and its version.
* `ISiteBuilderContentIndexRepository` is optional: repository decorators can keep the original queries, locks and asset index method.
* Site Builder publishes `SiteBuilderContentChangedEvent` when it writes a page file or a theme file, and changed events for its pages (`GroupedSiteBuilderPageChangedEvent`, `SiteBuilderPageChangedEvent`) and Multilanguage Pages (`MultilanguagePageChangedEvent`). The event names a theme file as the content API does, by the `themes` content type and its path with the theme folder, such as `default/templates/product.json`; the file itself is under Site Builder's own root, which `IThemeStorageFactory.GetContentBasePathAsync` resolves.

### Backup and restore

The platform export and import include Site Builder's database pages with every version (Draft, Published, Archived) and their content, Multilanguage Pages and Shared Components. Import keeps the exported ids and overwrites existing pages with the same ids. Pages stored as files and the theme live in the content storage (and in GitHub when a store uses it), so they are not part of the export. The Content module's export with binary data takes the `Themes` and `Pages` folders only, not Site Builder's own root (`SiteBuilder/` by default): back up that root with the content storage.

To export or import, open **Settings → Platform → Export** (or **Import**) in the back office, select **Site Builder**, and run it.

## For theme developers

Site Builder works with a vc-frontend theme in three places:

* **Schemas and components** are part of the storefront build. Section, block, object and template schemas live in vc-frontend's `client-app/plugins/builder-preview/schemas/`; the components that render sections are registered in `client-app/shared/static-content/components/index.ts`.
* **The schema catalog.** In the designer's preview the storefront sends its catalog: schemas, palette tokens, style tokens, template rule conditions and built-in templates. The designer stores it in the `catalogs/` folder of the theme state (below), and the server validates and cleans page content against it. The MCP schema resources read it too.
* **Theme state** that the designer edits and publishes is kept in the content storage under Site Builder's own root, `SiteBuilder/{storeId}/{theme}/`, and not in the theme folder `Themes/{storeId}/{theme}/`. A storefront deploy installs the theme package in a new folder and points the store's theme folder at it, so state kept in the old one would be lost, and the store would fall back to the package's defaults. Site Builder still reads the package's own files, such as `config/schemas/`, `config/builder_settings.json` and the Liquid templates in `templates/`, from the theme folder. `config/settings_data.json` ships with the package as well, but Site Builder keeps its own copy, taken from the theme folder with the rest of its state: a later package's settings reach the store only through a publication of a draft of them, as the brand and the palette do. Site Builder reads them only for the brand of a theme without `config/brand.json`. To keep the theme state elsewhere, map the `sitebuilder` content type. Site Builder adds the theme name to the path, as it does for `themes`, so leave `_theme` out. Changing the mapping later does not move the files: move `SiteBuilder/{storeId}/{theme}/` yourself before you switch. A mapping onto the theme folder itself, `[ "Themes", "_storeId" ]`, keeps the state there as before, with nothing to copy, and a deploy of the theme package to a new folder loses it again.

  ```json
  "Content": {
    "PathMappings": {
      "sitebuilder": [ "SiteBuilder", "_storeId" ]
    }
  }
  ```

  A store whose theme folder holds state from an earlier version gets a copy of it in the new root the first time Site Builder opens the store's theme:

  * **How it is copied.** The copy is finished when `theme-folder-copied.json` is in the theme's folder of the root, written after the last file; a copy that stopped before it, on an error or a restart, is made again in full on the next open. Nothing writes to the root before the copy is finished: every save waits for it, before it takes the store's theme lock, and a node that finds another one copying waits until it is done. Storefront requests read the theme folder until it is done. The platform log records the copy, and the theme folder keeps its files.
  * **A theme with no folder yet.** The store's theme has nothing to copy when Site Builder first opens it: its state is Site Builder's from then on, and a folder deployed later is not copied over it. Any other theme name is left as it is.
  * **Upgrade order.** Upgrade the module with theme editing paused, and let the copy finish (the log line or the file above, for each store) before you deploy a new theme package. A package deployed first leaves the copy nothing to take: to recover, copy the files listed below from the previous release folder, `Themes/{storeId}/release-{id}/`, which is kept until the next deploy, into `SiteBuilder/{storeId}/{theme}/`. The copy is made once, so a change saved in the theme folder by a node still on the earlier version after it is not taken.
  * **A copy that keeps failing.** Every save of the store fails until it is done, and the log names the error. Fix the file it names, or copy the files yourself and add an empty `theme-folder-copied.json`.
  * **Rollback.** An earlier version reads the theme folder only. Before you go back, copy `SiteBuilder/{storeId}/{theme}/` over `Themes/{storeId}/{theme}/`; before you upgrade again, delete `theme-folder-copied.json` so that what was saved in between is copied.

  ```text
  config/settings_data.json         theme settings
  config/brand.json                 logos and favicon
  config/palette.json               light palette
  config/palette.dark.json          dark palette
  config/styles.json                fonts, styles and shadow
  config/template_rules.json        template rules
  templates/*.json                  catalog and page templates
  sections/header-group.json        header
  sections/footer-group.json        footer
  custom-sections/                  custom section types
  catalogs/                         schema catalogs the storefront sent
  snapshots/                        published themes, per language
  ```

The [preview protocol](docs/contracts/preview-protocol.md) and the [theme snapshot](docs/contracts/theme-snapshot.md) describe what passes between the designer, the platform and the storefront; the [history API](docs/contracts/history-api.md) covers version history.

## Documentation

* [Moving from Page Builder to Site Builder](docs/switch-from-page-builder.md) and [Staying on Page Builder for now](docs/stay-on-page-builder.md)
* [Fonts, styles and menus](docs/theme-styles.md)
* [Multilanguage Pages](docs/multilanguage-pages.md)
* [Version history](docs/version-history.md) and [Sites on GitHub](docs/sites-on-github.md)
* [AI Assistant for Site Builder (Virto OZ)](docs/ai-assistant.md)
* Contracts: [preview protocol](docs/contracts/preview-protocol.md), [theme snapshot](docs/contracts/theme-snapshot.md), [history API](docs/contracts/history-api.md)
* [Module installation](https://docs.virtocommerce.org/platform/user-guide/modules-installation/) and [deploying a module from source](https://docs.virtocommerce.org/platform/developer-guide/Tutorials-and-How-tos/Tutorials/deploy-module-from-source-code/)
* [Latest release](https://github.com/VirtoCommerce/vc-module-site-builder/releases/latest)

## License
Copyright (c) Virto Solutions LTD. All rights reserved.

Licensed under the Virto Commerce Open Software License (the "License"); you may not use this file except in compliance with the License. You may obtain a copy of the License at

http://virtocommerce.com/opensourcelicense

Unless required by applicable law or agreed to in writing, software distributed under the License is distributed on an "AS IS" BASIS, WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
