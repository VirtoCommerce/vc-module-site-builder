# Install and Set Up

Install Site Builder on a Virto Commerce platform, connect it to the storefront, and give people access.

## Requirements

* **Platform** 3.1112.0 or later, with the modules listed in the module's `module.manifest`, among them Content, XCMS and xAPI. The Pages module (`VirtoCommerce.Pages`) is optional: it indexes database pages, so the storefront finds them by their address. The MCP module is optional too: it serves the tools for AI agents.
* **Storefront**: vc-frontend 2.64.0 or later, or a fork merged with it, with `"site_builder_enabled": true` in `client-app/config/settings_data.json`. A platform whose storefront is older stays on Page Builder.

## Install

1. Check the [requirements](#requirements).
1. In the back office, open **Modules** and install **Site Builder**. If Page Builder is installed, follow [Move from Page Builder](switch-from-page-builder.md) instead: the two can't be installed together.
1. Restart the platform.
1. If **Settings › Platform › Security › File extensions whitelist** lists any extension, add `.json-draft`: Site Builder saves theme drafts in such files, and every theme draft save fails without it. Add the image and font extensions the store uploads to the asset library too, of `.jpg`, `.jpeg`, `.png`, `.gif`, `.webp`, `.ico`, `.woff2`, `.woff`, `.ttf` and `.otf`: uploads of the others, theme font files included, are refused. An empty whitelist needs nothing.

## Set up the preview

The designer shows the storefront in a frame. Its address is the global setting `SiteBuilder.General.StoreUrl`, or else the store's secure URL, or else its URL, followed by `SiteBuilder.General.StorePreviewPath` (`/designer-preview` by default).

1. Give each store its storefront address: in the store's settings, fill in its URL or secure URL. Set `SiteBuilder.General.StoreUrl` only to override it for every store.
1. Let the storefront be framed by the platform. Check the response headers of the storefront's first request (the browser's developer tools, **Network**):
    * Neither `Content-Security-Policy` with `frame-ancestors` nor `X-Frame-Options`: nothing to do.
    * `Content-Security-Policy` with `frame-ancestors`: add the platform's address, as in `frame-ancestors 'self' https://<platform>`.
    * `X-Frame-Options: DENY` or `SAMEORIGIN`: remove it and send `frame-ancestors` as above instead. `X-Frame-Options` can't name another site.

    These headers are set where the storefront is served: the web server (nginx, IIS), the hosting (Azure App Service, Kubernetes ingress) or the CDN in front of it.
1. Open a page in the designer. The preview shows the storefront, and the designer uploads the sections the storefront offers.

When the designer says *"This storefront does not support the new Site Builder designer"*, the storefront is older than vc-frontend 2.64.0, or Site Builder is off in its settings ([Site Builder switch](../developer/schemas.md#site-builder-switch)).

## Pages stored as files

Pages stored as files live in `Pages/{storeId}/` of the content storage. To edit the pages a vc-frontend theme ships in its `content/pages` folder, point the Content module's `pages` path there:

```json
"Content": {
  "PathMappings": {
    "pages": [ "Themes", "_storeId", "_theme", "content/pages" ]
  }
}
```

## Roles and permissions

Give editors a role with the permissions their work needs. The role screen shows each permission by its name, and some with a description as well.

| Permission | Description in the role screen | Lets the user |
|---|---|---|
| `builder:read` | | See pages, templates and the theme, and open the designer |
| `builder:create` | | Create pages and language versions |
| `builder:update` | | Save pages, drafts and page settings, restore versions, discard drafts |
| `builder:delete` | | Archive pages, delete an empty Multilanguage Page |
| `builder:publish` | | Publish and unpublish pages, publish the theme |
| `builder:theme` | Allow to edit theme settings | Edit the header, the footer and the **Theme** tab |
| `builder:templates` | Allow to change template during editing | Edit templates and template rules |
| `builder:shared-components:read`, `:create`, `:update`, `:delete` | | Work with shared components |
| `builder:preview-as` | Allow to preview pages as one of the store's preview users. Only customer accounts can be previewed. | Preview pages as a customer |
| `builder:promote` | Allow to promote a page to production. Separate from publishing, which only reaches the environment editors work against. | Promote a page to the production branch of the store's repository |
| `platform:asset:create` | | Upload images and font files to the asset library |

A role can hold `builder:read`, `builder:shared-components:read` and `builder:preview-as` for selected stores only (**Only for selected stores**). Every Site Builder endpoint checks the store it addresses: besides its own permission, the user needs the read permission in that store, for every store or through the scope. An account bound to a store reaches that store only.

## Preview as a customer

Editors with `builder:preview-as` can preview pages as one of the store's preview users, in the stores the role holds it for. List those users in the store setting **Preview user IDs**, one per line. Only customer accounts can be previewed: an administrator or a manager listed there is refused.

## Multilanguage pages

* The storefront serves Site Builder pages of a store only when the store setting **VirtoPages.Enable** is on.
* **VirtoPages.MissingTranslationBehavior** decides what a visitor gets when a page has versions but none in the visitor's language: `DefaultLanguage` (the default) shows the default language version, `NotFound` shows no page.
* Multilanguage pages need the Pages module, the XCMS module and the storefront in the versions that include them, deployed together.

## Version history

Version history keeps the versions in GitHub, one private repository per site: see [Connect GitHub](github.md).

## AI assistant

The designer embeds the AI assistant, Virto OZ. Where its address is set depends on where the designer is opened:

* In the Admin Shell, the designer uses the assistant the Admin Shell is built with: the address comes from `APP_AI_AGENT_URL` of the Admin Shell build (the vc-shell AI agent plugin), and `SiteBuilder.General.OzAgentUrl` does not apply there.
* In the classic Manager, the designer takes the address from the global setting `SiteBuilder.General.OzAgentUrl`. Empty, the designer opened from there has no assistant.

Virto OZ is shown in a cross-origin frame: the platform and Virto OZ must agree on the cross-origin headers (`frame-ancestors`, COEP, CORP), and in development both must be served over HTTPS. The assistant works with the permissions of the user who asks it. How it works: [AI assistant internals](../developer/ai-assistant.md).

AI agents outside the back office, such as Claude or ChatGPT, connect through the MCP module: see [AI agents](ai-agents.md).


<br>
<br>
********

<div style="display: flex; justify-content: space-between;">
    <span></span>
    <a href="../github">Connect GitHub →</a>
</div>
