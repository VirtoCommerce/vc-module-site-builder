# Install and Set Up

Install Site Builder on a Virto Commerce platform, connect it to the storefront, and give people access.

## Requirements

* **Platform** 3.1112.0 or later, with the modules listed in the module's `module.manifest`, including Content, XCMS and xAPI.
* **Storefront**: vc-frontend 2.64.0 or later, or a fork merged with it, with `"site_builder_enabled": true` in `client-app/config/settings_data.json`. A platform whose storefront is older stays on [Page Builder](../stay-on-page-builder.md).
* **Optional modules**:
    * Pages (`VirtoCommerce.Pages`) indexes database pages, so the storefront finds them by their address.
    * MCP serves the tools for [AI agents](../ai-agents.md).

## Install

1. Check the [requirements](#requirements).
1. If Page Builder is installed, follow [Move from Page Builder](../switch-from-page-builder.md) instead.
1. In the back office, open **Modules** and install **Site Builder**.
1. Restart the platform.
1. Open **Settings › Platform › Security › File extensions whitelist**. If it is empty, skip this step. If it lists any extension, add:
    * `.json-draft`. Site Builder saves theme drafts in such files, the theme design's included, so every theme draft save fails without it.
    * The image and font extensions the store uploads to the asset library, out of `.jpg`, `.jpeg`, `.png`, `.gif`, `.webp`, `.ico`, `.woff2`, `.woff`, `.ttf` and `.otf`. Uploads of the extensions you leave out are refused, theme font files included.

## Set up the preview

The designer shows the storefront in a frame. The frame's address is the storefront's address followed by `SiteBuilder.General.StorePreviewPath` (`/designer-preview` by default). The storefront's address is the global setting `SiteBuilder.General.StoreUrl`, or else the store's secure URL, or else its URL.

1. In each store's settings, fill in its URL or secure URL. Set `SiteBuilder.General.StoreUrl` only to override the address for every store.
1. Let the platform frame the storefront. In the browser's developer tools (**Network**), check the response headers of the storefront's first request:
    * No `frame-ancestors` in `Content-Security-Policy`, and no `X-Frame-Options`: nothing to do.
    * `Content-Security-Policy` with `frame-ancestors`: add the platform's address, as in `frame-ancestors 'self' https://<platform>`.
    * `X-Frame-Options: DENY` or `SAMEORIGIN`: remove it and send `frame-ancestors` as above. `X-Frame-Options` can't name another site.

    Change these headers where the storefront is served: the web server (nginx, IIS), the hosting (Azure App Service, Kubernetes ingress) or the CDN in front of it.
1. Let the storefront's address reach the platform for theme designs. The browser asks for both paths at the storefront's address, so the storefront's host must pass them to the platform, as it passes `/graphql`:
    * `/api/site-builder/theme/css/`: the CSS of a published design. Without it, customers see the storefront's own built-in design instead.
    * `/api/site-builder/theme/preview`: the drafts for a preview in a new tab. Without it, the tab shows the published design.

    A host that passes all of `/api/` needs no change. To check, open `https://<storefront>/api/site-builder/theme/preview`: the platform answers 404 with `Cache-Control: no-store`, and a storefront's page means the path is not passed on.
1. Open a page in the designer. The preview shows the storefront, and the designer uploads the sections the storefront offers.

If the designer says the storefront doesn't support it, the storefront is older than vc-frontend 2.64.0, or Site Builder is off in its settings ([Site Builder switch](../schemas.md#site-builder-switch)).

## Upgrade

Upgrade the module as any other. An upgrade from a version that kept the theme's state in the theme folder needs a set order, and going back needs the state copied back: see [Upgrade from state in the theme folder](../developer/theme-storage.md#upgrade-from-state-in-the-theme-folder).

## Pages stored as files

Site Builder reads pages stored as files from `Pages/{storeId}/` of the content storage. To edit the pages a vc-frontend theme ships in its `content/pages` folder, point the Content module's `pages` path there:

```json
"Content": {
  "PathMappings": {
    "pages": [ "Themes", "_storeId", "_theme", "content/pages" ]
  }
}
```

## Roles and permissions

Give editors a role with the permissions their work needs.

| Permission | Lets the user |
|---|---|
| `builder:read` | See pages, templates and the theme, and open the designer |
| `builder:create` | Create pages and language versions |
| `builder:update` | Save pages, drafts and page settings, restore versions, discard drafts |
| `builder:delete` | Archive pages, delete an empty Multilanguage Page |
| `builder:publish` | Publish and unpublish pages, publish the theme |
| `builder:theme` | Edit the header, the footer and the **Theme** tab |
| `builder:templates` | Edit templates and template rules |
| `builder:shared-components:read`, `:create`, `:update`, `:delete` | Work with shared components |
| `builder:preview-as` | [Preview pages as a customer](#preview-as-a-customer) |
| `builder:promote` | Promote a page to the production branch of the store's repository. Publishing reaches only the environment editors work against. |
| `platform:asset:read`, `:create`, `:delete` | Open the store's **Assets Library**; upload and replace files; delete them |
| `builder:access` | Nothing: Site Builder doesn't check it |

You can grant `builder:read`, `builder:shared-components:read` and `builder:preview-as` for some stores only (**Only for selected stores**). Every Site Builder endpoint checks the store it addresses. Besides the endpoint's own permission, the user needs `builder:read` in that store, either for every store or through the scope. An account bound to a store reaches only that store.

## Preview as a customer

Editors with `builder:preview-as` can preview pages as one of the store's preview users, in the stores their role grants it for. List those users in the store setting **Preview user IDs**, one per line. Only customer accounts can be previewed: an administrator or a manager listed there is refused.

Behind several platform instances, the instances must share the platform's data protection keys, as they do with Redis ([Where the App is kept](github.md#where-the-app-is-kept)). Otherwise a preview started on one instance is refused on another.

## Multilanguage pages

* The storefront serves a store's Site Builder pages only when the store setting **VirtoPages.Enable** is on.
* **VirtoPages.MissingTranslationBehavior** decides what a visitor gets when a page has versions, but none in the visitor's language. `DefaultLanguage` (the default) shows the default language version. `NotFound` shows no page.
* Multilanguage pages need the Pages module, the XCMS module and the storefront in the versions that include them, deployed together.

## Version history

Version history needs the platform connected to GitHub. See [Connect GitHub](github.md).

## AI assistant

The designer embeds the AI assistant, Virto OZ. Where you set its address depends on where the designer opens:

* **In the Admin Shell**, the designer uses the assistant the Admin Shell is built with. The address is `APP_AI_AGENT_URL` of the Admin Shell build (the vc-shell AI agent plugin). `SiteBuilder.General.OzAgentUrl` does not apply there.
* **In the classic Manager**, the address is the global setting `SiteBuilder.General.OzAgentUrl`. If it is empty, the designer opened from there has no assistant.

Virto OZ runs in a cross-origin frame. The platform and Virto OZ must agree on the cross-origin headers (`frame-ancestors`, COEP, CORP), and in development both must be served over HTTPS. How it works: [AI assistant internals](../developer/ai-assistant.md).

AI agents outside the back office, such as Claude or ChatGPT, connect through the MCP module. See [AI agents](../ai-agents.md).


<br>
<br>
********

<div style="display: flex; justify-content: space-between;">
    <span></span>
    <a href="../github">Connect GitHub →</a>
</div>
