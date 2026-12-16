# Integration

See how published content reaches the storefront, read and write pages through the REST API, and extend the module.

## How content reaches the storefront

* **Database pages** (Landing and Multilanguage Pages). With the Pages module, a page is indexed as soon as it is published. The storefront finds it by its address (`slugInfo`) and reads it through xAPI (`pageDocument`). There is no cache to clear.
* **Theme.** The storefront reads the published theme through `themeSnapshot` ([theme snapshot](../contracts/theme-snapshot.md)). The platform caches it, and a theme publication clears that cache on every instance.
* **Pages stored as files.** The Content module indexes them. An added or renamed page stored as a file is found by its address once the Content module indexes it again.

## Page content and versions

The REST API is in the platform's Swagger UI (`/docs`), under `VirtoCommerce.SiteBuilder`.

* Saving a grouped page's content requires the version the author read. `GET /api/site-builder-pages/grouped/{groupId}/content?draft=true` returns an `ETag`. Send that exact value in `If-Match` when you post the edited document to the same URL. A successful save returns `204` and the next `ETag`. A stale version returns `412` without changing content or reference indexes. A missing version returns `428`. Wildcard and weak tokens are refused.
* JSON clients can read `?draft=true&includeVersion=true` to receive `{ "content": "<page JSON>", "eTag": "<version>" }`, then post both fields to `/api/site-builder-pages/grouped/{groupId}/content-json`. A successful post returns `200` with `{ eTag }`. Use this form behind proxies that change HTTP `ETag` headers.
* An existing group without content has its own empty-state version. The raw `GET` returns `404` with an `ETag`, and the versioned `GET` returns a blank document with that token. A missing group has no token.
* An identical retry of an accepted document succeeds with its current version, without a second write.
* On `412`, read the current document and apply the edit again. Don't attach a fresh token to stale content. The designer keeps the author's edits after a conflict and merges or asks ([When someone else saved the same page](../editor/pages.md#when-someone-else-saved-the-same-page)).
* `POST /api/site-builder-pages/create-group-page` takes a JSON object with a `content` array. Empty objects, `{ pageContent: ... }` envelopes, null content and sections without a type return `400`. A page is created with its settings, draft, and component and asset reference indexes in one transaction.
* `POST /api/site-builder-shared-components` requires an existing store. Store access is checked first, so a request outside the user's stores returns `403`. An authorized request with an unknown `storeId` returns `400` naming that store, before anything is written.
* The designer lists a theme's templates and custom section types through `GET api/site-builder/theme/templates` and `GET api/site-builder/theme/custom-sections`, which need `builder:read` in the store.

## Extending

* `IGroupedPageContentService` is registered separately from `IGroupedPageService`. The default registration uses a grouped-page service that implements it, or the built-in authoring implementation, so decorators of `IGroupedPageService` keep working. A replacement that changes how page content is stored registers `IGroupedPageContentService` too.
* Settings saves from the Admin Shell go through `SaveGroupSettingsAsync`. Override it to customize them. They read the current document inside the same write lock, and a visibility-only change keeps the document and its version.
* `ISiteBuilderContentIndexRepository` is optional, so repository decorators can keep the original queries, locks and asset index method.
* Site Builder publishes `SiteBuilderContentChangedEvent` when it writes the file of a page stored as a file, or a theme file. It also publishes the platform's changing and changed events for its pages (`GroupedSiteBuilderPageChangingEvent`, `GroupedSiteBuilderPageChangedEvent`, `SiteBuilderPageChangingEvent`, `SiteBuilderPageChangedEvent`), Multilanguage Pages (`MultilanguagePageChangingEvent`, `MultilanguagePageChangedEvent`) and shared components (`SiteBuilderSharedComponentChangingEvent`, `SiteBuilderSharedComponentChangedEvent`). `SiteBuilderSharedComponentContentChangedEvent` names the shared components whose content changed.
* `SiteBuilderContentChangedEvent` names a theme file as the content API does: by the `themes` content type and its path with the theme folder, such as `default/templates/product.json`. The file itself is under Site Builder's own root, which `IThemeStorageFactory.GetContentBasePathAsync` resolves ([Theme storage](theme-storage.md)).


<br>
<br>
********

<div style="display: flex; justify-content: space-between;">
    <a href="../multilanguage-api">← Multilanguage API </a>
    <a href="../theme-storage">Theme storage →</a>
</div>
