# History on GitHub

How Site Builder records the versions of pages, templates and the theme in a site's GitHub repository. Connecting the platform: [Connect GitHub](../admin/github.md). Using the history: [History](../editor/history.md).

## What is stored where

- **Pages in a site's page list** stay in the platform's database, which the storefront is served from. Each save, publish, restore and discard is also committed to the site repository's base branch as `database-pages/{groupId}.json`: one linear history per page. The published version is the newest commit whose file is byte for byte the published content, so nothing else has to record it.
- **Theme files** (product, category and page templates, the template rules, the header and footer groups, the theme settings) stay in the theme storage, like database pages. Each save, restore and discard is also committed to the base branch as `theme/{path}`, such as `theme/default/templates/product.json`, with the bytes the storage holds. Publishing moves the saved draft live byte for byte, so the published version is again the newest commit holding the live file's content.
- **Pages kept as files** move into the repository entirely: a save is a commit on the editor's work branch, publishing merges it into the base branch, and the platform then writes the published page to the live storage itself, so the repositories need no CI.

Recording a database page or a theme file is best effort: a GitHub outage costs the history an entry, never the editor a save, and the platform logs a warning.

## One version per Save

A designer Save writes the page or template, its rules, the header, the footer, the brand and the palettes in one request, as drafts. The history records them as one commit holding every file it changed, with a `VC-Save: {id}` trailer naming the save. A restore and a theme publication are one commit each as well.

The **Version history** panel lists the commits that changed any of the files shown. Restoring one brings back what it changed, as drafts, and **Publish** then puts them live. The [history API](contracts/history-api.md) names a version by an opaque `versionId`.

## Endpoints

Pages and theme files: [History API](contracts/history-api.md). Pages kept as files have their own:

| Endpoint | What it does |
|---|---|
| `GET api/site-builder/git/history?storeId&path&type&take&after` | The page's versions, published and not |
| `POST api/site-builder/git/restore-version?storeId&path&type&sha` | Writes the version's content to the caller's work branch |
| `GET api/site-builder/git/preview?storeId&path&type&ref=<sha>` | Redirects to the storefront preview of one version |


<br>
<br>
********

<div style="display: flex; justify-content: space-between;">
    <a href="../create-section">← Create a section </a>
    <a href="../ai-assistant">AI assistant internals →</a>
</div>
