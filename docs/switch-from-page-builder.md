# Moving from Page Builder to Site Builder

Site Builder replaces Page Builder ([vc-module-pagebuilder](https://github.com/VirtoCommerce/vc-module-pagebuilder)). This guide is for the team that runs a Virto Commerce platform with Page Builder and wants to move a store to Site Builder: the platform administrator, the storefront developer, and the content manager who checks the pages afterwards.

## Why move

From the Site Builder release, Page Builder gets fixes only; every new feature goes into Site Builder. What Site Builder does: [README](../README.md#what-it-does).

## What carries over, and what you do by hand

| | |
|---|---|
| **Pages** | Stay. Site Builder uses Page Builder's database tables as they are, so every page, draft and published version is there after the switch. |
| **Roles** | Keep working: the permissions are the same `builder:*` ones. |
| **Settings** | Copied once, on the first start of Site Builder (see [Step 3](#step-3-replace-the-module)). |
| **Configuration** | Old `PageBuilder:*` names keep working but are deprecated: rename them ([Step 2](#step-2-update-the-platform-configuration)). |
| **Page headings and breadcrumbs** | Moved to sections by a tool in the back office ([Step 5](#step-5-move-page-headings-and-breadcrumbs-to-sections)). |
| **Storefront** | Needs an update before the switch ([Step 1](#step-1-update-the-storefront)). A fork of vc-frontend needs an upstream merge ([Forks](#if-your-storefront-is-a-fork-of-vc-frontend)). |

The two modules cannot be installed together: the platform refuses to load Site Builder next to Page Builder.

## Before you start

* **Platform** 3.1096.0 or later.
* **Storefront**: vc-frontend 2.64.0 or later, or a fork merged with it.
* **A backup** of the platform database and of the content storage. The platform's **Export/Import** covers database pages, multilanguage pages and shared components, but not pages stored as files or the theme, so back up the storage as well.
* **Permissions**: installing modules needs a platform administrator. Moving page headings needs `builder:update` and `builder:publish`, and `builder:read` in the store.
* **A quiet moment.** Moving page headings changes published pages in place, so customers see the change at once. Ask editors not to edit pages while it runs.

## Step 1. Update the storefront

Site Builder talks to the storefront in a newer way than Page Builder: it reads the published theme as a snapshot and shows the storefront in its designer through preview protocol 2. vc-frontend 2.64.0 has both, and the two sections the page move needs, **Breadcrumbs** and **Page heading**.

1. Update every storefront that shows the store to vc-frontend 2.64.0 or later. If several storefronts show one store (for example, separate deployments per region), update all of them: one that is not updated shows pages without headings or breadcrumbs after [Step 5](#step-5-move-page-headings-and-breadcrumbs-to-sections).
2. Check `client-app/config/settings_data.json`. It must have:

   ```json
   "site_builder_enabled": true
   ```

   It is `true` by default from 2.64.0. If you set it to `false` earlier, turn it on.
3. Check that the storefront can be shown in a frame on the platform's site. The designer shows the storefront in a frame, as Page Builder's designer did, so a storefront that worked with Page Builder needs nothing here. Otherwise, open the storefront and look at its response headers (the browser's developer tools, **Network**, the first request):
   * **Neither `Content-Security-Policy` with `frame-ancestors` nor `X-Frame-Options`**: nothing to do, framing is allowed.
   * **`Content-Security-Policy` with `frame-ancestors`**: add the platform's address to it, for example `frame-ancestors 'self' https://admin.example.com`.
   * **`X-Frame-Options: DENY` or `SAMEORIGIN`**: remove it and send `frame-ancestors` as above instead. `X-Frame-Options` cannot name another site.

   These headers are set where the storefront is served, not in vc-frontend: the web server (nginx, IIS), the hosting (Azure App Service, Kubernetes ingress) or the CDN in front of it.

The storefront can go live before the platform changes: until the store has a Site Builder theme, it looks and works as before.

## Step 2. Update the platform configuration

Most platforms need nothing here. This step is for a platform whose configuration names Page Builder: its `appsettings.json`, its environment variables, or the secret store they come from (Azure App Service configuration, Kubernetes secrets, Azure Key Vault). Site Builder cannot rewrite that configuration, so a rename is done by whoever deploys the platform.

**How to find out.** After [Step 3](#step-3-replace-the-module), look for this warning in the platform log at startup: *"Site Builder read Page Builder's configuration, whose names are deprecated: …"*. It lists every old name Site Builder still uses. No warning, nothing to rename here. Also search the configuration for `VirtoCommerce.PageBuilderModule.`, which the warning does not cover (see below).

**Names that still work** but are deprecated. Site Builder reads its own name first and falls back to Page Builder's, so nothing breaks if you leave them for now. Rename them before a future version drops the fallback:

| Old name | New name | Who has it |
|---|---|---|
| `PageBuilder:GitContent` (environment variables `PageBuilder__GitContent__…`) | `SiteBuilder:GitContent` (`SiteBuilder__GitContent__…`) | Stores whose pages are kept on GitHub: the GitHub App id and key, the organization, the repositories |
| `PageBuilder:ThemeSnapshot` (`PageBuilder__ThemeSnapshot__…`) | `SiteBuilder:ThemeSnapshot` (`SiteBuilder__ThemeSnapshot__…`) | Platforms that changed the theme cache time or size limits |
| Connection string `VirtoCommerce.PageBuilderModule` (`ConnectionStrings__VirtoCommerce.PageBuilderModule`) | `VirtoCommerce.SiteBuilder` | Platforms that keep Page Builder's tables in a database of their own |

**Names that stop working at once.** Settings forced in configuration under `VirtoCommerce:Settings:Override` are keyed by the setting's name, and Site Builder's settings have new names, so an override under the old name no longer applies after the switch:

| Old setting name | New setting name |
|---|---|
| `VirtoCommerce.PageBuilderModule.General.StoreUrl` | `SiteBuilder.General.StoreUrl` |
| `VirtoCommerce.PageBuilderModule.General.StorePreviewPath` | `SiteBuilder.General.StorePreviewPath` |
| `VirtoCommerce.PageBuilderModule.General.OzAgentUrl` | `SiteBuilder.General.OzAgentUrl` |
| `VirtoCommerce.PageBuilderModule.Store.PreviewUserIds` | `SiteBuilder.Store.PreviewUserIds` |
| `VirtoCommerce.PageBuilderModule.Store.GitContentEnabled` | `SiteBuilder.Store.GitContentEnabled` |
| `VirtoCommerce.PageBuilderModule.Store.GitContentRepository` | `SiteBuilder.Store.GitContentRepository` |

For example, `VirtoCommerce:Settings:Override:CurrentValue:Global:VirtoCommerce.PageBuilderModule.General.StoreUrl` becomes `VirtoCommerce:Settings:Override:CurrentValue:Global:SiteBuilder.General.StoreUrl`. Rename them together with the module switch. Values saved in the back office are not overrides: they are copied for you in Step 3.

Two more platform settings matter for Site Builder:

* **File extensions whitelist** (**Settings › Platform › Security**). Site Builder saves theme drafts as `.json-draft` files. If the whitelist lists any extension, add `.json-draft`, or every theme draft save fails.
* **Pages stored as files.** Site Builder looks for them in `Pages/{storeId}/` of the content storage. If your pages live in the theme's `content/pages` folder, map the Content module's `pages` path there, as described in the [README](../README.md#requirements).

## Step 3. Replace the module

1. In the back office, open **Modules**, uninstall **Page Builder**, and install **Site Builder**.
2. Restart the platform.

On its first start, Site Builder copies Page Builder's settings to its own names in a background job:

* the global settings `StoreUrl`, `StorePreviewPath` and `OzAgentUrl`;
* each store's `PreviewUserIds`, `GitContentEnabled` and `GitContentRepository`;
* the saved GitHub App connection, encrypted again for Site Builder.

A setting that already has a Site Builder value keeps it. The copy runs once.

Then check the platform log. If the server could not decrypt the GitHub App connection (its data protection keys were not kept between deployments), the log has a warning that names the setting: connect the GitHub App again in the store's settings.

## Step 4. Open the designer once in each store

Open the store in the Admin Shell: **Sites**, the store, the **Pages** tab, and open any page. The designer loads the storefront in its preview and saves the list of sections the storefront offers. The page move in the next step relies on that list, so do this after the storefront update and before the move.

If the designer says *"This storefront does not support the new Site Builder designer"*, the storefront that the preview opens is not updated, or `site_builder_enabled` is off there. The preview address is the global setting `SiteBuilder.General.StoreUrl`, or else the store's secure URL, or else its URL.

## Step 5. Move page headings and breadcrumbs to sections

Page Builder keeps a page's heading (H1) and its breadcrumbs in the page settings: **Page Header / H1** and **Hide Breadcrumbs**. Site Builder makes them sections, **Page heading** and **Breadcrumbs**, that an editor places and edits like any other section. Once the store has a Site Builder theme, the storefront draws breadcrumbs only from a section, so a page that is not moved loses them.

The **Move page settings** tool moves the old settings to the new sections, so that every page looks the same before and after. It runs in the Admin Shell, one store at a time, in a background job.

1. Open **Sites**, the store, the **Pages** tab. A banner above the page list offers to check the pages; **Move page settings** in the banner or in the page list's toolbar opens the tool.
2. Click **Check**. The check changes nothing: it reads every page and reports what a move would do to it, with totals for **Will change**, **Published pages among them**, **Unchanged**, **Skipped** and **Failed**. Use the filter to see the pages that will change or were skipped, and why.
3. Fix what you can among the skipped pages (see the table below) and check again.
4. Click **Move pages** and confirm. The confirmation says how many published pages will change for customers right away. You can close the panel: the run goes on, and the panel shows its progress when you come back.
5. When it says *"The pages are moved."*, open a few of them on the storefront and in the designer. A moved page has a **Breadcrumbs** section and a **Page heading** section at the top.

The move changes both the draft and the published version of every database page, each from its own content, so nothing has to be published again. It also changes pages and blog articles stored as files. For a store whose pages are kept in the repository the platform created on GitHub, each change is committed to the base branch and the live copy is updated.

A page with no name gets its heading as its name, because the storefront names such a page by its heading.

### What the move leaves as it is

| Reason in the report | What to do |
|---|---|
| An editor has an unpublished draft of this page. | Publish or discard the draft, then check again. |
| The page has changes in the repository that are not live yet. | Publish the page, then check again. |
| The page was edited during the run. | Check again: the next move picks it up. |
| The page is in a repository connected by hand, which its own CI deploys. | The tool does not change such pages. Move the heading and breadcrumbs in that repository yourself. |
| The store keeps its pages in git, and its repository can't be used now. | Check the GitHub connection, then check again. |
| The page has no content, its content is not valid JSON, or the heading in the page settings is not text. | Open the page in the designer and fix it, or leave it. |

Archived versions are not moved. The theme file `content/templates/product.json` is not moved either: the storefront has not read it since vc-frontend 2.10.0. If you want that product template, rebuild it in the designer.

### Rolling back the move

**Roll back** restores the pages of every move since the last rollback from a backup the tool made before it changed them. The confirmation lists how many documents it restores, how many published pages change for customers, and how many it leaves as they are. A page edited after the move, or one whose page group moved to another store, is left as it is and reported. A rollback that failed or was interrupted can be run again.

### After the move

* New pages start with a **Breadcrumbs** section: a blank page made with **New page**, a new language version made without a copy, and a page an AI agent creates.
* A copy, an import or a version restored from history keeps the settings of its source. If such a page comes from before the move, it shows no heading or breadcrumbs on the storefront: run the move again.
* Pages stored as files, and pages created before the designer saved the storefront's sections, are not created with the new sections. Run the move right after the update, and again if such pages appear.

About speed: on a test platform with PostgreSQL, a move of 3,000 pages took 2.5 minutes, and its rollback under 3 minutes.

## Step 6. Check the storefront

* Open a few moved pages on every storefront that shows the store: each has its heading and breadcrumbs as before.
* In the designer, edit a page, **Save** it and check the draft in the preview, then **Publish** it.
* If editors use **Preview as**, check that each store's preview users are still set: they were copied in Step 3.

## What changes for editors

* **Where the designer is.** In the Admin Shell: **Sites**, a store, the **Pages** tab. **New page** creates a page, and a page in the list opens in the designer. The store's **Site Builder** widget opens the store's page list. In the classic Manager: **Content**, a store, **Pages**, **Add**, **Design page** creates a page stored as a file and opens the designer in a new tab.
* **Page heading and breadcrumbs** are sections now, not page settings.
* **Save and Publish** work as before: **Save** keeps a draft that the preview shows, **Publish** puts it live. The theme is published as a whole, with every theme draft at once.
* **Version history** needs a store connected to GitHub ([Sites on GitHub](sites-on-github.md)). A platform without GitHub has no version history.

## If your storefront is a fork of vc-frontend

A fork needs the same storefront changes as vc-frontend 2.64.0: the theme snapshot, preview protocol 2, and the **Breadcrumbs** and **Page heading** sections. Merge upstream vc-frontend 2.64.0 or later into the fork. The [vc-frontend plugin of the ai-tools marketplace](https://github.com/VirtoCommerce/ai-tools/tree/main/plugins/vc-frontend) has a `merge-upstream` skill that does the merge and then looks for upstream fixes the fork misses because it renders its own component.

The merge brings these breaking changes for forks:

* The page types `IPageTemplate` and `IPageContent` are now `IThemePageDocument` and `IThemeItem` from `@/core/theme-snapshot`, with loosely typed fields: code that reads them narrows the value first. Every block needs a `type`, so a fork's own `config/product-default.json` and `config/product_b2c.json` need `"type"` on every block.
* `getBlockType` (`plugins/builder-preview/block-mapping.ts`) is removed; `getBuilderOrigin` moved to `@/core/theme-snapshot`; `isPreviewMode` is no longer exported: use `isDesignerPreview()`.
* The palette in `#vc-theme-variables` is set through the CSSOM, so the element's `textContent` is empty. Code that copies the page's styles as HTML, such as a print window, takes the palette from `getThemeVariablesCss()`.
* The product page's B2C layout comes from `variationsLayout` on the template's `product-info` section. A fork's own `config/product_b2c.json` needs `"variationsLayout": "b2c"`, or its B2C products show variations as B2B.

A fork's own components are not editable in the designer until they are sections. A section is a Vue component registered in the storefront and a JSON schema the designer reads: see [Schemas](schemas.md) and [Create a new block](create-new-block.md).

## Going back to Page Builder

If you need to go back:

1. **Roll back** the page move in each store first, so that pages get their heading and breadcrumbs back in the page settings Page Builder reads.
2. In **Modules**, uninstall Site Builder and install Page Builder, and restart the platform.
3. Set `"site_builder_enabled": false` in the storefront's `client-app/config/settings_data.json`.

Site Builder keeps its own settings: if you switch to it again later, it uses them and does not copy Page Builder's again.

## Troubleshooting

| What you see | Why, and what to do |
|---|---|
| The designer says *"This storefront does not support the new Site Builder designer"*. | The storefront in the preview is older than 2.64.0, or `site_builder_enabled` is off there. Update it ([Step 1](#step-1-update-the-storefront)). |
| The preview stays blank, and the browser console says the page refused to be framed. | The storefront's `Content-Security-Policy` or `X-Frame-Options` forbids the platform's site: allow it ([Step 1](#step-1-update-the-storefront)). |
| **Check** says the storefront does not have the sections yet. | Update every storefront that shows the store, open the designer once ([Step 4](#step-4-open-the-designer-once-in-each-store)), then check again. |
| Every theme draft save fails. | Add `.json-draft` to the file extensions whitelist ([Step 2](#step-2-update-the-platform-configuration)). |
| Version history or publishing through GitHub stopped working. | The GitHub App connection could not be copied: the platform log names the setting. Connect the GitHub App again. |
| A setting forced in configuration no longer applies. | Rename its key under `VirtoCommerce:Settings:Override` from `VirtoCommerce.PageBuilderModule.…` to `SiteBuilder.…` ([Step 2](#step-2-update-the-platform-configuration)). |
| A page shows no heading or breadcrumbs. | It was restored, copied or imported from before the move, or skipped by it: run **Check** and **Move pages** again. |
