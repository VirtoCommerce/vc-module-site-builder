# Theme Storage

Find where Site Builder keeps the theme state that the designer edits and publishes, and how it relates to the storefront's theme package.

## Where the state lives

The theme state is kept in the content storage under Site Builder's own root, `SiteBuilder/{storeId}/{theme}/`, not in the theme folder `Themes/{storeId}/{theme}/`. A storefront deploy installs the theme package in a fresh folder and points the store's theme folder at it. State kept in the theme folder would be lost, and the store would fall back to the package's defaults.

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
design/                           theme design: sources, built CSS, published CSS, the design the store shows, a deleted one to bring back
catalogs/                         schema catalogs the storefront sent
snapshots/                        published themes, per language
```

Site Builder reads the package's own files from the theme folder, such as `config/schemas/`, `config/builder_settings.json` and the Liquid templates in `templates/`.

The package ships `config/settings_data.json` as well, but Site Builder keeps its own copy, taken from the theme folder with the rest of its state. A later package's settings reach the store only when a draft of them is published, as with the brand and the palette. Site Builder reads the package's settings only for the brand of a theme without `config/brand.json`.

## Keep the state elsewhere

Map the `sitebuilder` content type. Site Builder adds the theme name to the path, as it does for `themes`, so leave `_theme` out:

```json
"Content": {
  "PathMappings": {
    "sitebuilder": [ "SiteBuilder", "_storeId" ]
  }
}
```

* Changing the mapping does not move the files: move `SiteBuilder/{storeId}/{theme}/` yourself before you switch.
* A mapping onto the theme folder itself, `[ "Themes", "_storeId" ]`, keeps the state there with nothing to copy. A deploy of the theme package to a fresh folder then loses it.

## Upgrade from state in the theme folder

If a store's theme folder holds state from a module version that kept it there, Site Builder copies that state into its own root the first time it opens the store's theme.

* **How it is copied.** The copy is finished when `theme-folder-copied.json` is in the theme's folder under the root. That file is written after the last file. A copy that stopped before it, on an error or a restart, is made again in full on the next open. The platform log records the copy, and the theme folder keeps its files.
* **Until the copy is finished.** Nothing writes to the root. Every save waits for the copy before it takes the store's theme lock, and a node that finds another node copying waits until it is done. Storefront requests read the theme folder.
* **A theme with no folder yet.** The store's theme has nothing to copy when Site Builder first opens it. Its state is Site Builder's from then on, and a folder deployed later is not copied over it. Any other theme name is left as it is.
* **Upgrade order.** Upgrade the module with theme editing paused. Let the copy finish for each store (the log line or the file above) before you deploy another theme package. A package deployed first leaves the copy nothing to take. To recover, copy the files listed above from the previous release folder, `Themes/{storeId}/release-{id}/`, into `SiteBuilder/{storeId}/{theme}/`. The release folder is kept until the next deploy. The copy is made once, so a change saved in the theme folder afterwards, by a node still on the earlier version, is not taken.
* **A copy that keeps failing.** Every save of the store fails until the copy is done, and the log names the error. Fix the file it names, or copy the files yourself and add an empty `theme-folder-copied.json`.
* **Rollback.** A module version that keeps the state in the theme folder reads only that folder. Before you go back, copy `SiteBuilder/{storeId}/{theme}/` over `Themes/{storeId}/{theme}/`. Before you upgrade again, delete `theme-folder-copied.json` so that what was saved in between is copied.


<br>
<br>
********

<div style="display: flex; justify-content: space-between;">
    <a href="../integration">← Integration </a>
    <span></span>
</div>
