# Stay on Page Builder

Keep Page Builder ([vc-module-pagebuilder](https://github.com/VirtoCommerce/vc-module-pagebuilder)) for a while, without platform and storefront updates moving you to Site Builder, which replaces it, by accident.

## What Page Builder gets

**Page Builder is in maintenance.** It gets bug fixes and security fixes only. Features go into [Site Builder](index.md). The date Page Builder support ends will be announced separately. Plan the move with [Moving from Page Builder to Site Builder](switch-from-page-builder.md).

## Who stays on Page Builder

* A store whose storefront is older than vc-frontend 2.64.0, or a fork not yet merged with it. Site Builder's designer says such a storefront doesn't support it.
* A storefront that is not built on vc-frontend.
* A team that needs time to update its storefront or plan the move.

## What to do

### 1. Keep the Page Builder module, and stay on its latest release

* Keep **Page Builder** installed, and don't install **Site Builder**. Installing Site Builder means uninstalling Page Builder.
* Before you apply module updates, check the list for Site Builder. A module bundle or a deployment script that lists Site Builder replaces Page Builder.
* Take Page Builder's fixes: update to the latest Page Builder release your platform version supports. The latest release needs platform 3.1095.0 or later. Older platforms get fixes on Page Builder's support lines (`support/3.1032`, `support/3.1012`).

### 2. Keep the storefront on Page Builder when you update it

vc-frontend 2.64.0 and later turn `site_builder_enabled` on by default. A store that stays on Page Builder turns it off in `client-app/config/settings_data.json`:

```json
"site_builder_enabled": false
```

With it off, the storefront works with Page Builder. Page Builder's designer shows it in its preview, and pages take their heading and breadcrumbs from the page settings.

In a fork, keep `false` in the fork's own `settings_data.json` when you merge upstream vc-frontend 2.64.0 or later.

### 3. Check roles after updating to Page Builder 3.1041.0

Page Builder 3.1041.0, and the fixes 3.1032.5 and 3.1012.4, tighten what each permission allows:

* Publishing a page needs `builder:publish`, and reading pages needs `builder:read`.
* A page whose content is not a valid page document can't be saved.
* Among the theme's `config/` files, the designer can write only `config/settings_data.json`.
* Theme templates can't be published from the designer. The storefront reads its bundled product template, as it has since vc-frontend 2.10.0.

Give `builder:publish` to editors who publish, and check that every editor still has `builder:read`.

## When you are ready to move

1. Update the storefront to vc-frontend 2.64.0 or later, or merge it into your fork, and set `site_builder_enabled` to `true`.
2. Follow [Moving from Page Builder to Site Builder](switch-from-page-builder.md): replace the module, open the designer once, and move page headings and breadcrumbs to sections with the **Move page settings** tool.

[What carries over](switch-from-page-builder.md#what-carries-over) lists what you keep. [Back up](admin/backup.md) the database and the content storage first.


<br>
<br>
********

<div style="display: flex; justify-content: space-between;">
    <a href="../switch-from-page-builder">← Move from Page Builder </a>
    <a href="../admin/backup">Backup →</a>
</div>
