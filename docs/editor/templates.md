# Templates

Change what every product, category or content page shows around its own content, and give some pages a template of their own.

A template holds the sections above and below a product, a category's product list, or a content page. Template rules decide which template each page gets. For example, printers can get a template with a cartridge offer while other products keep the default one.

![A product template with its template rules](../media/site-builder-template-rules.png)

## Kinds of templates

| Templates | Used by | Main section |
|---|---|---|
| **Product templates** | Product pages | **Product**: the product itself |
| **Category templates** | Category pages | **Product listing**: the category's products, with filters and sorting |
| **Page templates** | Content pages, including pages stored as files | **Page content**: the page's own sections |

* Each kind has a **Default** template. A page gets it unless a rule picks another one. You can add your own templates of each kind.
* A template always keeps its main section. You can't remove or hide it.
* Templates and their rules need the permission `builder:templates`. Without it, the designer has no template switcher. Ask your administrator for it ([Roles and permissions](../admin/setup.md#roles-and-permissions)).

## Open a template

You edit templates in the designer, from any page.

1. Open a page in the designer.
1. Click the switcher at the left of the bar above the preview. It shows **Pages** and the name of the page.
1. Pick a template under **Product templates**, **Category templates** or **Page templates**.
1. To go back to the page, pick it under **Pages** in the switcher.

* The preview shows the template with a product, a category or a page of the store. **Preview with** picks another one.
* **Site uses: …** shows which template the site gives that product, and which rule picks it. The preview still shows the template you edit.
* A **Default** template that isn't saved yet opens as the storefront's built-in one. The site shows that built-in layout until you save and publish the template.

## Edit a template

Edit a template like a page: add, move, copy, hide and remove sections, and change their settings ([Edit pages](pages.md#work-with-sections-and-blocks)).

* On a product template, the **Product** section's **Variations** setting shows a product's variations as a sortable table with filters (B2B) or as options (B2C).
* **Save** keeps the template as a draft. A template has no **Publish** of its own. It goes live with **Publish theme** ([Publish the theme](theme.md#publish-the-theme)).

## Create a template

1. In the switcher, under the kind you need, click **Create template (copy of default)**.
1. Name the template after the pages it's for, such as *Printers*. The name needs Latin letters or digits. **Saved as**, under the field, shows the file the template is saved as.
1. Click **Create**. The template opens as a draft copy of the **Default** template of its kind.
1. Change it and click **Save**.
1. Add the [rules](#template-rules) that pick it, and save them.
1. Click **Publish theme**.

## Delete a template

You can delete your own templates, but not the **Default** ones.

1. Click the bin next to the template in the switcher, and confirm.
1. If template rules or pages still name the template, the designer lists them and keeps the template. Remove those rules, change those pages, and try again. A template that the storefront also has built in is deleted anyway, and those rules and pages get the built-in one.

* A deleted template stays in the switcher, marked **Deleted**, and the site uses it until you publish the theme. Until then, **Bring back** restores its published version. Its unpublished changes are lost.
* A template that was never published is deleted for good.

## Template rules

Template rules decide which template each product, category or content page gets. Each kind of page has its own list of rules. The site uses the first rule that is on and whose conditions all hold. If none matches, the page gets the **Default** template.

1. Open a template and click **Template rules** in the toolbar. **Applies to** lists the rules that pick this template.
1. Add a rule. Click a suggestion under **Use this template for**, such as **Products in Printers**, or click **Add rule** and [write one](#write-a-rule). A suggestion goes to the top of the list.
1. Check **Test**. It shows which template the previewed product, category or page gets, and from which rule. It uses the rules as they are in the panel, saved or not.
1. Click **Save**, then **Publish theme**.

* **All product rules** (or category, or page rules) lists every rule of the kind, in order. Drag a rule to change the order. Its switch turns it on and off, the bin removes it, and a click opens it for editing.
* **Not in the theme** marks a rule whose template has no file in the theme. The site then uses the storefront's built-in template of that name. If the storefront has none either, the site skips the rule: the next rule decides, and the **Default** template applies when no rule matches.
* You can edit the rules once the preview has loaded. Until you change them, the default rules apply. The default product rule gives products whose `VirtoFrontend_UI_Layout` property is `B2C` the storefront's B2C product template.

### Write a rule

1. Click **Add rule** and pick the **Template**.
1. Fill in the conditions under **When all of these hold**. Leave a condition empty to skip it. A rule with no conditions matches everything.
1. Click **Save rule**.

| Rules for | Conditions |
|---|---|
| Products | **In categories (and their subcategories)**, **Product type**, **Property** (a name and a value) |
| Categories | **In categories (and their subcategories)** |
| Pages | **Page path** (`*` matches anything, as in `/landing/*`), **Language** (such as `de-DE`, or `de` for every German locale), **Kind of page** (**Designer pages** or **Page files**), **Page setting** (a name and a value) |

* Values must match exactly, letter case and spaces included. A page path ignores letter case, spaces around it, and its leading and trailing `/`. A language ignores letter case.
* **Edit as JSON** shows the whole rules file for editing. **Apply** checks it and goes back to the list.

## Choose a template for one page

A content page can name its own page template, whatever the rules say.

1. Open the page in the designer.
1. Click **Page settings** at the top of the **Sections** list.
1. In **Template**, type the key of a page template, such as `page.landing`. Leave it empty to let the template rules choose.

* The key is `page.` followed by the template's name in small letters, with hyphens between the words. A page template created as *Spring sale* has the key `page.spring-sale`. **Saved as** shows it, in the file name, when you create the template.
* The **Layout** of the page is set in the same place ([Layouts](#layouts)).

## Layouts

A content page's layout says what the site shows around it.

| Layout | What the page shows |
|---|---|
| **Full** | The site's header and footer |
| **Minimal** | The logo only |
| **Blank** | Just the page |

1. Open a page template and click **Page settings**.
1. Pick the **Layout**. **Full** is the default.

* A page can set its own **Layout** in its **Page settings**. It wins over its template's. Leave it empty to take the template's.
* Product, category, cart, checkout and account pages keep their own layout.


<br>
<br>
********

<div style="display: flex; justify-content: space-between;">
    <a href="../pages">← Edit pages </a>
    <a href="../theme">Theme →</a>
</div>
