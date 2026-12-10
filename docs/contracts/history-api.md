# History API

The designer and the agents read the history of database pages and theme files through one endpoint. A version is
one save: when a save changed a page and theme files, it is one version listing all of them. Versions are named by an
opaque `versionId`; no git sha, branch or GitHub cursor reaches the caller.

File pages on the git flow keep their own history, `GET api/site-builder/git/history`
([version history](../version-history.md)).

## Where versions come from

History is kept for a store whose repository the GitHub App created for it, `{Organization}/site-{storeId}`. Each save,
publication, restore and discard is one commit on the repository's base branch, holding every file it changed (a tree
and a commit through the Git Data API; when the branch moved meanwhile, the commit is made again on its new head):

| Item | File in the repository |
|---|---|
| `page:{groupId}` | `database-pages/{groupId}.json` |
| `theme:{path}` | `theme/{path}`, `path` starting with the theme folder: `theme/default/templates/product.json` |

A commit is written after the save itself. When GitHub fails, the history loses that version and the save stands.

A store whose repository was assigned by hand (the shared `Repository`, or the store setting
`GitContentRepository`) keeps the git flow it has today, with no history of database pages or theme files.
Publications are not part of the history items: `snapshots/` is never committed.

## `IContentHistory`

```csharp
public interface IContentHistory
{
    Task<ContentHistoryStatus> GetStatusAsync(string storeId, CancellationToken cancellationToken = default);

    // One version: every entry in one commit.
    Task RecordAsync(string storeId, ContentHistoryRecord record, CancellationToken cancellationToken = default);

    // Versions that changed any of the items, newest first.
    Task<ContentVersionPage> ListAsync(string storeId, IList<HistoryItem> items, string cursor, int take,
        CancellationToken cancellationToken = default);

    // The item as of the version, changed by it or not; null when the item did not exist then.
    Task<string> ReadAsync(string storeId, HistoryItem item, string versionId,
        CancellationToken cancellationToken = default);
}
```

`GitHubSiteHistory` implements it over the store repository. A version id is the commit's id, encoded; callers keep it
as it is. A history kept elsewhere is another implementation of
the same interface; the endpoint, the designer and the agents do not change.

## Endpoints

All endpoints take `storeId` and check the store as the other Site Builder endpoints do. `item` is `page:{groupId}`,
a page of that store, or `theme:{path}`, a theme file outside `snapshots/`; it may repeat.

| Method and route | Permission | Returns |
|---|---|---|
| `GET api/site-builder/history/status?storeId` | `builder:read` | `{ status }`, without asking GitHub |
| `GET api/site-builder/history?storeId&item&cursor&take` | `builder:read` | `HistoryPage` |
| `GET api/site-builder/history/{versionId}?storeId&item` | `builder:read` | the item as of the version, `application/json` |
| `POST api/site-builder/history/{versionId}/restore?storeId&item` | `builder:update`, and see below | `{ saveId }` |

Restore writes the items as of the version as their drafts, in one save under the theme lock, all or nothing, and
records it as one version, "Restored {the first 7 characters of the versionId}". It names at most one page, and needs
`builder:templates` for templates and the rules, and `builder:theme` for the other
theme files. A theme item must be a file the builder saves: one of the [theme files](theme-snapshot.md#theme-files) other
than the snapshots and the catalogs. The order of the checks: the store (403), the items (400), the permission of every item (403), the page
(404, or 403 for another store's), the items as of the version (404), and the page's shared components as a save
checks them (403 without `builder:shared-components:read`, 400). Restore takes no versions: it replaces the items as
they are now, and the designer reads them again. The editor then publishes as usual. To preview a version, the designer reads the page and the theme files
it shows as of it.

```ts
interface HistoryPage {
  status: "enabled" | "setupRequired" | "unavailable";
  versions: ContentVersion[];
  /** pass back as `cursor` for older versions; absent when there are no more */
  cursor?: string;
}

interface ContentVersion {
  versionId: string;
  /** ISO 8601 */
  date: string;
  author: { name: string; login?: string; email?: string };
  /** "Saved", "Published", "Restored …", "Discarded unpublished changes" */
  description: string;
  /** the save's id: the request's X-SiteBuilder-Save header, else one the server made */
  saveId?: string;
  /** the version holds what is live for every item it changed */
  published: boolean;
  /** the requested items this version changed */
  items: string[];
}
```

- `enabled`: history is kept; `versions` may still be empty.
- `setupRequired`: the GitHub App is not connected, this server cannot read the saved one, or it has not created the
  store's repository yet. `versions` is empty; the designer offers to set up history (the `SiteBuilderGit` blade).
- `unavailable`: the store's repository was assigned by hand. `versions` is empty and the designer offers nothing.

| Status | When |
|---|---|
| 400 | `item` is missing or malformed, or names a path outside the theme or under `snapshots/`; a `versionId` that is not a version id; a `cursor` the list did not return; a restore naming two pages, a theme file the builder does not save, or one outside the store's theme folder |
| 403 | no permission, or no access to the store or the page, or the page is another store's |
| 404 | the page does not exist, the version does not exist, or the item did not exist as of the version |
| 409 `{ error }` | the store's repository belongs to another store |
| 412 | restore: the page was saved by someone else while it was being restored |
| 502 `{ error }` | GitHub did not answer or refused, or the store's GitHub connection cannot be used (its repository setting is malformed or not allowed, or the saved GitHub App cannot be read) |

Restore and `GET` of a version take the `versionId` the list returned.

The designer discards what it shows in one request ([Discard](#discard)). A database page's unpublished changes alone
are discarded with `POST api/site-builder-pages/grouped/{groupId}/discard` (`builder:update`; 400 for a page never
published), which records the published content as one version, "Discarded unpublished changes". A theme file's draft
alone is discarded with `POST api/site-builder/discard-draft` (204), recorded the same way; a theme file never published
loses its draft too, and the file with it, as in the designer's [Discard](#discard), and nothing is recorded for it. Its
path is checked as the designer's Discard checks it (400 outside the store's theme folder or for a file the builder does
not save).

## Save

A designer Save is one request and one version: the page and the theme files it changed, written as drafts. A database
page and each theme file go with the version they were read at, so a Save never overwrites what someone else saved to
them meanwhile.

| Method and route | Permission | Returns |
|---|---|---|
| `GET api/site-builder/designer/theme-file?storeId&path` | `builder:read` | `{ path, content?, eTag }`: the theme file as the designer edits it, its draft else what is live, as text; `content` is left out when the file does not exist |
| `POST api/site-builder/designer/save?storeId&catalogHash`, `DesignerSave` as the body | `builder:update`, and per theme file: `builder:templates` for templates and the rules, `builder:theme` for the other theme files | `{ saveId, eTag, themeFiles: { path, eTag }[], merged }`: the new versions of the database page and of each theme file; `merged` when the Save merged someone else's version |

```ts
interface DesignerSave {
  /** a database page by its group and the version it was read at, or a page kept as a file */
  page?: ({ groupId: string; eTag: string; content: string } | { path: string; type: "pages" | "blogs"; content: string }) & Merge;
  /** a template is a theme file, as are the rules, the header and footer groups, the brand and the palettes */
  themeFiles?: ({ path: string; eTag: string; content: string } & Merge)[];
  /** merge what was saved meanwhile instead of refusing the Save; see "Concurrent edits" */
  merge?: boolean;
}

interface Merge {
  /** the content the edit started from: with it a 412 tells what each side changed, and a merge is possible */
  baseContent?: string;
  /** for a merge: the side each part both sides changed takes, by its key; any other value is refused (400) */
  resolutions?: Record<string, "mine" | "theirs">;
}
```

- Contents are JSON text, saved as they are: the history tells the published version by these bytes.
- A theme file's `eTag` is the one `designer/theme-file` returned, or the one the last Save returned for it. It is the
  page's version format over the store, the path and the content; a file that does not exist has a version of its own,
  so creating a file is checked as well. A theme publication moves the bytes live unchanged, and keeps the version.
- Everything is checked before anything is written: the store and each part's permission (403), the database page
  (404, or 403 for another store's), the paths, each a [theme file](theme-snapshot.md#theme-files) the builder saves in the store's theme folder, and the JSON (400), the page's envelope and shared components as `grouped/{groupId}/content` checks them (400; 403 without
  `builder:shared-components:read`), its version (428 without one; 412 when the page was saved since it was read), each
  theme file's version (428 without one, 400 when it is not one the server gives), and the theme files against the
  catalog named: their section and block types and the values of fields with a closed set of values, a `color-token`'s
  palette token and a `select`'s option (400 `{ error, errors }`, each naming the file, the item and the field; see
  [Section schema catalog](theme-snapshot.md#section-schema-catalog)). Theme files need `catalogHash`: a Save with
  theme files that names none is refused (400 `{ error }`); a Save of the page alone needs none.
- Under the store's theme lock every theme file's version is compared with its draft, else what is live; when one
  differs, the Save is refused (412) and nothing is written. Sending the content a file already holds passes: a Save
  retried after a lost response. Then the theme drafts are written and the page last. When the page is refused (412) or
  fails, the theme drafts are put back as they were: a draft that existed gets its content back, a new one is removed.
  Nothing else sees them meanwhile: a theme publication and the builder's other theme writes (Discard, restore,
  `api/site-builder/save`, `api/site-builder/discard-draft`) take the same lock. A write through the content module's own
  endpoints does not.
- **Concurrent edits.** A Save refused because the database page or a theme file was saved by someone else since it was
  read answers 412 with a `SaveConflict` body (`error` alone when nothing it can compare is stale, as for a page kept as
  a file):

  ```ts
  interface SaveConflict {
    error: string;
    page?: ConflictObject;          // the database page, when it is stale
    themeFiles: ConflictObject[];   // each stale theme file
  }
  interface ConflictObject {
    id: string;                     // the group id, or the theme file's path
    eTag: string;                   // the version stored now: a Save sending it writes over it
    content: string;                // the content stored now
    changes?: MergeChange[];        // what each side changed since baseContent; absent without baseContent
  }
  interface MergeChange {
    key: string;                    // "section:<id>", "setting:<key>", "property:<key>", "order" or "document"
    kind: "section" | "setting" | "property" | "order" | "document";
    id?: string; type?: string;     // the section's (or setting's, property's) id, and a section's type
    mine?: "added" | "changed" | "removed" | "moved";
    theirs?: "added" | "changed" | "removed" | "moved";
    conflict: boolean;              // both changed it, differently: a side has to be picked
    resolution?: "mine" | "theirs"; // the side the Save picked
  }
  ```

  The merge is three-way, from `baseContent`: a document of sections (`{ settings, content }`, the legacy array, a header
  or footer group) section by section matched by id, each page setting on its own, and the order of the sections (a
  section one side added goes after the one it follows there); another JSON object property by property, and a property
  that is an object of plain values on every side, such as the `tokens` of the styles, key by key
  (`property:tokens/<token>`); anything else as a whole. A part only one side changed takes that side; a part both changed alike is kept. A section or block stored
  without an id is named by its place, `<type><n>` and `<section id>-<type><n>`, as the designer names it when it opens the page.
  A Save with `merge: true` and the `eTag`s of the 412 merges each object that sends `baseContent` with the version at
  that `eTag` and saves the merge there, checked as any Save is; it answers `merged: true`, and the designer opens the
  page again. An object whose `eTag` is no longer current, or a part both changed without a resolution, refuses the
  merge with a new 412, counted from `baseContent`, so a side is only ever picked against a version the caller was
  shown; that 412 names every object the merge was about, the ones it could merge too, so the next merge is made at
  those versions. An object at the current `eTag` without `baseContent` is saved as sent. A document the other side
  removed is one `document` change that only `mine` resolves; their removal is taken by loading their version. Saving
  over the other version is the same Save without `merge`. A page kept as a file sends no version, so a designer Save
  of one is not compared.
- Theme files stay in blob storage when the store's pages are in git; the site's history records the Save after the
  lock. The check is what keeps a stale Save out of the drafts and so out of the history: the history's commit moves
  the branch only from the head it was built on, so it never loses a version, but it records whatever the Save wrote.
- The page keeps its own semantics: a database page is saved as `grouped/{groupId}/content` saves it and raises the same
  page events; a file page is a commit on the editor's work branch on a store on the git flow, else a blob draft.
- After the lock, one version records the database page and the theme files, named by the request's
  `X-SiteBuilder-Save` id, 8 to 64 letters, digits or `-` (a new one without it, or instead of one in another form), which
  `saveId` returns. A file page's history stays the git flow's.

The per-file endpoints (`api/site-builder/save`, `grouped/{groupId}/content`) keep working for agents; a call of
`api/site-builder/save` is one version as well.

## Discard

A designer Discard is one request and one version: the drafts of the page and of the theme files it shows go, and what
is published is current again.

| Method and route | Permission | Returns |
|---|---|---|
| `POST api/site-builder/designer/discard?storeId`, `DesignerDiscard` as the body | `builder:update`, and per theme file as for [Save](#save) | `{ saveId }` |

```ts
interface DesignerDiscard {
  /** a database page by its group, or a page kept as a file */
  page?: { groupId: string } | { path: string; type: "pages" | "blogs" };
  /** the theme files, by their path with the store's theme folder */
  themeFiles?: string[];
}
```

- The store, each part's permission (403), the database page (404, or 403 for another store's) and the paths (400) are
  checked before anything is deleted. A Discard takes no versions: it is how the designer gets past a 412, reading the
  files again afterwards.
- Under the store's theme lock the theme drafts are deleted first and the page's last. A theme file never published
  loses its draft as well, which is its only copy, so the file goes with it, and a custom section type is removed.
  `theme/status` names such files in `newDrafts` ([endpoints](theme-snapshot.md#endpoints)), so the designer can say
  that discarding one deletes it. Discarding the draft of a deleted template brings the template back
  ([Theme files](theme-snapshot.md#theme-files)). A database page never published is refused (400) and the theme
  drafts are put back. A file page's draft is its work branch on the git flow, else its blob draft.
- After the lock, one version, "Discarded unpublished changes", records the published content of the database page and
  of each theme file whose draft went, named as a Save is; nothing is recorded for a file never published, which has no
  published content, nor when no draft went.
