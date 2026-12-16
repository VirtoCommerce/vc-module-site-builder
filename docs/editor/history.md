# History

How to see the earlier versions of a page, a template or the theme, preview one, and bring it back.

## Is history on?

Version history keeps the versions in GitHub, in a private repository of the site's own. Look at the designer's toolbar:

| You see | It means |
|---|---|
| **Version history** | History is on. |
| **Enable history** | History is off for the site. The button opens the site's history settings, where you can turn it on. While the platform is not connected to GitHub, they say so. |
| Neither | The site uses a repository set up by hand: the pages of its page list, its templates and its theme have no version history. Its pages kept as files do. |

Connecting the platform to GitHub is a task for its administrator: ask them to [connect GitHub](../admin/github.md). Without version history, saving, publishing and discarding work the same; only earlier versions are not kept.

## Read the list

1. Open a page or a template in the designer.
1. Click **Version history**.

The panel lists, newest first, the versions that changed the page or template you have open, or a theme part the designer shows with it: the header and footer, the brand, the colors, the fonts and styles, and, with a template open, the template rules. Each version shows:

* what happened, and to what: *Saved*, *Published*, *Restored …* or *Discarded unpublished changes*, followed by the parts it changed, such as *Saved · Template, Header*;
* **Latest** on the newest version, and **Published** on the version that is live;
* a short version number, the date and time, and who made it.

**Show older versions** loads more.

## Preview a version

1. Click **Preview** on a version. The preview shows it, with the bar *Viewing version … · date*, **Restore** and **Back to draft**.
1. Click **Back to draft** to return.

While a version is shown, the preview can't be edited, and selecting a section goes back to the draft. The preview shows the page or template, the header and the footer as of that version, and the other theme parts as they are at the moment. A version that changed only the brand, the colors, the fonts and styles or the rules has no **Preview** for that reason.

## Restore a version

1. Save or discard your unsaved changes first. While there are any, the panel says so at its top, with **Save** and **Discard**, and **Restore** is not available.
1. Click **Restore** on the version, and confirm *"Make version … your draft? Publish it afterwards to put it live."*
1. The parts that version changed come back as drafts. Check them in the preview.
1. Click **Publish** for the page, and **Publish theme** for templates and theme parts.

To roll back a page that went live with a mistake, restore the last good version and publish it.

## Good to know

* Each **Save** is one version, holding every part you changed in it. A publication, a restore and a discard are a version each too.
* Nothing is lost by a restore: the restore is itself a version, so the drafts it replaced stay in the list.
* Restoring a part needs the same permission as saving it. Without it, **Restore** is not available and names the parts you may not change.
* To throw saved drafts away instead, see [Discard saved drafts](pages.md#discard-saved-drafts).
* A version is recorded after the save itself. If GitHub does not answer, the save stands and the history misses that version.
* A page kept as a file, such as one made in the classic Manager with **Design page**, has a history of its own when its store keeps pages in GitHub, in the site's repository or one set up by hand. Each **Save** is a version on your own work branch, marked **Your draft**, and **Publish** merges it into the site's repository. **Preview** opens such a version on the storefront in a new tab, and **Restore** makes it your draft, which you then publish.


<br>
<br>
********

<div style="display: flex; justify-content: space-between;">
    <a href="../languages">← Languages </a>
    <a href="../ai-assistant">AI assistant →</a>
</div>
