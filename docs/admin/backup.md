# Backup

What the platform export holds of Site Builder, and what to back up besides it.

## Export and import

1. In the back office, open **Settings → Platform → Export** (or **Import**).
1. Select **Site Builder**, and run it.

* The export holds the database pages with every version (Draft, Published, Archived) and their content, the Multilanguage Pages and the shared components.
* Import keeps the exported ids and overwrites existing pages with the same ids.
* Import restores the Multilanguage Pages before the pages, whatever their order in the file, and every page keeps its link to its Multilanguage Page. A language version whose Multilanguage Page is not in the target is imported as a Landing Page.

## Back up the content storage

Pages stored as files and the theme live in the content storage, and in GitHub when a store uses it, so they are not in the export.

* Back up Site Builder's own root of the content storage, `SiteBuilder/` by default ([Theme storage](../developer/theme-storage.md)), together with the `Themes` and `Pages` folders.
* The Content module's export with binary data takes the `Themes` and `Pages` folders only, not Site Builder's root.


<br>
<br>
********

<div style="display: flex; justify-content: space-between;">
    <a href="../stay-on-page-builder">← Stay on Page Builder </a>
    <span></span>
</div>
