# Connect GitHub

Connect the platform to GitHub once, so every site keeps the versions of its pages, templates and theme in its own private repository, and editors get [version history](../editor/history.md). How the versions are stored: [History on GitHub](../developer/history.md).

## How it is organised

* **Once per environment**: the GitHub connection, a GitHub App and the organization that holds the site repositories. Set it up in the **Version history** blade for **All sites**, opened from the Sites panel ([one click](#set-it-up-in-one-click)), or under `SiteBuilder:GitContent` in [configuration](#set-it-up-in-configuration).
* **Per site**: a repository, `{Organization}/{RepositoryPrefix}{storeId}` (for example `Acme-Sites/site-b2b-store`), which the module creates. The store setting *Publish pages through Git* turns it on or off.

Use **one organization per environment**, for example `Acme-Sites` and `Acme-Sites-Staging`. A production database restored into staging must not create or archive repositories in production's organization.

## Set it up in one click

1. In the Admin Shell (`/apps/admin-shell/`), not the classic Manager, open **Sites** in the menu and click the **Set up history** widget. (It reads **History on** once the platform is connected.) The **Version history** blade for **All sites** opens. While the platform has no connection, a site's own **History** widget offers **Set up history** too.
2. Enter the GitHub organization for this environment's sites (create it on GitHub first if needed), and select **Create GitHub App**. This needs the *Update settings* permission, because it connects the whole platform.
3. GitHub opens in a new tab with the App ready to create: private, with Administration, Contents and Pull requests set to *Read and write*, and no webhook. Select **Create GitHub App**. You must be an owner of the organization.
4. GitHub passes the App's id and private key to the platform and asks you to **install** the App. Install it on the organization with access to **all repositories**, so repositories created later are covered.
5. GitHub returns you to the admin page you started from. **Version history** shows the organization, the App, and every site with its repository. Open a site's **History** and select **Enable history**. The site's repository is created, and every later save is a version.

After that, every site you add gets its repository and history at once. Turn on existing sites one by one, from their **History** panel or with **Enable history** in the designer.

Without a `BaseBranch` in configuration, the one-click setup uses `main`.

### Where the App is kept

The platform keeps the App's id, name, organization and private key in one hidden platform setting. It encrypts them with the platform's ASP.NET data protection keys. These keys are not in the database: the platform keeps them in Redis when it has Redis, otherwise in the server's own key folder. So:

* A database restored on another environment can't use the App there. The panel says so and offers the setup again.
* A server without Redis whose key folder is not kept across deployments (such as a container without a volume for it) loses the keys on every redeployment, and the setup has to be run again. Give such servers Redis, or [set the connection up in configuration](#set-it-up-in-configuration) instead.
* Moving a running installation to Redis starts a new key ring. Run the setup once more after the move.

The platform builds the callback addresses it gives GitHub from the address the admin is opened on. Behind a reverse proxy, make sure the platform sees the public scheme and host (forwarded headers).

## Set it up in configuration

A complete connection in configuration takes precedence over the one-click setup, and the admin then doesn't offer the setup.

1. Create a GitHub organization for the sites of this environment.
2. In it, create a **GitHub App** with these repository permissions, all *Read and write*: **Administration** (to create and archive repositories), **Contents** and **Pull requests**. It needs no webhook.
3. Install the App on the organization with access to **all repositories**, so repositories created later are covered. Generate a private key.
4. Configure the platform and restart it:

   ```
   SiteBuilder__GitContent__Enabled=true
   SiteBuilder__GitContent__Organization=Acme-Sites
   SiteBuilder__GitContent__AppId=123456
   SiteBuilder__GitContent__PrivateKey=-----BEGIN PRIVATE KEY-----\n...\n-----END PRIVATE KEY-----
   SiteBuilder__GitContent__BaseBranch=main
   SiteBuilder__GitContent__AutoCreateRepositories=true   # optional: new sites get their repository at once
   SiteBuilder__GitContent__RepositoryPrefix=site-         # optional, the default
   SiteBuilder__GitContent__ReleaseBranch=production       # optional: see Promote to production
   ```

   You can write the private key on one line with `\n` escapes. For GitHub Enterprise, also set `ApiUrl` (by default `https://api.github.com/`) and `GraphQlUrl` (by default `https://api.github.com/graphql`) to your server's REST and GraphQL addresses.
5. In the admin, open **Sites → a site → History**, select **Test connection**, then **Enable history**.

## What happens when

- **Enable history**, or a site is added with the one-click setup or `AutoCreateRepositories`: the module creates the site's repository, private and with a first commit. If the repository exists, the module adopts it and marks it as the site's. It makes the base branch ready, and `ReleaseBranch` when configured. The repository's description, `Page Builder content of store {storeId}`, marks it as the module's.
- **First save** of a site that has history on but no repository yet creates the repository, so nothing fails on a missing branch.
- **Publish / Unpublish**: the work branch is merged into the base branch. Then the platform writes (or removes) the live page from what the base branch holds. If the live write fails after the merge, publish or unpublish again to repair it.
- **Old draft files**: a store that kept pages stored as files before history was on still has their old draft files in the content storage. In the classic Manager, **Delete old draft file** on such a page removes it and leaves the page alone. It keeps a draft that is the page's only copy, or that holds changes the published page doesn't have. It needs `builder:delete`.
- **Turn off history**: pages are saved to the platform's storage again. The repository and its history stay.
- **Site deleted**: its repository is archived, but only a repository marked as that site's, one the module created or took over for it. Restoring the site under the same id brings the repository back.

## Promote to production

Use this when a production environment deploys the pages stored as files from its own branch of each site's repository.

1. Set `ReleaseBranch` to that branch. It must differ from `BaseBranch`. With the connection set in configuration, the platform doesn't start if both name the same branch.
1. Give the people who may change production `builder:promote` ([Roles and permissions](setup.md#roles-and-permissions)).

In the designer, pages stored as files then have **Promote to production**. It works on a published page without draft changes whose production version is behind. It places the page's file, as the base branch holds it, onto the release branch through a pull request. Only that page goes, never the rest of the base branch. Production updates when the pull request merges.

## A site with its own repository

To use an existing repository for a site, set the store setting **Git repository** to `owner/name`. The module uses it, but never creates, adopts or archives it. With the App, install the App on that owner too.

The platform accepts only the shared `Repository` or a repository listed in `AllowedRepositories`:

```
SiteBuilder__GitContent__AllowedRepositories__0=acme/website
SiteBuilder__GitContent__AllowedRepositories__1=acme-content/*
```

* An entry is `owner/name` or `owner/*`, and case does not matter. `owner/*` trusts every repository of that owner, including ones not marked as any site's.
* The list is empty by default, so only the shared repository is allowed.
* If a site with *Publish pages through Git* on names any other repository, save and publish fail with an error until you correct the setting or the list. Its pages do not fall back to the platform's storage.
* A repository the module created for another store is refused, however a site names it.

Such a repository, like the shared one, goes live through its own deployment from its base branch. The platform writes no live pages for it, and it holds no history of database pages or theme files.

## One repository for every store

Set `Repository` instead of `Organization` to keep one repository for every store, with a token (`Token`) or the App. `Repository` and `Organization` can't be set together.

To move to one repository per site:

1. Set each git-enabled store's **Git repository** to the shared repository.
1. Replace `Repository` with `Organization`.
1. List the shared repository in `AllowedRepositories`.

## Good to know

- `SiteBuilder__GitContent__Enabled=false` turns the git flow off for every store, including the App from the one-click setup.
- Leave auto-merge off on the site repositories, as GitHub creates them. The platform writes the live page only when **Publish** itself merges the change. With auto-merge on, a publish that waits for required checks is merged later by GitHub, and the live page stays behind. With it off, such a publish finishes on the next **Publish** once the checks pass. A pull request merged on GitHub, by hand or by auto-merge, leaves the live page behind until someone publishes or unpublishes the page again in the designer.
- Changing `RepositoryPrefix` after repositories exist points sites without their own **Git repository** setting at different, empty repositories.
- All sites of an installation share GitHub's rate limit. Page reads and version lists are cached.


<br>
<br>
********

<div style="display: flex; justify-content: space-between;">
    <a href="../setup">← Install and set up </a>
    <a href="../../ai-agents">AI agents →</a>
</div>
