# Edit Pages

How to build a page from sections in the designer, set up the page, and save and publish it.

## The designer

* On the left, **Sections** lists the page's sections between the header and the footer. **Theme** edits the [theme](theme.md), and **Shared** lists the shared components.
* In the middle is the preview of the storefront. The bar above it switches between the page and the [templates](templates.md), and sets the **Preview size** (**Desktop**, **Tablet**, **Mobile**) and the **Light or dark theme**.
* On the right are the settings of what you selected, on the **Content** tab and the other tabs the section has.

## Work with sections and blocks

1. To add a section, click **Add section**, type in **Search sections** if the list is long, and pick one.
1. To change a section, select it in the list or in the preview. Its settings open on the right. A section that holds blocks lists them there, with **Add block**.
1. To change the order, drag a section or block in the list.
1. **More actions** on a section or block offers **Duplicate**, **Copy**, **Paste**, **Hide** or **Show**, and **Remove**. A copied section can be pasted on any page of the site.
1. To act on several sections at once, click **Select** above the list, tick the sections, and click **Delete** or **Save as shared component**.

A shared component is a group of sections that several pages use. Editing it changes it on every page that uses it.

* **Shared**, on the left, lists the components: **Add to page** places one, **Edit** opens it.
* On a page, **Detach** replaces a shared component with a copy of its sections that only this page uses.
* Shared components go on pages only, not into templates.

## Edit a text in the preview

The inspector is on when the designer opens: a click in the preview selects the section under the pointer. **Turn off the inspector** and **Turn on the inspector**, above the preview, switch it (Shift+I).

1. Click a text in the preview, for example a heading, a button label or the announcement in the header. Its section is selected, its settings open on the right, and the text gets a frame.
1. Type. The section's settings follow as you type.
1. Press Esc, or click outside the text, to finish. In a one-line text, Enter finishes too; in a text of several lines, Enter starts a line.

**Undo** takes an edit back. While you type, a heading the storefront shows in capitals shows the letters as you type them.

* Plain texts of a section or a block can be edited in place: titles, headings, labels, the announcement, the copyright line.
* Rich text, Markdown, links and images are edited in the settings on the right.
* The texts of the header and footer need the permission **Allow to edit theme settings**. Without it, an edit there is not taken, and the text goes back to what it was.

A text that has a version per language is edited in the language the preview shows ([Texts in each language](theme.md#texts-in-each-language)).

## Page settings

Most page settings are in the page's details. In the store's **Pages** tab, a click on a page opens it in the designer; the **Page details** icon of its row opens its details:

| Setting | What it does |
|---|---|
| **Name** | The page's name in the back office. |
| **Permalink** | The page's address on the storefront. |
| **Language** | The language the page is for. |
| **Search engine listing** | **Page title**, **Meta description** and **Meta keywords** for search engines. |
| **Personalization & Access control** | **Visibility**: off, the page is shown to registered users only. **User groups** and **Organization** limit the page to them. |
| **Scheduling** | **Start date**, when the page becomes visible, and **End date**, when it becomes hidden. |

**Personalization & Access control** and **Scheduling** are under **Advanced options**. Click **Save** after a change.

In the designer, **Page settings** at the top of **Sections** holds the page's **Template** and **Layout** ([Choose a template for one page](templates.md#choose-a-template-for-one-page)). The storefront may add rows of its own there, such as **Page Header**, with the same search engine fields.

Several pages can share a permalink when they are for different visitors or dates. When another page is already published at the permalink for the same visitors, **Publish** lists it and asks whether to unpublish it. If that page has unpublished changes, publishing is refused until they are published or discarded.

## Save and publish

| Action | What it does |
|---|---|
| **Save** (Ctrl+S) | Keeps everything you changed as drafts, in one step: the page or template, and the theme parts you touched (header, footer, brand, colors, fonts and styles, template rules). The preview shows drafts; customers do not. |
| **Preview** | Opens the saved draft on the storefront, in a new browser tab. |
| **Publish** | Puts the page's draft live. Theme drafts stay drafts. |
| **Publish theme** | Puts every theme draft live at once, including the drafts other people saved: see [Publish the theme](theme.md#publish-the-theme). |
| **Unpublish** | Takes the page off the storefront. |
| **Discard all changes** | Throws saved drafts away: see [Discard saved drafts](#discard-saved-drafts). |
| **Undo**, **Redo** | Take back the last change, or bring it back. |

The status next to the preview tells where the page is: **Unsaved changes**, **Draft**, **Published**, or **Published · draft changes**.

* **Preview** and **Publish** are available once your changes are saved. **Unpublish** is available for a published page without draft changes.
* **Publish** and **Publish theme** need the permission **builder:publish**. Without it, save your changes and ask someone who has it to publish them, or ask your administrator for the permission ([Roles and permissions](../admin/setup.md#roles-and-permissions)).
* Closing the designer with unsaved changes asks *"You have unsaved changes. Close the designer anyway?"*. Closing anyway drops them.

### Discard saved drafts

1. Click **Discard all changes**, in the toolbar or at the bottom of **Version history**.
1. Tick the drafts to throw away. Theme parts are not ticked at first: theme drafts are shared by every page, so discarding one also discards what others saved in it.
1. Click **Discard**. Each draft goes back to its published version, and unsaved changes are discarded too.

## When someone else saved the same page

Each Save goes with the version of the page, and of each theme part, that you started from. When someone else saved the same page of the site's page list, template or theme part in the meantime, the designer does not write over their work. It compares what each of you changed since that version, part by part:

* on a page or a template, and in the header and footer: each section, each page setting, and the order of the sections;
* in the theme: each logo, each color, each style, and the rules of each page type.

A page kept as a file is not merged: when someone saved it in the meantime, the designer says *"This page changed while you were editing it. Reopen it to get the latest version; your changes weren't saved."*

**Different parts: merged for you.** When you changed different parts, **Save** keeps both. The message reads *"Someone else saved this meanwhile. Your changes were merged with theirs and saved. They changed: …"*, followed by the parts they changed. The designer then shows the merged version.

**The same part: you choose.** When you both changed the same part, nothing is saved yet, and the **Someone else saved changes** dialog opens. Your changes are kept. The dialog lists:

* **Changed by both of you: pick the version to keep**: each such part, with your value and theirs, and a choice between **Mine** and **Theirs**, each with what that side did, such as *Mine (changed)*. **Theirs** can't be chosen when they deleted the part.
* **Only you changed (kept by a merge)** and **Only they changed (kept by a merge)**: the parts the merge keeps as they are.

The dialog names a section as the **Sections** list does, so several sections of one type look alike in both places. Then pick one way out:

| Button | What happens |
|---|---|
| **Merge** | Saves the merge, with the version you picked for each part. It is available once every part has a pick. The message reads *"Your changes were merged with the other version and saved."* |
| **Save over theirs** | Saves your version as it is: what they saved is replaced. |
| **Load their version** | Discards your unsaved changes and shows the page as they saved it. |
| **Cancel** | Closes the dialog. Your changes stay, unsaved. |

If they save again before you merge, the dialog says *"Someone saved again meanwhile: the list is updated."* When the changes can't be compared part by part, the dialog says so and **Merge** can't be used: **Save over theirs**, **Load their version** and **Cancel** remain.

When the [AI assistant](ai-assistant.md) changes the page you have open, the designer shows its version if you have no unsaved changes. If you have some, it keeps them and says *"The AI assistant changed this page. Your unsaved edits are kept: save to merge them with its changes."*

## Unsaved changes after a lost sign-in

While you edit, the browser tab keeps a copy of your unsaved changes: the page or template, the header and footer, the brand, the colors, fonts and styles, and the template rules. If your sign-in ends before you save, sign in again and open the page in the same tab. The designer asks **Restore unsaved changes?** and says when the changes were made.

* **Restore** brings them back as unsaved changes. Save them as usual: if someone saved the page in the meantime, the Save merges or asks, as described above.
* **Discard** deletes them for good.
* Closing the dialog decides later: the changes stay in the tab, and the designer asks again the next time you open the page.

## Good to know

* The copy of unsaved changes belongs to that browser tab and to the user who made them. Another tab or browser does not have it, it does not outlive the tab, and another user who signs in in the tab removes it. Closing the designer and answering yes to *"Close the designer anyway?"* drops it too.
* An archived page can't be edited in the designer until it is restored.
* **Clone**, in the page's details, copies the page. The copy's name gets *(copy)* and its permalink *-copy*; when an earlier copy uses them, the next free number is taken: *(copy 2)* and *-copy-2*.


<br>
<br>
********

<div style="display: flex; justify-content: space-between;">
    <a href="../getting-started">← Getting started </a>
    <a href="../templates">Templates →</a>
</div>
