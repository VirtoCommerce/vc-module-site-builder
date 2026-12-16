# Connect GitHub

Connect the platform to GitHub once, so that every site keeps the versions of its pages, templates and theme in a private repository of its own, and editors get [version history](../editor/history.md). How the versions are stored: [History on GitHub](../developer/history.md).

## How it is organised

| Level | What | Where it lives |
|---|---|---|
| Environment (once) | The GitHub connection: a GitHub App and the organization that holds the site repositories | The **Version history** blade for **All sites**, opened from the Sites panel (the one-click setup), or `SiteBuilder:GitContent` in configuration — which wins when complete |
| Site | Its repository, `{Organization}/{RepositoryPrefix}{storeId}` (e.g. `Acme-Sites/site-b2b-store`), and the on/off switch | Created by the module; the switch is the store setting *Publish pages through Git* |

Use **one organization per environment** (for example `Acme-Sites` and `Acme-Sites-Staging`): a production database
restored into staging must not create or archive repositories in production's organization.

## Set it up in one click

1. In the Admin Shell (`/apps/admin-shell/`), not the classic admin, open **Sites** in the menu and click the
   **Set up history** widget (it reads **History on** once the platform is connected). The **Version history** blade
   for **All sites** opens. A site's own **History** widget offers **Set up history** too while the platform has no
   connection.
2. Enter the GitHub organization for this environment's sites (create one on GitHub first if needed) and select
   **Create GitHub App**. It takes the *Update settings* permission, since it connects the whole platform.
3. GitHub opens in a new tab with the App ready to create — private, with Administration, Contents and Pull requests
   *Read and write* and no webhook. Select **Create GitHub App**. You must be an owner of the organization.
4. GitHub hands the App's id and private key to the platform and asks you to **install** the App: install it on the
   organization with access to **all repositories**, so repositories created later are covered.
5. GitHub brings you back to the admin page you started from, where **Version history** shows the organization, the App
   and every site with its repository. Open a site's **History** and select **Enable history**: the site's repository
   is created and every later save is a version.

From then on, every new site gets its repository and history straight away; existing sites are turned on one by one
from their **History** panel, or from **Enable history** in the designer.

**Where the App is kept.** The platform keeps the App's id, name, organization and private key in one hidden platform
setting, encrypted with the platform's ASP.NET data protection keys. Those keys are not in the database — the platform
keeps them in Redis when it has Redis, else in the server's own key folder — so a database restored on another
environment cannot use the App there (the panel says so and offers the setup again). On a server without Redis whose
key folder is not kept across deployments (a container without a volume for it), every redeployment loses the keys and
the setup has to be run again; give such servers Redis, or configure the connection instead (below). Moving a running
installation to Redis starts a new key ring too, so run the setup once more after the move. The callback addresses
GitHub is given are built from the address the admin is opened on; behind a reverse proxy, make sure the platform sees
the public scheme and host (forwarded headers).

## Set it up in configuration

Configuration takes precedence over the one-click setup whenever it holds a complete connection, and the admin then
does not offer the setup.

1. Create a GitHub organization for the sites of this environment.
2. In it, create a **GitHub App** with these repository permissions, all *Read and write*: **Administration** (to create
   and archive repositories), **Contents** and **Pull requests**. It needs no webhook.
3. Install the App on the organization with access to **all repositories** (repositories created later must be
   covered), and generate a private key.
4. Configure the platform and restart it:

   ```
   SiteBuilder__GitContent__Enabled=true
   SiteBuilder__GitContent__Organization=Acme-Sites
   SiteBuilder__GitContent__AppId=123456
   SiteBuilder__GitContent__PrivateKey=-----BEGIN PRIVATE KEY-----\n...\n-----END PRIVATE KEY-----
   SiteBuilder__GitContent__BaseBranch=main
   SiteBuilder__GitContent__AutoCreateRepositories=true   # optional: new sites get their repository at once
   SiteBuilder__GitContent__RepositoryPrefix=site-         # optional, the default
   ```

   The private key may be written on one line with `\n` escapes.
5. Open **Sites → a site → History** in the admin and select **Test connection**, then **Enable history**.

Without a `BaseBranch` in configuration, the one-click setup uses `main`.

## What happens when

- **Enable history** (or a new site, with the one-click setup or `AutoCreateRepositories`): the site's repository is created — private, with a first
  commit — or adopted, and marked as the site's, when it exists, and the base branch (and `ReleaseBranch`, when configured) is made ready. The
  repository's description, `Page Builder content of store {storeId}`, marks it as the module's.
- **First save** of a site that is on but has no repository yet creates it, so nothing fails on a missing branch.
- **Publish / Unpublish**: the work branch is merged into the base branch, then the platform writes (or removes) the
  live page from what the base branch holds. Publishing or unpublishing again repairs a live write that failed
  after its merge.
- **Turn off history**: pages are saved to the platform's storage again; the repository and its history stay.
- **Site deleted**: its repository is archived — only a repository marked as that site's, one the module created or
  took over for it. Restoring the site
  under the same id brings the repository back.

## A site with its own repository

A site can use an existing repository instead: set the store setting **Git repository** to `owner/name`. The module
uses it but never creates, adopts or archives it. With the App, the App must be installed on that owner too.

The platform accepts only a repository listed in `AllowedRepositories`, or the shared `Repository`:

```
SiteBuilder__GitContent__AllowedRepositories__0=acme/website
SiteBuilder__GitContent__AllowedRepositories__1=acme-content/*
```

An entry is `owner/name` or `owner/*`, and case does not matter. `owner/*` trusts every repository of that owner,
including ones nothing marks as a site's. The list is empty by default, so nothing beyond the shared repository is
allowed. A site with the switch on that names anything else gets an error on save and publish until the setting or the
list is corrected; its pages do not fall back to the platform's storage.

Such a repository, like the shared one, is taken live by its own deployment from its base branch, so the platform writes no live pages for it, and it holds no history of database
pages or theme files. A repository the module created for another store is refused, whichever way a site names it.

## One repository for every store

Setting `Repository` instead of `Organization` keeps one repository for every store, with a token (`Token`) or the App. To move to one repository per site, first set each git-enabled store's **Git repository** to the
shared repository, then replace `Repository` with `Organization` and list the shared repository in
`AllowedRepositories`. `Repository` and `Organization` cannot be set together.

## Good to know

- `SiteBuilder__GitContent__Enabled=false` switches the git flow off for every store, the one-click setup's App
  included.
- Auto-merge stays off on the site repositories: the merge then happens inside the publish request, which is where the
  live page is written. A repository with required checks finishes publishing on the next Publish. A pull request
  merged on GitHub instead leaves the live page behind: the builder offers Publish, or Unpublish, again, which brings
  it in line.
- Changing `RepositoryPrefix` after repositories exist points sites without their own setting at new, empty
  repositories.
- GitHub's rate limit is shared by all sites of an installation; page reads and version lists are cached.


<br>
<br>
********

<div style="display: flex; justify-content: space-between;">
    <a href="../setup">← Install and set up </a>
    <a href="../ai-agents">AI agents →</a>
</div>
