# History

See the earlier versions of a page, a template or the theme, preview one, and bring it back.

## Is history on?

Version history keeps the versions in a private GitHub repository of the site's own. Look at the designer's toolbar:

| You see | It means |
|---|---|
| **Version history** | History is on. |
| **Enable history** | History is off for the site. The button opens the site's history settings, where you can turn it on. |
| Neither | The site uses a repository set up by hand. Its pages stored as files have history. Its other pages, its templates and its theme don't. |

If the platform is not connected to GitHub, ask your administrator to [connect GitHub](../admin/github.md). Without history, saving, publishing and discarding work the same. Only the earlier versions are not kept.

## Read the list

1. Open a page or a template in the designer.
1. Click **Version history**.

The list shows the versions that changed what you have open, newest first. That includes the header and footer, the brand, the colors, the fonts and styles, and the template rules when a template is open.

* Each version shows what happened, such as *Saved · Template, Header*, when, and who did it.
* **Latest** marks the newest version, and **Published** the version that is live.
* **Show older versions** loads more.

## Preview a version

1. Click **Preview** on a version. The preview shows it, with a bar that names the version, **Restore** and **Back to draft**.
1. Click **Back to draft** to return.

* You can't edit while a version is shown.
* The preview shows the page or template, the header and the footer as they were in that version. It shows the other theme parts as they are today. So a version that changed only the brand, the colors, the fonts and styles or the rules has no **Preview**.

## Restore a version

Restore a version to undo a mistake, even one that is already live.

1. Save or discard your unsaved changes. Until you do, **Restore** is not available.
1. Click **Restore** on the version, and confirm.
1. Check the restored drafts in the preview.
1. Click **Publish** for the page, and **Publish theme** for templates and theme parts.

* Nothing is lost. The restore is itself a version, so the drafts it replaced stay in the list.
* Restoring a part needs the same permission as saving it. Without it, **Restore** is not available and names the parts you may not change.
* To throw saved drafts away instead, see [Discard saved drafts](pages.md#discard-saved-drafts).

## Good to know

* Each **Save** is one version, with every part you changed. Each publication, restore and discard is a version too.
* A page stored as a file ([Getting started](getting-started.md#good-to-know)) has a history of its own if its store keeps pages in GitHub. Each **Save** is a version on your own work branch, marked **Your draft**. **Publish** merges it into the site's repository. **Preview** opens such a version on the storefront in another tab, and **Restore** makes it your draft to publish.
* For such a page, the status next to the preview can also show:
    * **Publishing…**: the publish is under way.
    * **Awaiting merge**: the site's repository checks each change before it goes in, and the checks haven't passed yet. Click **Retry publish** once they pass.
    * **Site not up to date**: the storefront shows an older version than the site's repository holds, for example after someone changed the page on GitHub. Publish or unpublish the page again.
* **Promote to production** sends a published page stored as a file to the production site, where your administrator has set one up ([Promote to production](../admin/github.md#promote-to-production)). It needs `builder:promote`.


<br>
<br>
********

<div style="display: flex; justify-content: space-between;">
    <a href="../languages">← Languages </a>
    <a href="../ai-assistant">AI assistant →</a>
</div>
