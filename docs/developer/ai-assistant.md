# AI Assistant Internals

See how the designer's AI assistant, Virto OZ, turns a request into Site Builder pages. What editors can ask: [AI assistant](../editor/ai-assistant.md). Turning it on: [AI assistant setup](../admin/setup.md#ai-assistant).

## How it works

The assistant is a tool-using agent. It has a system prompt, the *SiteBuilder Expert* (`src/VirtoCommerce.SiteBuilder.Web/ai/agents/site-builder-expert.md`), and declarative tools (`ai/tools/*.yaml`) that map to Site Builder REST endpoints. The model reaches data only through those tools. Each tool call is an authenticated request, checked against the permissions of the user who asked.

```
┌────────────────────┐   prompt + context    ┌──────────────┐   tool calls (REST)   ┌──────────────────┐
│ designer (host)    │ ────────────────────▶ │   Virto OZ   │ ────────────────────▶ │ Site Builder API │
│                    │ ◀──────────────────── │  (AI agent)  │ ◀──────────────────── │ (+ permissions)  │
└────────────────────┘   messages / results  └──────────────┘    JSON responses     └──────────────────┘
```

The designer hosts Virto OZ in a frame, through the AI agent panel of the vc-shell framework, and passes two context items with every conversation:

- **Current store**: `{ id: "<storeId>", objectType: "sitebuilder.store", name: "Current store: <storeId>" }`. Every store-scoped tool reads the `storeId` from it; without it, the assistant asks the user rather than guess.
- **Active page**, when a page is open: `{ id, objectType: "sitebuilder.page", name }`, so "edit this page" needs no search.

The context carries only the page's identity. The assistant loads the content with `sitebuilder_get_page_content` when it needs it.

## Tools

Read tools run without asking. Every tool that writes needs the user's approval (`require_approval`) and a platform permission.

| Tool | Purpose | Endpoint | Permission | Approval |
|---|---|---|---|:--:|
| `sitebuilder_list_section_schemas` | The theme catalog: sections, templates, blocks, objects, shared field lists, as `{ key, name, description? }` | `GET /api/site-builder/schemas` | `builder:read` | — |
| `sitebuilder_get_section_schema` | The full schema of one catalog entry, by `kind` and `key` | `GET /api/site-builder/schemas/{kind}/{key}` | `builder:read` | — |
| `sitebuilder_search_pages` | Pages of a store by keyword: `groupId`, name, permalink, status | `POST /api/site-builder-pages/search` | `builder:read` | — |
| `sitebuilder_get_page_meta` | Page metadata without content: status, visibility, schedule, user groups, versions | `GET /api/site-builder-pages/grouped/{groupId}` | `builder:read` | — |
| `sitebuilder_get_page_content` | The page JSON and its version, for editing | `GET /api/site-builder-pages/grouped/{groupId}/content?includeVersion=true` | `builder:read` | — |
| `sitebuilder_create_page` | A page with its content, always a draft | `POST /api/site-builder-pages/create-group-page` | `builder:create` | ✔ |
| `sitebuilder_save_page_content` | Replaces a page's content, as a draft | `POST /api/site-builder-pages/grouped/{groupId}/content-json` | `builder:update` | ✔ |
| `sitebuilder_publish_page` | Publishes a draft, or unpublishes the live version | `POST /api/site-builder-pages/grouped/publishing/{groupId}` | `builder:publish` | ✔ |

Schema and content tools take an optional `theme`. Without it, the backend uses the store's default theme. That theme must resolve to a real theme folder, or schema lookups return nothing.

## The page document

Every page the assistant writes has the envelope the designer uses:

```json
{
  "settings": { "type": "settings", "...": "page-level metadata" },
  "content":  [ { "type": "<sectionKey>", "id": "<unique>", "...": "fields" } ]
}
```

- `settings` holds page-level metadata. Its shape comes from the template, such as `page` or `blog`.
- `content` is the ordered list of sections. Each `type` must be a key the theme offers, and its fields must match that section's schema. The backend validates the envelope and answers `400` with a pointer, such as `content[2].type`, for a malformed document.

The assistant is schema-driven. It reads the catalog index once per session, then loads and caches the full schema of only the entries it uses. It picks sections by the `name` and `description` the theme gives them, and fills only the fields their schema declares.

Field types map to JSON as `string`, `markdown` → `{ markdown, html }`, `select`, `images`, `color`, `number`, `checkbox`, `list` and `object`. Shared field lists (`shared/_sections`, `shared/_blocks` and `includeShared` entries) merge into a section's own fields.

## Workflows

The agent sorts each request into one of four intents:

1. **Create.** Load the catalog, pick a template (`page` unless the user names another), plan the sections, load their schemas, write the content, validate it against the schemas, and call `sitebuilder_create_page`. The permalink comes from the name.
1. **Edit.** Resolve the page (the active page, or a search), load its content and `eTag`, ask when the target is ambiguous, and change the document in place: section `id`s are kept, untouched sections stay byte for byte, and a `markdown` edit rewrites both `markdown` and `html`. Save with `sitebuilder_save_page_content` and the original `eTag`.
1. **Diagnose.** Read only. It checks, in order, the status (draft or archived), the visibility flag, and the dates and user groups, and reports the first cause. When none applies, it says the cause lies outside the data it can see.
1. **Bulk.** A request that names many pages (*all*, *every*, *each*, plural targets). The agent runs the single-page tools in a loop:
    1. List the pages (Draft and Published). When there are too many, stop and ask to narrow the scope.
    1. Filter by metadata, then by content.
    1. Show **Will change** and **Skipped** lists and wait for a go-ahead.
    1. Save one page at a time, in batches, asking before each next batch.

    It stops on the first error and never publishes.

## Versions and the designer

- `sitebuilder_save_page_content` sends the `eTag` returned with the edited document. A `412` means another author changed the page. The assistant stops and reports it, and reads the current document before any retry, so version and content stay paired. An identical retry after a lost response is accepted without a second write. See [Page content and versions](integration.md#page-content-and-versions).
- After a save, the assistant sends the designer a `RELOAD_BLADE` message. The standalone designer app takes it only from the origin of the `SiteBuilder.General.OzAgentUrl` setting.
- On that message, and when the panel closes, the designer checks the open page's server version. A changed page without unsaved edits reloads its document and version together. A changed page with unsaved edits keeps them and tells the author. An unchanged page produces no warning, and a busy page is left alone.

## Guardrails

Enforced by the platform:

- **Permissions.** Each tool maps to a `builder:*` permission, checked by the API. A user without `builder:publish` cannot publish, whatever the assistant tries.
- **Approval.** The write tools declare `require_approval`, so the host shows an approval dialog before each call.
- **Drafts first.** Create and edit write drafts; only `sitebuilder_publish_page` changes the live version.
- **Validation.** The backend validates the page envelope.

Set by the system prompt, so they depend on the model following it: the bulk scope and batch caps, stop on the first error, the two-list preview, and the rule that edits and bulk runs never publish. Publishing is confirmed separately, page by page, even after "fix and publish". `publish: true` replaces the published version, and the tools have no rollback.


<br>
<br>
********

<div style="display: flex; justify-content: space-between;">
    <a href="../history">← History on GitHub </a>
    <a href="../multilanguage-api">Multilanguage API →</a>
</div>
