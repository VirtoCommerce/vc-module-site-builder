# History on GitHub

See how Site Builder records the versions of pages, templates and the theme in a site's GitHub repository. Connecting the platform: [Connect GitHub](../admin/github.md). Using the history: [History](../editor/history.md).

## What is stored where

- **Pages in a site's page list** stay in the platform's database, which the storefront is served from. Each save, publish, restore and discard is also committed to the site repository's base branch as `database-pages/{groupId}.json`, giving one linear history per page. The published version is the newest commit whose file matches the published content byte for byte, so nothing else has to record it.
- **Theme files** (product, category and page templates, the template rules, the header and footer groups, the theme settings) stay in the theme storage. As with database pages, each save, restore and discard is also committed to the base branch, as `theme/{path}` (such as `theme/default/templates/product.json`), with the bytes the storage holds. Publishing moves the saved draft live byte for byte, so the published version is the newest commit holding the live file's content.
- **Pages stored as files** live in the repository entirely. A save is a commit on the editor's work branch, and publishing merges it into the base branch. The platform then writes the published page to the live storage itself, so the repositories need no CI.

Recording a database page or a theme file is best effort. A GitHub outage costs the history an entry, never the editor a save, and the platform logs a warning.

## One version per Save

A designer Save writes the page or template, its rules, the header, the footer, the brand and the palettes as drafts, in one request. The history records it as one commit holding every file it changed, with a `VC-Save: {id}` trailer naming the save. A restore and a theme publication are one commit each as well.

The **Version history** panel lists the commits that changed any of the files shown. Restoring one brings back what it changed as drafts, and **Publish** puts them live. The [history API](../contracts/history-api.md) names a version by an opaque `versionId`.

## Endpoints

Pages and theme files: [History API](../contracts/history-api.md). Pages stored as files have their own:

| Endpoint | What it does |
|---|---|
| `GET api/site-builder/git/history?storeId&path&type&take&after` | The page's versions, published and not |
| `POST api/site-builder/git/restore-version?storeId&path&type&sha` | Writes the version's content to the caller's work branch |
| `GET api/site-builder/git/preview?storeId&path&type&ref=<sha>&themePreview&colorScheme` | Redirects to the storefront preview of one version; without `ref`, of the caller's draft, else of the published page. The optional `themePreview` (a [link to the saved look](../contracts/preview-protocol.md#preview-in-a-new-tab)) and `colorScheme` (`light` or `dark`) are passed on in the address |


<br>
<br>
********

<div style="display: flex; justify-content: space-between;">
    <a href="../../create-new-block">← Create a section </a>
    <a href="../ai-assistant">AI assistant internals →</a>
</div>
