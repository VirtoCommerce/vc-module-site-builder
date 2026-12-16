# Architecture

See the parts of Site Builder and what passes between them.

![Site Builder architecture](../media/site-builder-architecture.png){: style="display: block; margin: 0 auto;" }

* **The designer** runs in the back office: an Admin Shell plugin, and a separate app (`/apps/site-builder-shell/`) for the classic Manager. It edits pages, templates and the theme, and saves them to the platform.
* **The platform module** keeps pages, templates and theme drafts, validates them, publishes them, and records their [version history](history.md). It serves a REST API (the platform's Swagger UI, `/docs`, under `VirtoCommerce.SiteBuilder`) and, with the MCP module, tools for [AI agents](../admin/ai-agents.md).
* **The storefront** (vc-frontend) shows the designer's preview in a frame and renders the published pages, templates and theme for customers. Its sections and blocks are Vue components described by JSON [schemas](../schemas.md).

The designer and the storefront's preview talk through `window.postMessage()` ([preview protocol](../contracts/preview-protocol.md)). The designer sends the page being edited. The storefront sends back its schema catalog: the sections and blocks it can render.

Published content reaches the storefront through xAPI, and the theme comes as a [theme snapshot](../contracts/theme-snapshot.md) ([How content reaches the storefront](integration.md#how-content-reaches-the-storefront)).

A page is a list of sections, each with its own settings and blocks, stored as JSON. Pages of a site's page list live in the platform database. Pages stored as files, and the theme, live in the content storage ([Theme storage](theme-storage.md)).

[Source code](https://github.com/VirtoCommerce/vc-module-site-builder/) · [Latest release](https://github.com/VirtoCommerce/vc-module-site-builder/releases)


<br>
<br>
********

<div style="display: flex; justify-content: space-between;">
    <span></span>
    <a href="../../schemas">Schemas →</a>
</div>
