# AI Agents

Set up AI agents, such as Claude or ChatGPT, to work on a store's pages, templates and theme through the MCP module, and know what each tool may do.

The module adds a Site Builder toolset to the back-office MCP endpoint of the [MCP module](https://github.com/VirtoCommerce/vc-module-mcp), `/admin/mcp`. It is for two kinds of work:

* **The content author**, a marketer or content manager: landing pages, content pages, translations, SEO, and who sees a page.
* **The site designer**, who owns how the site looks: product, category and page templates, the rules that choose a template, header, footer, brand, palette and styles.

They ask an AI agent (Claude, ChatGPT, VS Code or any MCP client) in plain words, and the agent works through the same checks as the designer: the store access of the user, page and theme validation, drafts and version history. Customers see nothing an agent publishes until a second person approves it.

## Features

- **Orientation.** One call tells what a store's site holds: pages by status and language, what waits for publication, recent changes with who made them, translation coverage, the theme's drafts, and whether history and the schema catalog are available.
- **Pages from a request.** Create a landing page with its sections, or as a copy of another page; edit sections, blocks, texts, SEO and layout of a draft; place and detach Shared Components.
- **Languages.** Turn a landing page into a Multilanguage Page, link and unlink language versions, create the missing ones and fill them with translations bound to the version of the source they were made from.
- **Content gaps.** Missing and outdated translations and pages without an SEO title or description, as findings with evidence and a fix.
- **Bulk changes.** One change of a section on every page that matches a filter, and translations of many pages, run as background jobs.
- **Templates and theme.** Create, edit and delete templates, reorder, enable and disable template rules, edit the header, footer and brand, generate the light and dark palette from brand colors with a contrast check, and change the menus that the header and footer name.
- **Files.** Upload a logo, a favicon, a picture or a font file to the store's asset library from the user's computer (a file on the web is downloaded first, with the user's approval), and use its link in the theme or a page. A file is checked by its content and never written over another one.
- **Before publishing.** What a publication would put live, who changed each part, what would refuse it, and who would see it, from the dry run of the publication itself.
- **Safe changes.** Every change has a dry run. Publishing a page or the theme, and changing what a published page or a menu shows or who sees a page, wait for a second person's approval. Restoring a version and discarding a draft ask the user to confirm.

## Quick setup

To try the toolset with Claude Code, Claude Desktop or claude.ai and one administrator account:

1. **Install the modules** in **Modules** of the back office: Site Builder, the [MCP module](https://github.com/VirtoCommerce/vc-module-mcp) and Background Jobs (`VirtoCommerce.BackgroundJobs`). Background Jobs runs the bulk tools, `update_sections_bulk` and `set_translations`; without it they answer that jobs are not available and change nothing. Without the MCP module, Site Builder serves no tools.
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

## Production setup

**Roles.** Give the content author and the site designer roles with the permissions their work needs. Every tool needs `builder:read` in the store it works in. `builder:read` and `builder:shared-components:read` may be limited to some stores (**Only for selected stores**); the agent then reads and changes those stores only, as in the designer.

| Permission | Gives |
| --- | --- |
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
| `mcp:approve` | Approving publications and changes of published pages in **Agent approvals** |

**Approvers.** Give `mcp:approve` to another role than the people who ask for changes, and keep `MCP.Approval.AllowSelfApproval` off.

**Other agents.** ChatGPT, VS Code and other agents that do not register themselves need an OAuth application in **Security → OAuth applications**, as the MCP module's [Set up the platform for agents](https://github.com/VirtoCommerce/vc-module-mcp#set-up-the-platform-for-agents) describes; their users enter its client id. [Connect an AI agent](https://github.com/VirtoCommerce/vc-module-mcp#connect-an-ai-agent) has the steps for each agent.

## Tools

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

## Theme styles, menus and files

* **Styles.** `edit_theme_draft` with the part `styles`, `dryRun` and nothing else returns the current values and `style_token_types`: every token the storefront takes, with its type and its level: `basic`, for everyday use, or `advanced`, mostly for agents. `fonts` replaces the whole font list; a token set to `null` gives the storefront's own value back. An unknown token, or a value not of its type, is refused with the rule it breaks; the types are in the [theme snapshot](../developer/contracts/theme-snapshot.md).
* **Font files.** A font of `source: "file"` names `.woff2`, `.woff`, `.ttf` or `.otf` files of the asset library. The agent puts one there with `upload_asset`, then names the `url` it answers in `files`.
* **Menus.** `change_link_lists` creates and changes link lists, all lists of a menu in one call, so that they wait for one approval. The links replace the whole list, so the agent reads it first with `search_link_lists`. The dry run returns `expected_versions`; the call is sent with them unchanged, and is refused if a list changed since the dry run. Sub-links left out stay as they are; an empty list clears them. A link that runs script or carries a `data:` document is refused; whether a page exists at an address is not checked. A new list shows nowhere until a header or footer setting names it.
* **Files from the computer.** `upload_asset` takes the file's bytes in base64 as `file`, which a model cannot type for a real file. In Claude Code, the [file hook](../../samples/claude-code-file-hook/README.md) lets the agent name a file of the user's computer as `file_path` instead. The hook reads only images and fonts, asks the user before it sends a file, naming it with its type, size and store, and sends none where it cannot ask (its README lists the permission modes). A file on the web is saved on the computer first, by a download the user approves (such as `curl -o`), and given as `file_path`: the platform and the hook download nothing.
* **Size of a call.** A call is limited by the platform's `MCP:MaxRequestBodySize`. Every answer of `upload_asset` gives that limit as `max_request_bytes`, and the largest file a call carries as `max_file_bytes`.

## Prompts and resources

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

## What agents cannot do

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


<br>
<br>
********

<div style="display: flex; justify-content: space-between;">
    <a href="../github">← Connect GitHub </a>
    <a href="../switch-from-page-builder">Move from Page Builder →</a>
</div>
