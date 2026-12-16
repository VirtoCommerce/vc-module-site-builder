# Moving from Page Builder to Site Builder

Move a platform from Page Builder ([vc-module-pagebuilder](https://github.com/VirtoCommerce/vc-module-pagebuilder)) to Site Builder, which replaces it. The platform administrator, the storefront developer, and a content manager who checks the pages afterwards each have a part. Not ready to move yet: [Stay on Page Builder](stay-on-page-builder.md).

## What carries over

* **Pages** stay. Site Builder uses Page Builder's database tables as they are, so every page, draft and published version is there after the switch.
* **Roles** keep working: the permissions are the same `builder:*` ones.
* **Settings** saved in the back office are copied once, on Site Builder's first start.
* **Page headings and breadcrumbs** move to sections, with a tool in the back office ([Step 4](#step-4-move-page-headings-and-breadcrumbs-to-sections)).

The two modules can't be installed together. The platform refuses to load Site Builder next to Page Builder.

## Before you start

* **The platform version** that the [requirements](admin/setup.md#requirements) name.
* **A backup** of the platform database and of the content storage ([Backup](admin/backup.md)).
* **Permissions**: installing modules needs a platform administrator. Moving page headings needs `builder:update` and `builder:publish`, and `builder:read` in the store.
* **A quiet moment.** Moving page headings changes published pages in place, so customers see the change at once. Ask editors not to edit pages while it runs.
* **A look at [Only if it applies to you](#only-if-it-applies-to-you).** Most platforms need none of it. A part that applies names the step where you need it.

## Step 1. Update the storefront

Update every storefront that shows the store to vc-frontend 2.64.0 or later. A fork of vc-frontend merges it: see [If your storefront is a fork](#if-your-storefront-is-a-fork-of-vc-frontend).

vc-frontend 2.64.0 has what Site Builder needs. It reads the published theme from the platform, answers the designer's preview, and has the **Breadcrumbs** and **Page heading** sections that Step 4 needs.

If several storefronts show one store (for example, one deployment per region), update all of them. A storefront that is not updated shows pages without headings or breadcrumbs after Step 4.

The updated storefront can go live before the platform changes. Until the store has a Site Builder theme, it looks and works as before.

## Step 2. Replace the module

1. In the back office, open **Modules**, uninstall **Page Builder**, and install **Site Builder**.
2. Restart the platform.

On its first start, Site Builder copies Page Builder's settings to its own names, once, in a background job:

* the global settings `StoreUrl`, `StorePreviewPath` and `OzAgentUrl`;
* each store's `PreviewUserIds`, `GitContentEnabled` and `GitContentRepository`;
* the saved GitHub App connection.

A setting that already has a Site Builder value keeps it.

## Step 3. Open the designer once in each store

In the Admin Shell, open **Sites**, the store, the **Pages** tab, and any page. The designer loads the storefront in its preview and saves the list of sections the storefront offers. Step 4 relies on that list, so do this after the storefront update.

## Step 4. Move page headings and breadcrumbs to sections

Page Builder keeps a page's heading (H1) and breadcrumbs in the page settings **Page Header / H1** and **Hide Breadcrumbs**. In Site Builder they are sections, **Page heading** and **Breadcrumbs**, that an editor places and edits like any other section. Once the store has a Site Builder theme, the storefront draws breadcrumbs only from a section, so a page that is not moved loses them.

The **Move page settings** tool moves the old settings into the sections, so every page looks the same before and after. It runs in the Admin Shell, one store at a time, as a background job.

1. Open **Sites**, the store, the **Pages** tab. A banner above the page list offers to check the pages. **Move page settings**, in the banner or in the page list's toolbar, opens the tool.
2. Click **Check**. The check changes nothing. It reads every page and reports what a move would do to it, with a total for each outcome. Use the filter to see the pages that will change or were skipped, and why.
3. Fix what you can among the skipped pages ([table below](#what-the-move-leaves-as-it-is)) and check again.
4. Click **Move pages** and confirm. The confirmation says how many published pages will change for customers right away. You can close the panel: the run goes on, and the panel shows its progress when you come back.
5. When the tool reports that the pages are moved, open a few of them on the storefront and in the designer. A moved page has a **Breadcrumbs** section and a **Page heading** section at the top.

The move changes both the draft and the published version of every database page, each from its own content, so nothing has to be published again. It also changes pages and blog articles stored as files. If the store keeps its pages in the repository the platform created on GitHub, each change is committed to the base branch and the live copy is updated.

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

The move skips archived versions. The report lists neither them nor pages that exist only on an editor's branch. The move also skips the theme file `content/templates/product.json`, which the storefront has not read since vc-frontend 2.10.0. If you want that product template, rebuild it in the designer.

### Rolling back the move

**Roll back** restores the pages of every move since the last rollback, from a backup the tool made before it changed them. The confirmation lists how many documents it restores, how many published pages change for customers, and how many it leaves as they are. It leaves a page as it is, and reports it, when the page was edited after the move or its page group moved to another store. You can run a rollback that failed or was interrupted again.

### After the move

* Pages start with a **Breadcrumbs** section when they are made as a blank page with **New page**, as a language version without a copy, or by an AI agent.
* A copy, an import or a version restored from history keeps the settings of its source. If the source is from before the move, the page shows no heading or breadcrumbs on the storefront: run the move again.
* Pages stored as files, and pages created before the designer saved the storefront's sections, don't get the sections when created. Run the move right after the update, and again if such pages appear.

How long it takes: on a test platform, a move of a few thousand pages took minutes, and so did its rollback.

## Step 5. Check the storefront

* Open a few moved pages on every storefront that shows the store. Each has its heading and breadcrumbs as before.
* In the designer, edit a page, **Save** it and check the draft in the preview, then **Publish** it.

## Only if it applies to you

Each part below applies to some platforms only. Its heading names the case. Skip the parts whose heading doesn't describe your platform.

### The storefront has `site_builder_enabled` set to `false`

If you set `site_builder_enabled` to `false` in the storefront's `client-app/config/settings_data.json`, set it back to `true` in Step 1 ([Site Builder switch](schemas.md#site-builder-switch)). With it off, the designer says the storefront doesn't support it.

### The storefront forbids being shown in a frame

The designer shows the storefront in a frame, as Page Builder's designer did, so a storefront that worked with Page Builder needs nothing here. To check the storefront's headers and allow the platform, see [Set up the preview](admin/setup.md#set-up-the-preview).

### The log says the configuration forces Page Builder settings

After Step 2, the platform log may say *"The configuration forces Page Builder settings, which do not apply to Site Builder: …"*, followed by each key and the key to rename it to.

These are settings forced in configuration under `VirtoCommerce:Settings:Override`, which the back office shows as read-only. Values saved in the back office are not concerned: Step 2 copies them for you. The platform finds a forced value by the setting's name, and Site Builder's settings have names of their own, so these values don't apply until you rename the keys:

| Page Builder setting name | Site Builder setting name |
|---|---|
| `VirtoCommerce.PageBuilderModule.General.StoreUrl` | `SiteBuilder.General.StoreUrl` |
| `VirtoCommerce.PageBuilderModule.General.StorePreviewPath` | `SiteBuilder.General.StorePreviewPath` |
| `VirtoCommerce.PageBuilderModule.General.OzAgentUrl` | `SiteBuilder.General.OzAgentUrl` |
| `VirtoCommerce.PageBuilderModule.Store.PreviewUserIds` | `SiteBuilder.Store.PreviewUserIds` |
| `VirtoCommerce.PageBuilderModule.Store.GitContentEnabled` | `SiteBuilder.Store.GitContentEnabled` |
| `VirtoCommerce.PageBuilderModule.Store.GitContentRepository` | `SiteBuilder.Store.GitContentRepository` |

For example, `VirtoCommerce:Settings:Override:CurrentValue:Global:VirtoCommerce.PageBuilderModule.General.StoreUrl` becomes `VirtoCommerce:Settings:Override:CurrentValue:Global:SiteBuilder.General.StoreUrl`. The warning finds a key in either form, with dots or with underscores as Virto Cloud writes them.

The keys are in the platform's `appsettings.json`, its environment variables, or the secret store they come from (Azure App Service configuration, Kubernetes secrets, Azure Key Vault). Whoever deploys the platform renames them. To avoid a gap, rename them together with Step 2.

### The log warns about Page Builder's configuration names

After Step 2, the platform log may say *"Site Builder read Page Builder's configuration, whose names are deprecated: …"*, followed by each old name and the name to rename it to. Nothing is broken: Site Builder still reads these names. Rename them when convenient, before a future version stops reading them. They are in the same places as the forced settings above.

| Page Builder name | Site Builder name | Who has it |
|---|---|---|
| `PageBuilder:GitContent` (environment variables `PageBuilder__GitContent__…`) | `SiteBuilder:GitContent` (`SiteBuilder__GitContent__…`) | Stores whose pages are kept on GitHub: the GitHub App id and key, the organization, the repositories |
| `PageBuilder:ThemeSnapshot` (`PageBuilder__ThemeSnapshot__…`) | `SiteBuilder:ThemeSnapshot` (`SiteBuilder__ThemeSnapshot__…`) | Platforms that changed the theme cache time or size limits |
| Connection string `VirtoCommerce.PageBuilderModule` (`ConnectionStrings__VirtoCommerce.PageBuilderModule`) | `VirtoCommerce.SiteBuilder` | Platforms that keep Page Builder's tables in a database of their own |

### The file extensions whitelist lists extensions

Add `.json-draft` and the extensions of the store's images and fonts, as [Install](admin/setup.md#install) describes.

### Pages stored as files live in the theme folder

Site Builder looks for pages stored as files in `Pages/{storeId}/` of the content storage. If yours live in the theme's `content/pages` folder, map the Content module's `pages` path there, as [Pages stored as files](admin/setup.md#pages-stored-as-files) shows.

### The log says the GitHub App connection could not be copied

This happens when the server's data protection keys were not kept between deployments ([Where the App is kept](admin/github.md#where-the-app-is-kept)). Connect the GitHub App again: in the Admin Shell, on the Sites panel, click the **History on** or **Set up history** widget, then **Set up again**, as [Connect GitHub](admin/github.md#set-it-up-in-one-click) describes.

## What to tell editors

* Where the designer is, and how to make a page: [Getting started](editor/getting-started.md).
* A page's heading and breadcrumbs are the **Page heading** and **Breadcrumbs** sections, not page settings.
* **Save** keeps a draft that the preview shows, and **Publish** puts it live. The theme is published as a whole, with **Publish theme** ([Theme](editor/theme.md#publish-the-theme)).
* Version history needs the platform connected to GitHub ([Connect GitHub](admin/github.md)).

## If your storefront is a fork of vc-frontend

A fork needs the same storefront changes as vc-frontend 2.64.0: the theme snapshot, preview protocol 2, and the **Breadcrumbs** and **Page heading** sections. Merge upstream vc-frontend 2.64.0 or later into the fork. The `merge-upstream` skill of the [vc-frontend plugin of the ai-tools marketplace](https://github.com/VirtoCommerce/ai-tools/tree/main/plugins/vc-frontend) does the merge. It then looks for upstream fixes the fork misses because it renders its own component.

The merge brings these breaking changes for forks:

* The page types `IPageTemplate` and `IPageContent` become `IThemePageDocument` and `IThemeItem` from `@/core/theme-snapshot`. Their fields are loosely typed, so code that reads them narrows the value first. Every block needs a `type`, so a fork's own `config/product-default.json` and `config/product_b2c.json` need `"type"` on every block.
* `getBlockType` (`plugins/builder-preview/block-mapping.ts`) is removed, and `getBuilderOrigin` moves to `@/core/theme-snapshot`. `isPreviewMode` is not exported: use `isDesignerPreview()`.
* The palette in `#vc-theme-variables` is set through the CSSOM, so the element's `textContent` is empty. Code that copies the page's styles as HTML, such as a print window, takes the palette from `getThemeVariablesCss()`.
* The product page's B2C layout comes from `variationsLayout` on the template's `product-info` section. A fork's own `config/product_b2c.json` needs `"variationsLayout": "b2c"`, or its B2C products show variations as B2B.

A fork's own components can't be edited in the designer until they are sections. A section is a Vue component registered in the storefront, plus a JSON schema the designer reads. See [Schemas](schemas.md) and [Create a section](create-new-block.md).

## Going back to Page Builder

1. **Roll back** the page move in each store first, so pages get their heading and breadcrumbs back in the page settings Page Builder reads.
2. In **Modules**, uninstall Site Builder, install Page Builder, and restart the platform.
3. Set `"site_builder_enabled": false` in the storefront's `client-app/config/settings_data.json`.

Site Builder keeps its own settings. If you switch to it again later, it uses them and doesn't copy Page Builder's again.

## Troubleshooting

| What you see | Why, and what to do |
|---|---|
| The designer says the storefront doesn't support it. | The storefront in the preview is older than 2.64.0, or `site_builder_enabled` is off there ([Step 1](#step-1-update-the-storefront)). Which storefront the preview shows: [Set up the preview](admin/setup.md#set-up-the-preview). |
| The preview stays blank, and the browser console says the page refused to be framed. | The storefront's `Content-Security-Policy` or `X-Frame-Options` forbids the platform's site. Allow it ([Set up the preview](admin/setup.md#set-up-the-preview)). |
| **Check** says the storefront does not have the sections yet. | Update every storefront that shows the store, open the designer once ([Step 3](#step-3-open-the-designer-once-in-each-store)), then check again. |
| Every theme draft save fails. | Add `.json-draft` to the file extensions whitelist ([whitelist](#the-file-extensions-whitelist-lists-extensions)). |
| Version history or publishing through GitHub stopped working. | The GitHub App connection could not be copied; the platform log names the setting. Connect the GitHub App again ([The log says the GitHub App connection could not be copied](#the-log-says-the-github-app-connection-could-not-be-copied)). |
| A setting forced in configuration doesn't apply. | Rename its key from the Page Builder name to the Site Builder name ([forced settings](#the-log-says-the-configuration-forces-page-builder-settings)). |
| A page shows no heading or breadcrumbs. | It was restored, copied or imported from before the move, or the move skipped it. Run **Check** and **Move pages** again. |


<br>
<br>
********

<div style="display: flex; justify-content: space-between;">
    <a href="../admin/ai-agents">← AI agents </a>
    <a href="../stay-on-page-builder">Stay on Page Builder →</a>
</div>
