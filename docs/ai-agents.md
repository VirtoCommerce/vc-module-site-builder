# AI Agents

Work on a store's pages, templates and theme from an AI agent, such as Claude or ChatGPT, through the MCP module: how to use it, how to set it up, and what each tool may do.

Site Builder adds its toolset to `/admin/mcp`, the back-office endpoint of the [MCP module](https://github.com/VirtoCommerce/vc-module-mcp). It serves two kinds of work:

* **The content author**, a marketer or content manager: Landing Pages, content pages, translations, SEO, and who sees a page.
* **The site designer**, who owns how the site looks: product, category and page templates, the rules that choose a template, header, footer, brand, palette and styles.

They ask an AI agent (Claude, ChatGPT, VS Code or any MCP client) in plain words. The agent works as the signed-in user, with that user's permissions and stores, and goes through the same checks as the designer: page and theme validation, drafts and version history. The [tools](#tools) list what it can do.

Every change has a dry run. Publishing a page or the theme waits for a second person's approval, and so does changing what a published page or a menu shows, or who sees a page. Customers see nothing an agent publishes until then. Restoring a version, discarding a draft and resetting a design ask the user to confirm.

## Work with an agent

1. Ask your administrator for the connection address. ChatGPT and some other agents also need a client id ([Production setup](#production-setup)).
1. Add the address to your agent and sign in with your back-office account, as step 3 of [Quick setup](#quick-setup) shows.
1. Ask in plain words: *"Make a landing page for the winter sale from this brief"*, *"Which pages have no German translation?"*. Or start from a ready request below.

* When a change waits for approval, ask someone who approves changes ([Production setup](#production-setup)).
* An agent can't take a file from your computer. Upload the file to the store's **Assets Library** first ([Images and files](editor/pages.md#images-and-files)): the agent finds files there.

### Ready requests

An agent that shows a connector's prompts lists these. Claude Code shows them as slash commands, such as `/mcp__virto__weekly_content_review` for a connector named `virto`. Review prompts change nothing and ask before any action.

| Prompt | For | What it does |
| --- | --- | --- |
| `weekly_content_review` | Content author | What waits for publication, what changed this week, what is missing, with a short action list |
| `launch_landing_page` | Content author | From a brief to a Landing Page draft, its preview and its publication check |
| `translate_site` | Content author | Missing and outdated translations of a language, created and translated once you agree |
| `review_template_rules` | Site designer | Which template each kind of page gets, rules that never fire or point nowhere |
| `rebrand_site` | Site designer | Palette from a brand color, logos, fonts and styles, header, footer and their menus, up to the theme's publication check |
| `design_custom_section` | Site designer | From a description to a custom section type, placed on a page and checked for publication |
| `design_theme` | Site designer | A theme design in the storefront's format, started from the storefront's example, saved as a draft and built in the designer |
| `review_theme_release` | Site designer | Every draft the theme's publication would take, who changed it, and what blocks it |
| `review_site_change` | Approver | What a requested change would do, who made it, and what to check before approving |

### What agents cannot do

These stay with people in the back office, on purpose:

- Delete or archive pages, or delete an empty Multilanguage Page. It can't be undone.
- Delete shared components. It takes effect at once on every page.
- Delete link lists. A header or footer may still name them.
- Promote content to the production branch of a store's repository (`builder:promote`).
- Overwrite or delete assets and asset folders, or upload anything but an image or a font file. SVG, documents and scripts stay with the designer.
- Put CSS of their own live unchecked, or load a font from anywhere but Google Fonts and the asset library. A design's SCSS (`edit_theme_design`) and a custom section's CSS (`create_section_type`, `change_section_type`) are theirs to edit. The server checks the section's CSS, and the CSS the designer's preview builds from the SCSS, which is all that customers get of it.
- Connect a store to GitHub, install the GitHub App, or clean up old drafts.
- Preview the storefront as a customer. That stays in the designer ([Preview as](editor/pages.md#the-designer)).
- Check links to deleted products and categories, or section settings against the schemas. `find_content_gaps` says these are not checked, and why.

## Quick setup

To try the toolset with Claude Code, Claude Desktop or claude.ai and one administrator account:

1. **Install the modules** in **Modules** of the back office: Site Builder, the [MCP module](https://github.com/VirtoCommerce/vc-module-mcp) and Background Jobs (`VirtoCommerce.BackgroundJobs`). Without the MCP module, Site Builder serves no tools. Background Jobs runs the bulk tools, `update_sections_bulk` and `set_translations`. Without it, they answer that jobs are not available and change nothing.
2. **Open the endpoint** in `appsettings.json`, then restart the platform. Without `MCP:PublicOrigin`, the endpoint refuses every token with `invalid_token`.

   ```json
   "Authorization": { "Resources": [ "https://<platform>/admin/mcp" ] },
   "MCP": { "PublicOrigin": "https://<platform>" }
   ```

3. **Connect the agent** to `https://<platform>/admin/mcp`, sign in with the back-office account, and allow access. These agents register themselves, so they need no OAuth application.
   - Claude Code: `claude mcp add --transport http virto https://<platform>/admin/mcp`, then `/mcp` → **Authenticate**.
   - Claude Desktop or claude.ai: **Settings → Connectors → Add custom connector** with the endpoint URL.
4. **Let the account approve its own changes**: set the MCP module's setting `MCP.Approval.AllowSelfApproval` to true, and approve publications in **Agent approvals**. An administrator has every permission the tools need.

The agent sees only the tools the user's permissions allow.

## Production setup

**Roles.** Give the content author and the site designer roles with the permissions their work needs. Every tool needs `builder:read` in the store it works in. Store scopes limit the agent as they limit the designer ([Roles and permissions](admin/setup.md#roles-and-permissions)).

| Permission | Gives |
| --- | --- |
| `builder:read` | Every read tool but `list_theme_designs` and `get_theme_design`, the prompts, and the schema and rule-condition resources, in the stores it covers |
| `builder:update` | Editing page drafts, page settings, language links, translations, bulk changes, restoring versions and discarding drafts |
| `builder:create` | `create_page`; with `builder:update`, `convert_page_to_multilanguage` |
| `builder:publish` | `publish_page`, `unpublish_page` and `publish_theme`, as requests for approval |
| `builder:templates` | With `builder:update`: `edit_template`, `delete_template` and `edit_template_rules` |
| `builder:theme` | `list_theme_designs`, `get_theme_design`; with `builder:update`: `edit_theme_draft`, `edit_theme_design`, `create_theme_design`, `choose_theme_design`, `reset_theme_design`, `restore_theme_design`, `create_section_type` and `change_section_type` |
| `builder:shared-components:read`, `:create`, `:update` | `search_shared_components`; with it, `create_shared_component` and `change_shared_component` |
| `platform:asset:read` | `search_assets` |
| `platform:asset:create` | With `builder:update`: `upload_asset` |
| `content:read`, `content:update` | `search_link_lists`, `change_link_lists`: the store's link lists belong to the Content module |
| `platform:setting:read` | The store settings and user groups resources |
| `customer:read` | The organizations resource, granted for every organization |
| `mcp:approve` | Approving publications and changes of published pages in **Agent approvals** |

**Approvers.** Give `mcp:approve` to a different role than the people who ask for changes, and keep `MCP.Approval.AllowSelfApproval` off.

**Other agents.** ChatGPT, VS Code and other agents that don't register themselves need an OAuth application in **Security → OAuth applications**. The MCP module's [Set up the platform for agents](https://github.com/VirtoCommerce/vc-module-mcp#set-up-the-platform-for-agents) describes it, and their users enter its client id. [Connect an AI agent](https://github.com/VirtoCommerce/vc-module-mcp#connect-an-ai-agent) has the steps for each agent.

## Tools

| Layer | Tool | What it does | Permission | Safeguard |
| --- | --- | --- | --- | --- |
| Orientation | `get_site_overview` | Start here: pages, drafts, recent changes, language coverage, theme state with the design the store shows, history, schema catalog and publication flow of a store or of every store you read | `builder:read` | — |
| Search | `search_site_pages` | Pages from the database and, per store and folder, pages stored as files: the list, one page with its sections and version token, or the pages that use a section type | `builder:read` | — |
| Search | `search_templates` | Templates, their drafts, the rules that give them pages, and every rule in order | `builder:read` | — |
| Search | `search_assets` | Images and files of a folder with their public links, and where they are used | `platform:asset:read` | — |
| Search | `search_link_lists` | The store's link lists, the menus that the header and footer name, with their links and sub-links | `content:read` | — |
| Search | `search_shared_components` | Shared components, their content and the pages they are placed on | `builder:shared-components:read` | — |
| Search | `list_versions` | Saved versions of a page or of theme files, from the store's GitHub history; the commits of a page stored as a file in git | `builder:read` | — |
| Analysis | `get_preview` | A storefront link to a draft or a version, and which template and rule a page, product pages or category pages get | `builder:read` | — |
| Analysis | `find_content_gaps` | Missing and outdated translations, pages without SEO title or description | `builder:read` | — |
| Analysis | `get_publish_readiness` | What a page or theme publication would put live, who changed it, what blocks it, who sees it | `builder:read` | — |
| Content | `create_page` | A Landing Page with sections or as a copy, a missing language version, a copy of a Multilanguage Page | `builder:create` | Dry run |
| Content | `edit_page_draft` | Sections, blocks, texts, SEO, layout and shared components of a draft; a database page holds one text per setting, its language versions hold the others | `builder:update` | Dry run, version token |
| Content | `change_page_settings` | Name, language, address, audience and dates | `builder:update` | Approval bound to the reviewed versions, of every language version a Multilanguage Page change reaches; none with `unpublished_only` for a page never published |
| Content | `convert_page_to_multilanguage` | A Landing Page becomes a Multilanguage Page | `builder:create`, `builder:update` | Approval bound to the reviewed versions; none with `unpublished_only` for a page never published |
| Content | `link_page_language`, `unlink_page_language` | A page becomes a language version, or a Landing Page again | `builder:update` | Approval bound to the reviewed versions; none with `unpublished_only` for a page never published |
| Content | `reset_language_overrides` | Language versions take the values of the Multilanguage Page again | `builder:update` | Approval bound to the reviewed versions; none with `unpublished_only` when no version is published |
| Content | `publish_page`, `unpublish_page` | Publish a draft, or take a page off the storefront; in git the requester's own draft branch is shipped | `builder:publish` | Approval bound to the reviewed versions (of a database page: its draft and its settings) and, in git, the draft owner |
| Content | `restore_version` | A saved version of a page or of theme files becomes the draft | `builder:update` and the part's permission | Confirmation, expected versions |
| Content | `discard_draft` | Drop the draft of a page or of a theme file; a theme file or custom section type never published is deleted | `builder:update` and the part's permission | Confirmation, expected versions |
| Bulk | `set_translations` | Translations of many pages, bound to the source version | `builder:update` | Background job, dry run |
| Bulk | `update_sections_bulk` | One change of a section on every page of a filter; the pages are fixed when the job is queued | `builder:update` | Background job, dry run |
| Design | `edit_template` | Create a template as a copy, edit its sections and layout; the main section stays, and only sections the designer offers for the template go in | `builder:update`, `builder:templates` | Dry run, version token |
| Design | `delete_template` | Delete an alternate template in the theme draft; refused while a rule or a page names it, unless the storefront has it built in (`product.b2c`); the live site keeps it until `publish_theme`, and `discard_draft` brings it back | `builder:update`, `builder:templates` | Confirmation (refused by a client that cannot ask), dry run with the references, version token |
| Design | `edit_template_rules` | Add, change, reorder, enable or disable rules; a rule points to an existing template only | `builder:update`, `builder:templates` | Dry run, version token |
| Design | `edit_theme_draft` | Header, footer, brand, the light and dark palettes generated from brand colors with a contrast check, and the [styles](#theme-styles-menus-and-files): fonts (Google Fonts, or files of the asset library), corner radii, content width, spaces, letter case and shadow, from the closed list of tokens the storefront announces. While the store shows an own design, its colors and styles replace the theme's: an edit of the palette or styles warns of it | `builder:update`, `builder:theme` | Dry run, version token |
| Design | `list_theme_designs` | The designs a theme can show: the storefront's built-in ones and the theme's own ones, deleted ones until the next publication; which one the store shows now and once the drafts are published; paged | `builder:read`, `builder:theme` | Read-only |
| Design | `get_theme_design` | The [theme design](#theme-styles-menus-and-files): its files in the storefront's format, their hash, whether its CSS is built from them, what the storefront's version takes and the style tokens its `styles.json` may set (`style_token_types`); without a design read, the storefront's example to start from and, when the theme has designs, the pointer to `list_theme_designs`; the design the store is to show (`choice`) and the storefront's built-in designs (`designs`) | `builder:read`, `builder:theme` | — |
| Design | `edit_theme_design` | Save the theme design's files as a draft, checked for paths, sizes, the name, the presets and the fonts; preset colors below WCAG 2.2 AA contrast are saved with a warning; the designer builds its CSS; or rename the design, or delete it with `delete_design` | `builder:update`, `builder:theme` | Dry run, sources hash |
| Design | `create_theme_design` | A new own design from the storefront's example of a built-in one, or a copy of another own design; what the store shows stays; within the store's limit of designs | `builder:update`, `builder:theme` | Dry run |
| Design | `choose_theme_design` | The design the store shows, a built-in one, an own one or, with an empty `name`, the storefront's default, as a draft; an own one goes live only once the designer has built it from its sources | `builder:update`, `builder:theme` | Dry run |
| Design | `reset_theme_design` | Discard an own design's unpublished changes, as the Theme tab's reset does; its title stays | `builder:update`, `builder:theme` | Confirmation, dry run, sources hash |
| Design | `restore_theme_design` | Bring back an own design deleted since the last theme publication; for one not deleted, answers that nothing changes | `builder:update`, `builder:theme` | Dry run |
| Design | `upload_asset` | One image (JPEG, PNG, GIF, WebP, ICO) or font file (WOFF2, WOFF, TTF, OTF) into the store's asset library, checked by its first bytes; SVG is refused. Answers the file's public link, for the brand, the styles or a section. A different file under a taken name, or under the name of a missing file that a page or a Shared Component names, is kept under that name with a content hash | `builder:update`, `platform:asset:create` | Dry run. Never writes over a file it finds under the name. Changes nothing customers see until a publication names the file, unless the live theme, a page stored as a file or another store's page already names a missing file of that name |
| Design | `change_link_lists` | Creates and changes menus in one call: the links of every list, with one level of sub-links, per language. A list has no draft, so the links show once approved | `content:update` | Approval bound to the reviewed lists |
| Design | `create_section_type` | A custom section type: an HTML template, its CSS and its settings, which pages then place like any section | `builder:update`, `builder:theme` | Dry run with the errors and warnings |
| Design | `change_section_type` | Replace a custom section type; every page that places it changes with it | `builder:update`, `builder:theme` | Dry run with the errors and warnings, version token |
| Design | `publish_theme` | Publish every theme draft; refused when the palette, the header icons or a section's own colors fall below WCAG 2.2 AA contrast, or while the CSS of the own design the store shows is not built from its sources by the store's storefront version; that design's preset, and the palette it hides, are only warned of | `builder:publish` | Approval bound to the reviewed drafts |
| Shared Components | `create_shared_component` | Create a component, not placed anywhere yet | `builder:shared-components:create` | Dry run |
| Shared Components | `change_shared_component` | Change the content or the name; the content changes everywhere the component is placed | `builder:shared-components:update` | Approval bound to the reviewed content when the content changes |

Follow bulk jobs with the MCP module's `get_job_status`. The MCP module audits tool calls, and **Agent tools** switches any of them off.

## Theme styles, menus and files

* **Styles.** Call `edit_theme_draft` with the part `styles`, `dryRun` and nothing else to get the current values and `style_token_types`. That lists every token the storefront takes, with its type and its level: `basic` for everyday use, or `advanced`, mostly for agents. `fonts` replaces the whole font list. A token set to `null` gets the storefront's own value back. An unknown token, or a value not of its type, is refused with the rule it breaks. The types are in the [theme snapshot](contracts/theme-snapshot.md).
* **Font files.** A font with `source: "file"` names `.woff2`, `.woff`, `.ttf` or `.otf` files of the asset library. The agent uploads one with `upload_asset`, then puts the `url` it returns in `files`.
* **Menus.** `change_link_lists` takes all lists of a menu in one call, so they wait for one approval. The links replace the whole list, so the agent reads it first with `search_link_lists`. The dry run returns `expected_versions`. Send the call with them unchanged; it is refused if a list changed since the dry run. Sub-links left out stay as they are, and an empty list clears them. A link that runs script or carries a `data:` document is refused. Whether a page exists at an address is not checked. A list shows nowhere until a header or footer setting names it.
* **Files from the computer.** `upload_asset` takes the file's bytes in base64 as `file`, which a model can't type for a real file. In Claude Code, the [file hook](https://github.com/VirtoCommerce/vc-module-site-builder/tree/dev/samples/claude-code-file-hook) lets the agent pass a file on the user's computer as `file_path` instead. The hook reads only images and fonts. It asks the user before it sends a file, naming its type, size and store, and sends nothing where it can't ask (its README lists the permission modes). To use a file on the web, save it on the computer first with a download the user approves (such as `curl -o`), and pass it as `file_path`. Neither the platform nor the hook downloads anything.
* **Theme design.** A theme keeps several own designs, up to the store's `SiteBuilder.Store.DesignLimit` setting (50 by default); each is one folder of sources in the storefront's format (the [theme snapshot](contracts/theme-snapshot.md#design) lists it), named `sb-` and the slug of its title. The agent lists them with `list_theme_designs`, reads one with `get_theme_design` and its `name`, makes one with `create_theme_design` (from a built-in design or as a copy) or starts from the storefront's example, and saves the whole folder with `edit_theme_design`, passing `sources_hash` as `base_hash`; `title` alone renames a design, an empty `files` is refused. A new design, made or saved, leaves what the store shows as it is: `choose_theme_design` chooses it. The answers name the design to open in the designer to build its CSS, and say when it is not the one the store is to show. `delete_design` deletes the design: `restore_theme_design` brings it back until the theme is published, and nothing does after; one whose sources cannot be read (status `broken`) is not brought back, and the deletion says so; `reset_theme_design` takes all its files back to the published ones, also when only the draft of its sources cannot be read (an empty `base_hash` then). A call that changes the design the store is to show lists it as the change `choice`, but for `restore_theme_design`: a design still chosen is shown again. The server cannot compile the sources: the storefront's preview in the designer builds the CSS and saves it, and `get_publish_readiness` says when it is still to be built. A storefront of another version than the one that built the CSS needs it built again before the theme is published. `publish_theme` refuses an own design chosen whose CSS is missing or older than its sources, naming the design. The store shows the design chosen in the designer's Theme tab or with `choose_theme_design`, a built-in one or an own one; without a choice, the storefront's default; `list_theme_designs` says which. An empty `name` in `choose_theme_design` takes the choice back to that default, also when the storefront no longer has the built-in design chosen and `publish_theme` refuses it.
* **Size of a call.** The platform's `MCP:MaxRequestBodySize` limits a call. Every `upload_asset` answer gives that limit as `max_request_bytes`, and the largest file a call can carry as `max_file_bytes`.

## Resources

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


<br>
<br>
********

<div style="display: flex; justify-content: space-between;">
    <a href="../admin/github">← Connect GitHub </a>
    <a href="../switch-from-page-builder">Move from Page Builder →</a>
</div>
