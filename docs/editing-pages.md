# Editing and Saving Pages

This page is for the people who edit pages, templates and the theme in the designer: how to change a text right in the preview, what **Save** and **Publish** do, what happens when two people save the same page, and how unsaved changes survive a lost sign-in.

## Edit a text in the preview

The inspector is on when the designer opens: a click in the preview selects the section under the pointer. **Turn off the inspector** and **Turn on the inspector**, above the preview, switch it (Shift+I).

1. Click a text in the preview, for example a heading, a button label or the announcement in the header. Its section is selected, its settings open on the right, and the text gets a frame.
1. Type. The section's settings follow as you type.
1. Press Esc, or click outside the text, to finish. In a one-line text, Enter finishes too; in a text of several lines, Enter starts a line.

**Undo** takes an edit back. While you type, a heading the storefront shows in capitals shows the letters as you type them.

What can be edited in place:

* Plain texts of a section or of a block: titles, headings, labels, the announcement, the copyright line.
* Rich text, Markdown, links and images are edited in the settings on the right.
* The texts of the header and footer need the permission to edit the theme (`builder:theme`). Without it, an edit there is not taken, and the text goes back to what it was.

A text that has a version per language is edited in the language the preview shows: the page's language, or, for a template, the header and the footer, the language picked with the language button above the preview (**Language of the texts**).

## Save and publish

| Action | What it does |
|---|---|
| **Save** (Ctrl+S) | Keeps everything you changed as drafts, in one step: the page or template, and the theme parts you touched (header, footer, brand, colors, fonts and styles, template rules). The preview shows drafts; customers do not. |
| **Publish** | Puts the page's draft live. Theme drafts stay drafts. |
| **Publish theme** | Puts every theme draft live at once, including the drafts other people saved: see [Publish the theme](header-footer-and-brand.md#publish-the-theme). |
| **Unpublish** | Takes the page off the storefront. |
| **Discard all changes** | Lists the saved drafts and lets you pick the ones to throw away: each goes back to its published version. |
| **Undo**, **Redo** | Take back the last change, or bring it back. |

The status next to the preview tells where the page is: **Unsaved changes**, **Draft**, **Published**, or **Published · draft changes**.

**Publish** and **Publish theme** need the permission to publish (`builder:publish`). **Publish theme** shows how many theme drafts wait, as **Publish theme (3)**, and is available once your changes are saved.

Closing the designer with unsaved changes asks *"You have unsaved changes. Close the designer anyway?"*. Closing anyway drops them.

## When someone else saved the same page

Each Save goes with the version of the page, and of each theme part, that you started from. When someone else saved the same page, template or theme part in the meantime, the designer does not write over their work. It compares what each of you changed since that version, part by part:

* on a page or a template, and in the header and footer: each section, each page setting, and the order of the sections;
* in the theme: each logo, each color, each style, and the rules of each page type.

This applies to the pages of a site's page list, to templates and to the theme.

### Different parts: merged for you

When you changed different parts, **Save** keeps both: it merges your changes with theirs and saves. The message reads *"Someone else saved this meanwhile. Your changes were merged with theirs and saved. They changed: …"*, followed by the parts they changed. The designer then shows the merged version.

### The same part: you choose

When you both changed the same part, nothing is saved yet, and the **Someone else saved changes** dialog opens. Your changes are kept, and nothing is lost. The dialog lists:

* **Changed by both of you: pick the version to keep**: each such part, with your value and theirs, and a choice between **Mine** and **Theirs**, each with what that side did, such as *Mine (changed)*. **Theirs** can't be chosen when they deleted the part.
* **Only you changed (kept by a merge)** and **Only they changed (kept by a merge)**: the parts the merge keeps as they are.

The dialog names a section as the **Sections** list does, so several sections of one type look alike in both places.

Then pick one way out:

| Button | What happens |
|---|---|
| **Merge** | Saves the merge, with the version you picked for each part. It is available once every part has a pick. The message reads *"Your changes were merged with the other version and saved."* |
| **Save over theirs** | Saves your version as it is: what they saved is replaced. |
| **Load their version** | Discards your unsaved changes and shows the page as they saved it. |
| **Cancel** | Closes the dialog. Your changes stay, unsaved. |

If they save again before you merge, the dialog says *"Someone saved again meanwhile: the list is updated."* When the changes can't be compared part by part, the dialog says so and **Merge** can't be used: **Save over theirs**, **Load their version** and **Cancel** remain.

### The AI assistant

When the [AI assistant](ai-assistant.md) changes the page you have open, the designer shows its version if you have no unsaved changes. If you have some, it keeps them and says *"The AI assistant changed this page. Your unsaved edits are kept: save to merge them with its changes."*

## Unsaved changes after a lost sign-in

While you edit, the browser tab keeps a copy of your unsaved changes: the page or template, the header and footer, the brand, the colors, fonts and styles, and the template rules. If your sign-in ends before you save, sign in again and open the page in the same tab. The designer asks **Restore unsaved changes?** and says when the changes were made.

* **Restore** brings them back as unsaved changes. Save them as usual: if someone saved the page in the meantime, the Save merges or asks, as described above.
* **Discard** deletes them for good.
* Closing the dialog decides later: the changes stay in the tab, and the designer asks again the next time you open the page.

The copy belongs to that browser tab and to the user who made the changes. Another tab or browser does not have it, it does not outlive the tab, and another user who signs in in the tab removes it. Closing the designer and answering yes to *"Close the designer anyway?"* drops it too.


<br>
<br>
********

<div style="display: flex; justify-content: space-between;">
    <a href="../create-landing-page">← Getting started </a>
    <a href="../templates-and-rules">Templates and rules →</a>
</div>
