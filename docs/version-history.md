# Version History

The designer keeps every saved version of a page, a template and the theme, and can show and bring back any of them. Version history needs the platform to be connected to GitHub: each site keeps its versions in a private repository of its own ([Sites on GitHub](sites-on-github.md)). A platform without a GitHub connection has no version history.

## When it is there

| The site | In the designer's toolbar |
|---|---|
| History is on | **Version history** |
| History is off, or the platform is not connected to GitHub | **Enable history**, which opens the site's history settings. While the platform is not connected, they ask to connect it first. |
| The site uses a repository set up by hand | Nothing: the site's pages and theme have no version history |

Without version history, saving, publishing and discarding work the same; only earlier versions are not kept. Connecting the platform to GitHub is a task for its administrator: see [Sites on GitHub](sites-on-github.md).

## What a version is

Each **Save** is one version, holding every part you changed in it: the page or the template, and the theme parts you changed with it. A publication, a restore and a discard are a version each too.

A version is recorded after the save itself. If GitHub does not answer, the save stands and the history misses that version.

## Read the list

Open a page or a template in the designer and click **Version history**. The panel lists, newest first, the versions that changed the page or template you have open, or a theme part the designer shows with it: the header and footer, the brand, the colors, the fonts and styles, and, with a template open, the template rules.

Each version shows:

* what happened, and to what: *Saved*, *Published*, *Restored …* or *Discarded unpublished changes*, followed by the parts it changed, such as *Saved · Template, Header*;
* **Latest** on the newest version, and **Published** on the version that is live;
* a short version number, the date and time, and who made it.

**Show older versions** loads more.

## Preview a version

**Preview** shows the version in the designer's preview, with the bar *Viewing version … · date*, **Restore** and **Back to draft**. While a version is shown, the preview can't be edited, and selecting a section goes back to the draft.

The preview shows the page or template, the header and the footer as of that version, and the other theme parts as they are at the moment. A version that changed only the brand, the colors, the fonts and styles or the rules has no **Preview** for that reason.

## Restore a version

1. Save or discard your unsaved changes first. While there are any, the panel says so at its top, with **Save** and **Discard**, and **Restore** is not available.
1. Click **Restore** on the version, and confirm *"Make version … your draft? Publish it afterwards to put it live."*
1. The parts that version changed come back as drafts. Check them in the preview.
1. Click **Publish** for the page, and **Publish theme** for templates and theme parts.

Nothing is lost: the restore is itself a version, so the drafts it replaced stay in the list. Restoring a part needs the same permission as saving it: without it, **Restore** is not available and names the parts you may not change.

To roll back a page that went live with a mistake, restore the last good version and publish it.

## Discard unpublished changes

**Discard all changes**, at the bottom of the panel or in the toolbar, lists the saved drafts and lets you pick the ones to throw away: each goes back to its published version. A discard is a version as well.

## Pages kept as files

A page kept as a file, such as one made in the classic Manager with **Design page**, has a history of its own when its store keeps pages in git. Each **Save** is a version on your own work branch, marked **Your draft**, and **Publish** merges it into the site's repository. **Preview** opens the version on the storefront in a browser tab, and **Restore** makes it your draft, which you then publish.

## For developers

How the versions are stored, and how to connect the platform and the sites to GitHub: [Sites on GitHub](sites-on-github.md). The endpoints for pages and theme files: [History API](contracts/history-api.md).

Pages kept as files have their own endpoints:

| Endpoint | What it does |
|---|---|
| `GET api/site-builder/git/history?storeId&path&type&take&after` | The page's versions, published and not |
| `POST api/site-builder/git/restore-version?storeId&path&type&sha` | Writes the version's content to the caller's work branch |
| `GET api/site-builder/git/preview?storeId&path&type&ref=<sha>` | Redirects to the storefront preview of one version |


<br>
<br>
********

<div style="display: flex; justify-content: space-between;">
    <a href="../ai-assistant">← AI Assistant </a>
    <a href="../sites-on-github">Sites on GitHub →</a>
</div>
