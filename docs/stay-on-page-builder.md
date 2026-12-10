# Staying on Page Builder for now

Site Builder replaces Page Builder ([vc-module-pagebuilder](https://github.com/VirtoCommerce/vc-module-pagebuilder)). This page is for teams that keep Page Builder for a while: what support Page Builder gets from now on, and what to do so that platform and storefront updates do not move you to Site Builder by accident.

## What Page Builder gets from now on

**Page Builder is in maintenance.** It gets bug fixes and security fixes only. It gets no new features: every new feature goes into Site Builder, such as catalog templates and template rules, the theme editor, multilanguage pages, version history on GitHub and tools for AI agents. The date Page Builder support ends will be announced separately.

Plan the move to Site Builder: [Moving from Page Builder to Site Builder](switch-from-page-builder.md). Your pages carry over, because Site Builder uses Page Builder's database as it is.

## Who stays on Page Builder

* A store whose storefront is older than vc-frontend 2.64.0, or a fork not yet merged with it. Site Builder's designer does not work with such a storefront: it says *"This storefront does not support the new Site Builder designer"*.
* A storefront that is not built on vc-frontend.
* A team that needs time to update its storefront or plan the move.

## What to do

### 1. Keep the Page Builder module, and stay on its latest release

* Keep **Page Builder** installed, and do not install **Site Builder**. The two cannot run together: installing Site Builder means uninstalling Page Builder.
* When you update modules, check the list for Site Builder before you apply it. A module bundle or a deployment script that lists Site Builder replaces Page Builder.
* Take Page Builder's fixes as they come: update to the latest Page Builder release that your platform version supports. The latest release needs platform 3.1095.0 or later; older platforms get fixes on Page Builder's support lines (`support/3.1032`, `support/3.1012`).

### 2. Keep the storefront on Page Builder when you update it

From vc-frontend 2.64.0, `site_builder_enabled` is on by default. A store that stays on Page Builder turns it off in `client-app/config/settings_data.json`:

```json
"site_builder_enabled": false
```

With it off, the storefront works with Page Builder as before: Page Builder's designer shows it in its preview, and pages draw their heading and breadcrumbs from the page settings.

For a fork: when you merge upstream vc-frontend 2.64.0 or later, keep `false` in the fork's own `settings_data.json`.

### 3. Check roles after updating to Page Builder 3.1041.0

Page Builder 3.1041.0, and the fixes 3.1032.5 and 3.1012.4, tighten what each permission allows:

* publishing a page needs `builder:publish`, and reading pages needs `builder:read`;
* a page whose content is not a valid page document cannot be saved;
* the designer can write only `config/settings_data.json` among the theme's `config/` files;
* theme templates cannot be published from the designer. The storefront has read its bundled product template since vc-frontend 2.10.0.

Give editors who publish `builder:publish`, and check that every editor still has `builder:read`.

## When you are ready to move

1. Update the storefront to vc-frontend 2.64.0 or later, or merge it into your fork, and set `site_builder_enabled` to `true`.
2. Follow [Moving from Page Builder to Site Builder](switch-from-page-builder.md): replace the module, open the designer once, and move page headings and breadcrumbs to sections with the **Move page settings** tool.

Pages, roles and settings carry over. Back up the database and the content storage first.
