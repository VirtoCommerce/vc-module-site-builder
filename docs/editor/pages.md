# Edit Pages

Build a page from sections, set it up, and save and publish it.

## The designer

The designer has three parts.

* On the left, **Sections** lists the page's sections. **Theme** edits the [theme](theme.md), and **Shared** lists the shared components.
* In the middle is the storefront preview. The bar above it switches to the [templates](templates.md) and sets the **Preview size** and the **Light or dark theme**.
* On the right are the settings of what you select.

**Preview as**, above the preview, shows the page as a customer sees it: pick one of the store's preview customers. It is there when your role has `builder:preview-as` and your administrator has listed preview customers ([Preview as a customer](../admin/setup.md#preview-as-a-customer)). While a customer is picked, the preview takes no clicks. If the preview can't show the page as that customer, the designer says so and shows it as an anonymous visitor.

## Work with sections and blocks

A page is a stack of sections, and some sections hold blocks.

1. To add a section, click **Add section** and pick one. If the list is long, type in **Search sections**.
1. To change a section, select it in the list or in the preview. Its settings open on the right. If it holds blocks, they are listed there, with **Add block**.
1. To change the order, drag a section or block in the list.
1. Open **More actions** on a section or block to **Duplicate**, **Copy**, **Paste**, **Hide** or **Show**, or **Remove** it. You can paste a copied section on any page of the site.
1. To delete several sections at once, click **Select** above the list, tick them, and click **Delete**. **Save as shared component** works the same way.

### Shared components

A shared component is a group of sections that several pages use. When you edit it, it changes on every page that uses it.

* Under **Shared**, **Add to page** places a component on the page, and **Edit** opens it.
* On a page, **Detach** replaces a shared component with a copy of its sections that only this page uses.
* Shared components go on pages only, not into templates.
* To rename or delete a shared component, click **Shared components** in the toolbar of the store's **Pages** tab. A component that a page uses can't be deleted: remove it from those pages first. Renaming needs `builder:shared-components:update`, and deleting needs `builder:shared-components:delete`.

## Edit a text in the preview

The quickest way to change a heading or a label is to type over it in the preview.

1. Click the text in the preview, such as a heading, a button label or the announcement in the header. Its settings open on the right.
1. Type.
1. Press Esc, or click outside the text, to finish.

* Clicks in the preview select things while the inspector is on. It is on when the designer opens. **Turn off the inspector** and **Turn on the inspector**, above the preview, switch it (Shift+I).
* You can type over plain texts, such as titles, headings, labels and the copyright line. Edit rich text, Markdown, links and images in the settings on the right.
* Texts of the header and footer need the permission `builder:theme`. Without it, your edit there is not kept. These texts can also differ by language ([Texts in each language](theme.md#texts-in-each-language)).

## The list of pages

The store's **Pages** tab sorts the pages into views:

| View | Pages |
|---|---|
| **Draft** | Not published yet |
| **Pending** | Published, waiting for their **Start date** |
| **Active** | Published and on the storefront |
| **Archived** | Archived, or past their **End date** |
| **All Pages** | All of them |

* **Archive**, in the page's row or its details, takes the page off the storefront. It needs `builder:delete`. An archived page can't be edited, cloned or brought back.
* **Save content**, in the page's details, downloads the page and its settings as a file. **Load content**, in the **Draft** view, opens a new page from such a file: check its settings and save it. This is also the way to reuse an archived page.

## Images and files

Images and other files of the store are in the **Assets Library**. Click **Assets** in the toolbar of the **Pages** tab. A setting that takes a file has **Select**, which picks from the same library.

* **Upload** adds files to the open folder. You can also drop them on the list. **Create folder** makes a folder, named in lowercase letters, numbers, spaces and single dashes.
* Click a file to see its URL, with **Copy URL**, and **Used in**: the pages and shared components that use it.
* **Replace**, in the file's details, changes the file itself, and so does an upload under a name the folder already has. Every page that uses the file shows the new one at once, published pages too, with no **Publish**. **Replace** doesn't ask first. An upload under an existing name asks, says how many items use the file, and offers **Upload as** another name.
* **Delete** removes the file at once, from published pages too. It can't be undone. The library first tells you how many items use the file.
* Uploading and replacing need `platform:asset:create`, and deleting needs `platform:asset:delete`.

## Page settings

Page settings hold the page's address, its search listing, and who sees it when.

1. In the store's **Pages** tab, click the **Page details** icon in the page's row.
1. Change the settings you need. **Personalization & Access control** and **Scheduling** are under **Advanced options**.
1. Click **Save**.

* **Permalink** is the page's address on the storefront.
* Turn **Visibility** off to show the page to registered users only. **User groups** and **Organization** limit the page to them.
* **Start date** is when the page becomes visible, and **End date** is when it becomes hidden.
* The page's template and layout are set in the designer, under **Page settings** at the top of **Sections** ([Choose a template for one page](templates.md#choose-a-template-for-one-page)).
* Several pages can share a permalink if they are for different visitors or dates. If another page is already published at the permalink for the same visitors, **Publish** offers to unpublish it. If that page has unpublished changes, publish or discard them first.
* **Clone**, in the page's details, copies the page.

## Save and publish

Your changes reach customers in two steps: save them as drafts, then publish them.

| Action | What it does |
|---|---|
| **Save** (Ctrl+S) | Keeps all your changes as drafts, including the theme parts you touched. Customers don't see drafts. |
| **Preview** | Opens the saved draft on the storefront, in another browser tab. |
| **Publish** | Puts the page's draft live. Theme drafts stay drafts. |
| **Publish theme** | Puts the theme drafts live. See [Publish the theme](theme.md#publish-the-theme). |
| **Unpublish** | Takes the page off the storefront. |
| **Discard all changes** | Throws saved drafts away. See [Discard saved drafts](#discard-saved-drafts). |
| **Undo**, **Redo** | Take back the last change, or bring it back. |

The status next to the preview shows where the page is: **Unsaved changes**, **Draft**, **Published**, or **Published · draft changes**.

* **Preview** and **Publish** work once your changes are saved. **Unpublish** works only on a published page without draft changes.
* **Publish** and **Publish theme** need the permission `builder:publish`. Without it, save your changes and ask someone who has it to publish them. Or ask your administrator for the permission ([Roles and permissions](../admin/setup.md#roles-and-permissions)).
* If you close the designer with unsaved changes, it asks first. Closing anyway drops them.

### Discard saved drafts

Discard drafts to go back to the published version.

1. Click **Discard all changes**, in the toolbar or at the bottom of **Version history**.
1. Tick the drafts to throw away.
1. Click **Discard**.

* Theme parts are not ticked at first. Theme drafts are shared by every page, so discarding one also discards what others saved in it.
* Each draft goes back to its published version. Unsaved changes are discarded too.

## When someone else saved the same page

If someone else saved the same page, template or theme part while you worked, the designer doesn't write over their work. When you click **Save**, it compares the two versions part by part, such as each section or each color.

* **You changed different parts.** **Save** keeps both and tells you what they changed.
* **You both changed the same part.** Nothing is saved yet, and the **Someone else saved changes** dialog opens. Your changes are kept. For each part you both changed, pick **Mine** or **Theirs**. Then pick one way out:

| Button | What happens |
|---|---|
| **Merge** | Saves the merge, with the version you picked for each part. It works once every part has a pick. |
| **Save over theirs** | Saves your version as it is. What they saved is replaced. |
| **Load their version** | Discards your unsaved changes and shows the page as they saved it. |
| **Cancel** | Closes the dialog. Your changes stay, unsaved. |

* A page stored as a file is not merged. If someone saved it while you worked, your changes are not saved. Reopen the page to get the latest version.
* If the [AI assistant](ai-assistant.md) changes the page you have open, the designer shows its version. If you have unsaved changes, the designer keeps them instead. Save to merge them with the assistant's changes.

## Unsaved changes after a lost sign-in

If your sign-in ends before you save, the browser tab still has your unsaved changes.

1. Sign in again and open the page in the same browser tab.
1. When the designer asks **Restore unsaved changes?**, click **Restore**.
1. Save the changes as usual.

* **Discard** deletes the changes for good. If you close the dialog instead, the designer asks again the next time you open the page.
* The changes live only in that browser tab. Another tab or browser doesn't have them, and they are gone when the tab closes.


<br>
<br>
********

<div style="display: flex; justify-content: space-between;">
    <a href="../getting-started">← Getting started </a>
    <a href="../templates">Templates →</a>
</div>
