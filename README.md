# Site Builder

Site Builder lets a merchandiser build the storefront's pages, catalog templates and theme in a visual designer, next to a live preview of the real storefront. It replaces Page Builder ([vc-module-pagebuilder](https://github.com/VirtoCommerce/vc-module-pagebuilder)): the two can't be installed together, and Site Builder uses Page Builder's database as it is, so existing pages stay.

![A landing page in the Site Builder designer](docs/media/site-builder-designer.png)

## Requirements

* **Platform** 3.1112.0 or later, with the modules listed in [`module.manifest`](src/VirtoCommerce.SiteBuilder.Web/module.manifest), among them Content, XCMS and xAPI. The Pages module (`VirtoCommerce.Pages`) is optional: it indexes database pages, so the storefront finds them by their address. The MCP module is optional too: it serves the tools for AI agents.
* **Storefront**: vc-frontend 2.64.0 or later, or a fork merged with it, with `"site_builder_enabled": true` in `client-app/config/settings_data.json`. A platform whose storefront is older stays on Page Builder.

## Documentation

* **Editors** (marketers, content managers): [Getting started](docs/editor/getting-started.md), [Edit pages](docs/editor/pages.md), [Templates](docs/editor/templates.md), [Theme](docs/editor/theme.md), [Languages](docs/editor/languages.md), [History](docs/editor/history.md), [AI assistant](docs/editor/ai-assistant.md), [Sections](docs/editor/sections.md).
* **Administrators**: [Install and set up](docs/admin/setup.md), [Connect GitHub](docs/admin/github.md), [AI agents](docs/admin/ai-agents.md), [Move from Page Builder](docs/admin/switch-from-page-builder.md), [Stay on Page Builder](docs/admin/stay-on-page-builder.md), [Backup](docs/admin/backup.md).
* **Developers**: [Architecture](docs/developer/architecture.md), [Schemas](docs/developer/schemas.md), [Create a section](docs/developer/create-section.md), [Controls](docs/developer/controls/string.md), [Contracts](docs/developer/contracts/preview-protocol.md), [History on GitHub](docs/developer/history.md), [AI assistant internals](docs/developer/ai-assistant.md), [Multilanguage API](docs/developer/multilanguage-api.md), [Integration](docs/developer/integration.md), [Theme storage](docs/developer/theme-storage.md).
* [Latest release](https://github.com/VirtoCommerce/vc-module-site-builder/releases/latest) · [Module installation](https://docs.virtocommerce.org/platform/user-guide/modules-installation/) · [Deploying a module from source](https://docs.virtocommerce.org/platform/developer-guide/Tutorials-and-How-tos/Tutorials/deploy-module-from-source-code/)

## License

Copyright (c) Virto Solutions LTD. All rights reserved.

Licensed under the Virto Commerce Open Software License (the "License"); you may not use this file except in compliance with the License. You may obtain a copy of the License at

http://virtocommerce.com/opensourcelicense

Unless required by applicable law or agreed to in writing, software distributed under the License is distributed on an "AS IS" BASIS, WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
