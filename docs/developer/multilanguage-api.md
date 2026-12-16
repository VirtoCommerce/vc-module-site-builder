# Multilanguage API

Work with Multilanguage Pages through the REST API, and read them on the storefront. What the pages are and how editors use them: [Languages](../editor/languages.md).

## REST endpoints

Every endpoint checks the permission below and the user's access to the page's store.

| Endpoint | Permission | Purpose |
|---|---|---|
| `POST api/site-builder-multilanguage-pages/search` | `builder:read` | Search Multilanguage Pages |
| `GET api/site-builder-multilanguage-pages/{id}` | `builder:read` | Get a Multilanguage Page |
| `POST api/site-builder-multilanguage-pages` | `builder:create` | Create |
| `PUT api/site-builder-multilanguage-pages` | `builder:update` | Update; inherited settings are applied to the language versions |
| `DELETE api/site-builder-multilanguage-pages/{id}` | `builder:delete` | Delete a Multilanguage Page without language versions (`400` otherwise) |
| `GET api/site-builder-multilanguage-pages/{id}/languages` | `builder:read` | The languages table |
| `POST api/site-builder-multilanguage-pages/{id}/languages/{cultureName}?copyContent=true` | `builder:create` | Create a missing language version |
| `POST api/site-builder-multilanguage-pages/{id}/link/{groupId}` | `builder:update` | Link an existing page |
| `POST api/site-builder-multilanguage-pages/unlink/{groupId}` | `builder:update` | Unlink a version |
| `POST api/site-builder-multilanguage-pages/convert/{groupId}` | `builder:create` | Convert a Landing Page |
| `POST api/site-builder-multilanguage-pages/{id}/clone` | `builder:create` | Clone with every language |
| `POST api/site-builder-multilanguage-pages/{id}/reset-overrides` | `builder:update` | Apply the given settings to every language (body: field names) |
| `POST api/site-builder-multilanguage-pages/mark-up-to-date/{groupId}` | `builder:update` | Mark a translation up to date |
| `POST api/site-builder-multilanguage-pages/{id}/publish-all` | `builder:publish` | Publish every draft |
| `POST api/site-builder-multilanguage-pages/{id}/archive-all` | `builder:delete` | Archive every version |
| `POST api/site-builder-pages/list` | `builder:read` | The pages list with Multilanguage Pages as single rows; `pageType`, `languageCode` and `translationStatus` filters |
| `POST api/site-builder-pages/permalink-usage` | `builder:read` | Active pages already serving a permalink in the given languages |

## Storefront

* xAPI `pageDocument` exposes `cultureName` and `alternates { id cultureName permalink }`. `slugInfo` returns the translation in the requested language for a permalink of another language.
* The storefront's language switch moves to the translation's permalink, and every translated page outputs `<link rel="alternate" hreflang="…">` for each published translation, plus `x-default` for the default language version.
* The Pages module (`VirtoCommerce.Pages`) puts the translation group in the page index and resolves the SEO links; the XCMS module (`VirtoCommerce.XCMS`) adds `alternates` to xAPI.


<br>
<br>
********

<div style="display: flex; justify-content: space-between;">
    <a href="../ai-assistant">← AI assistant internals </a>
    <a href="../integration">Integration →</a>
</div>
