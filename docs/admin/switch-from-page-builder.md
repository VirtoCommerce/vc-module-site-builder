# Moving from Page Builder to Site Builder

Move a platform that runs Page Builder ([vc-module-pagebuilder](https://github.com/VirtoCommerce/vc-module-pagebuilder)) to Site Builder, which replaces it. The steps involve the platform administrator, the storefront developer, and a content manager who checks the pages afterwards. Not ready to move yet: [Stay on Page Builder](stay-on-page-builder.md).

## What carries over

| | |
|---|---|
| **Pages** | Stay. Site Builder uses Page Builder's database tables as they are, so every page, draft and published version is there after the switch. |
| **Roles** | Keep working: the permissions are the same `builder:*` ones. |
| **Settings** saved in the back office | Copied once, on the first start of Site Builder. |
| **Page headings and breadcrumbs** | Moved to sections by a tool in the back office ([Step 4](#step-4-move-page-headings-and-breadcrumbs-to-sections)). |

The two modules cannot be installed together: the platform refuses to load Site Builder next to Page Builder.

## Before you start

* **Platform** 3.1112.0 or later.
* **A backup** of the platform database and of the content storage ([Backup](backup.md)).
* **Permissions**: installing modules needs a platform administrator. Moving page headings needs `builder:update` and `builder:publish`, and `builder:read` in the store.
* **A quiet moment.** Moving page headings changes published pages in place, so customers see the change at once. Ask editors not to edit pages while it runs.
* **A look at [Only if it applies to you](#only-if-it-applies-to-you).** Most platforms need none of it, but a platform that needs one of those changes needs it at the step named there.

## Step 1. Update the storefront

Update every storefront that shows the store to vc-frontend 2.64.0 or later. A fork of vc-frontend merges it: see [If your storefront is a fork](#if-your-storefront-is-a-fork-of-vc-frontend).

vc-frontend 2.64.0 has what Site Builder needs: it reads the published theme from the platform, answers the designer's preview, and has the **Breadcrumbs** and **Page heading** sections that Step 4 needs. If several storefronts show one store (for example, one deployment per region), update all of them: one that is not updated shows pages without headings or breadcrumbs after Step 4.

The updated storefront can go live before the platform changes: until the store has a Site Builder theme, it looks and works as before.

## Step 2. Replace the module

1. In the back office, open **Modules**, uninstall **Page Builder**, and install **Site Builder**.
2. Restart the platform.

On its first start, Site Builder copies Page Builder's settings to its own names in a background job: the global settings `StoreUrl`, `StorePreviewPath` and `OzAgentUrl`; each store's `PreviewUserIds`, `GitContentEnabled` and `GitContentRepository`; and the saved GitHub App connection. A setting that already has a Site Builder value keeps it. The copy runs once.

## Step 3. Open the designer once in each store

Open the store in the Admin Shell: **Sites**, the store, the **Pages** tab, and open any page. The designer loads the storefront in its preview and saves the list of sections the storefront offers. Step 4 relies on that list, so do this after the storefront update.

## Step 4. Move page headings and breadcrumbs to sections

Page Builder keeps a page's heading (H1) and its breadcrumbs in the page settings: **Page Header / H1** and **Hide Breadcrumbs**. Site Builder makes them sections, **Page heading** and **Breadcrumbs**, that an editor places and edits like any other section. Once the store has a Site Builder theme, the storefront draws breadcrumbs only from a section, so a page that is not moved loses them.

The **Move page settings** tool moves the old settings to the new sections, so that every page looks the same before and after. It runs in the Admin Shell, one store at a time, in a background job.

1. Open **Sites**, the store, the **Pages** tab. A banner above the page list offers to check the pages; **Move page settings** in the banner or in the page list's toolbar opens the tool.
2. Click **Check**. The check changes nothing: it reads every page and reports what a move would do to it, with totals for **Will change**, **Published pages among them**, **Unchanged**, **Skipped** and **Failed**. Use the filter to see the pages that will change or were skipped, and why.
3. Fix what you can among the skipped pages (see the table below) and check again.
4. Click **Move pages** and confirm. The confirmation says how many published pages will change for customers right away. You can close the panel: the run goes on, and the panel shows its progress when you come back.
5. When it says *"The pages are moved."*, open a few of them on the storefront and in the designer. A moved page has a **Breadcrumbs** section and a **Page heading** section at the top.

The move changes both the draft and the published version of every database page, each from its own content, so nothing has to be published again. It also changes pages and blog articles stored as files. For a store whose pages are kept in the repository the platform created on GitHub, each change is committed to the base branch and the live copy is updated.

A page with no name gets its heading as its name, because the storefront names such a page by its heading.

Scripts can run the tool through `api/site-builder/page-settings-migration`: `GET` for the state, `GET …/documents` for the report, `POST` to check (`dryRun=true`) or move, `POST …/rollback` to roll back.

### What the move leaves as it is

| Reason in the report | What to do |
|---|---|
| An editor has an unpublished draft of this page. | Publish or discard the draft, then check again. |
| The page has changes in the repository that are not live yet. | Publish the page, then check again. |
| The page was edited during the run. | Check again: the next move picks it up. |
| The page is in a repository connected by hand, which its own CI deploys. | The tool does not change such pages. Move the heading and breadcrumbs in that repository yourself. |
| The store keeps its pages in git, and its repository can't be used now. | Check the GitHub connection, then check again. |
| The page has no content, its content is not valid JSON, or the heading in the page settings is not text. | Open the page in the designer and fix it, or leave it. |

Archived versions are not moved, and the report does not list them, nor pages that exist only on an editor's branch. The theme file `content/templates/product.json` is not moved either: the storefront has not read it since vc-frontend 2.10.0. If you want that product template, rebuild it in the designer.

### Rolling back the move

**Roll back** restores the pages of every move since the last rollback from a backup the tool made before it changed them. The confirmation lists how many documents it restores, how many published pages change for customers, and how many it leaves as they are. A page edited after the move, or one whose page group moved to another store, is left as it is and reported. A rollback that failed or was interrupted can be run again.

### After the move

* New pages start with a **Breadcrumbs** section: a blank page made with **New page**, a new language version made without a copy, and a page an AI agent creates.
* A copy, an import or a version restored from history keeps the settings of its source. If such a page comes from before the move, it shows no heading or breadcrumbs on the storefront: run the move again.
* Pages stored as files, and pages created before the designer saved the storefront's sections, are not created with the new sections. Run the move right after the update, and again if such pages appear.

How long it takes: on a test platform with PostgreSQL, a move of 3,000 pages took 2.5 minutes, and its rollback under 3 minutes.

## Step 5. Check the storefront

* Open a few moved pages on every storefront that shows the store: each has its heading and breadcrumbs as before.
* In the designer, edit a page, **Save** it and check the draft in the preview, then **Publish** it.

## Only if it applies to you

Each of these concerns some platforms only. If the first line of a part does not describe yours, skip it.

### The storefront has `site_builder_enabled` set to `false`

`client-app/config/settings_data.json` of the storefront has `"site_builder_enabled": true` by default from vc-frontend 2.64.0. If you set it to `false` earlier, set it back to `true` in Step 1. With it off, the designer says *"This storefront does not support the new Site Builder designer"*.

### The storefront forbids being shown in a frame

The designer shows the storefront in a frame, as Page Builder's designer did, so a storefront that worked with Page Builder needs nothing here. To check the storefront's headers and allow the platform: [Set up the preview](setup.md#set-up-the-preview).

### The log says the configuration forces Page Builder settings

After Step 2, the platform log may say *"The configuration forces Page Builder settings, which do not apply to Site Builder: …"*, followed by each key and the key to rename it to. These are settings forced in configuration under `VirtoCommerce:Settings:Override`, which the back office shows as read-only; values saved in the back office are copied for you in Step 2 and are not concerned. The platform finds them by the setting's name, and Site Builder's settings have names of their own, so these values are not applied until you rename the keys:

| Old setting name | New setting name |
|---|---|
| `VirtoCommerce.PageBuilderModule.General.StoreUrl` | `SiteBuilder.General.StoreUrl` |
| `VirtoCommerce.PageBuilderModule.General.StorePreviewPath` | `SiteBuilder.General.StorePreviewPath` |
| `VirtoCommerce.PageBuilderModule.General.OzAgentUrl` | `SiteBuilder.General.OzAgentUrl` |
| `VirtoCommerce.PageBuilderModule.Store.PreviewUserIds` | `SiteBuilder.Store.PreviewUserIds` |
| `VirtoCommerce.PageBuilderModule.Store.GitContentEnabled` | `SiteBuilder.Store.GitContentEnabled` |
| `VirtoCommerce.PageBuilderModule.Store.GitContentRepository` | `SiteBuilder.Store.GitContentRepository` |

For example, `VirtoCommerce:Settings:Override:CurrentValue:Global:VirtoCommerce.PageBuilderModule.General.StoreUrl` becomes `VirtoCommerce:Settings:Override:CurrentValue:Global:SiteBuilder.General.StoreUrl`. The warning finds a key in either form, with dots or with underscores as Virto Cloud writes them. The keys are in the platform's `appsettings.json`, its environment variables, or the secret store they come from (Azure App Service configuration, Kubernetes secrets, Azure Key Vault): whoever deploys the platform renames them. To avoid a gap, rename them together with Step 2.

### The log warns about Page Builder's configuration names

After Step 2, the platform log may say *"Site Builder read Page Builder's configuration, whose names are deprecated: …"*, followed by each old name and the name to rename it to. Nothing is broken: Site Builder still reads these names. Rename them when convenient, before a future version stops reading them; they are in the same places as above.

| Old name | New name | Who has it |
|---|---|---|
| `PageBuilder:GitContent` (environment variables `PageBuilder__GitContent__…`) | `SiteBuilder:GitContent` (`SiteBuilder__GitContent__…`) | Stores whose pages are kept on GitHub: the GitHub App id and key, the organization, the repositories |
| `PageBuilder:ThemeSnapshot` (`PageBuilder__ThemeSnapshot__…`) | `SiteBuilder:ThemeSnapshot` (`SiteBuilder__ThemeSnapshot__…`) | Platforms that changed the theme cache time or size limits |
| Connection string `VirtoCommerce.PageBuilderModule` (`ConnectionStrings__VirtoCommerce.PageBuilderModule`) | `VirtoCommerce.SiteBuilder` | Platforms that keep Page Builder's tables in a database of their own |

### The file extensions whitelist lists extensions

Add `.json-draft` and the extensions of the store's images and fonts, as [Install](setup.md#install) describes.

### Pages stored as files live in the theme folder

Site Builder looks for pages stored as files in `Pages/{storeId}/` of the content storage. If yours live in the theme's `content/pages` folder, map the Content module's `pages` path there, as [Pages stored as files](setup.md#pages-stored-as-files) shows.

### The log says the GitHub App connection could not be copied

This happens when the server's data protection keys were not kept between deployments. Connect the GitHub App again: in the Admin Shell, on the Sites panel, click the **History on** or **Set up history** widget, then **Set up again**, as [Connect GitHub](github.md#set-it-up-in-one-click) describes.

## What to tell editors

* Where the designer is, and how to make a page: [Getting started](../editor/getting-started.md).
* A page's heading and breadcrumbs are the **Page heading** and **Breadcrumbs** sections, not page settings.
* **Save** keeps a draft that the preview shows, and **Publish** puts it live. The theme is published as a whole, with **Publish theme** ([Theme](../editor/theme.md#publish-the-theme)).
* Version history needs the platform connected to GitHub ([Connect GitHub](github.md)).

## If your storefront is a fork of vc-frontend

A fork needs the same storefront changes as vc-frontend 2.64.0: the theme snapshot, preview protocol 2, and the **Breadcrumbs** and **Page heading** sections. Merge upstream vc-frontend 2.64.0 or later into the fork. The [vc-frontend plugin of the ai-tools marketplace](https://github.com/VirtoCommerce/ai-tools/tree/main/plugins/vc-frontend) has a `merge-upstream` skill that does the merge and then looks for upstream fixes the fork misses because it renders its own component.

The merge brings these breaking changes for forks:

* The page types `IPageTemplate` and `IPageContent` become `IThemePageDocument` and `IThemeItem` from `@/core/theme-snapshot`, with loosely typed fields: code that reads them narrows the value first. Every block needs a `type`, so a fork's own `config/product-default.json` and `config/product_b2c.json` need `"type"` on every block.
* `getBlockType` (`plugins/builder-preview/block-mapping.ts`) is removed; `getBuilderOrigin` moved to `@/core/theme-snapshot`; `isPreviewMode` is not exported: use `isDesignerPreview()`.
* The palette in `#vc-theme-variables` is set through the CSSOM, so the element's `textContent` is empty. Code that copies the page's styles as HTML, such as a print window, takes the palette from `getThemeVariablesCss()`.
* The product page's B2C layout comes from `variationsLayout` on the template's `product-info` section. A fork's own `config/product_b2c.json` needs `"variationsLayout": "b2c"`, or its B2C products show variations as B2B.

A fork's own components are not editable in the designer until they are sections. A section is a Vue component registered in the storefront and a JSON schema the designer reads: see [Schemas](../developer/schemas.md) and [Create a section](../developer/create-section.md).

## Going back to Page Builder

If you need to go back:

1. **Roll back** the page move in each store first, so that pages get their heading and breadcrumbs back in the page settings Page Builder reads.
2. In **Modules**, uninstall Site Builder and install Page Builder, and restart the platform.
3. Set `"site_builder_enabled": false` in the storefront's `client-app/config/settings_data.json`.

Site Builder keeps its own settings: if you switch to it again later, it uses them and does not copy Page Builder's again.

## Troubleshooting

| What you see | Why, and what to do |
|---|---|
| The designer says *"This storefront does not support the new Site Builder designer"*. | The storefront in the preview is older than 2.64.0, or `site_builder_enabled` is off there ([Step 1](#step-1-update-the-storefront)). The preview address is the global setting `SiteBuilder.General.StoreUrl`, or else the store's secure URL, or else its URL. |
| The preview stays blank, and the browser console says the page refused to be framed. | The storefront's `Content-Security-Policy` or `X-Frame-Options` forbids the platform's site: allow it ([Set up the preview](setup.md#set-up-the-preview)). |
| **Check** says the storefront does not have the sections yet. | Update every storefront that shows the store, open the designer once ([Step 3](#step-3-open-the-designer-once-in-each-store)), then check again. |
| Every theme draft save fails. | Add `.json-draft` to the file extensions whitelist ([whitelist](#the-file-extensions-whitelist-lists-extensions)). |
| Version history or publishing through GitHub stopped working. | The GitHub App connection could not be copied: the platform log names the setting. Connect the GitHub App again ([The log says the GitHub App connection could not be copied](#the-log-says-the-github-app-connection-could-not-be-copied)). |
| A setting forced in configuration doesn't apply. | Rename its key from the Page Builder name to the Site Builder name ([forced settings](#the-log-says-the-configuration-forces-page-builder-settings)). |
| A page shows no heading or breadcrumbs. | It was restored, copied or imported from before the move, or skipped by it: run **Check** and **Move pages** again. |


<br>
<br>
********

<div style="display: flex; justify-content: space-between;">
    <a href="../ai-agents">← AI agents </a>
    <a href="../stay-on-page-builder">Stay on Page Builder →</a>
</div>
