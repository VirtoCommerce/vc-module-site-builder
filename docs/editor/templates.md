# Templates

How to change what every product, category or content page shows around its own content, and how to give some pages a template of their own.

A template holds the sections above and below a product, a category's product list, or a content page. Template rules decide which template a page gets: printers, for example, can get a template with a cartridge offer while other products keep the default one.

![A product template with its template rules](../media/site-builder-template-rules.png)

## Kinds of templates

| Templates | Used by | Main section |
|---|---|---|
| **Product templates** | Product pages | **Product**: the product itself |
| **Category templates** | Category pages | **Product listing**: the category's products, with filters and sorting |
| **Page templates** | Content pages: the pages of a site's page list, and pages kept as files | **Page content**: the page's own sections |

Each kind has a **Default** template, which every page of that kind gets unless a rule picks another one. You can add templates of your own to each kind.

Every template keeps its main section: it can't be removed or hidden. When a template lacks it, the **Sections** list says so and offers **Add it**, or **Show it** for a hidden one.

Templates and their rules need the permission **Allow to change template during editing**. Without it, the designer has no template switcher: ask your administrator for it ([Roles and permissions](../admin/setup.md#roles-and-permissions)).

## Open a template

Templates are edited in the designer, from any page.

1. Open a page in the designer.
1. Click the switcher at the left of the bar above the preview, which shows **Pages** and the name of the page. It lists the page under **Pages**, then **Product templates**, **Category templates** and **Page templates**, each template with the number of rules that pick it.
1. Pick a template.

The preview shows the template with a product, a category or a page of the store: **Preview with** picks another one. Next to it, **Site uses: …** tells which template the site gives that product, and why: the number of the rule that picks it, or *no rule matches*. When that is another template than the one you edit, the preview still shows yours.

A **Default** template the theme has no file for opens as the storefront's built-in one, with the note *"This template isn't saved yet: until it's saved and published, the site shows its built-in layout."*

To go back to the page, pick it under **Pages** in the switcher.

## Edit a template

A template is edited like a page: add, move, copy, hide and remove sections, and change their settings. The header and footer show above and below it, as on a page ([Theme](theme.md#header-and-footer)).

On a product template, the **Product** section's **Variations** setting chooses how a product's variations show: as a sortable table with filters (B2B) or as options (B2C).

**Save** keeps the template as a draft. A template has no **Publish** of its own: it goes live with **Publish theme**, together with the rest of the theme.

## Create a template

1. In the switcher, under the kind you need, click **Create template (copy of default)**.
1. Name the template after the pages it's for, such as *Printers*. The name needs Latin letters or digits: the template's file is named after them, as the hint under the field shows (**Saved as** …).
1. Click **Create**. The template is saved as a draft copy of the **Default** template of its kind, and opens.
1. Change it and click **Save**.
1. Add the rules that pick it ([Template rules](#template-rules)), save them, and click **Publish theme**.

## Delete a template

The **Default** templates can't be deleted. To delete one of your own, click the bin next to it in the switcher and confirm.

* While a template rule or a page names the template, it can't be deleted: the message lists them, such as *Template rule 2* or a page's name and address. Remove those rules and change those pages first.
* A deleted template stays in the switcher, marked **Deleted**. The site keeps using it until you publish the theme, and **Bring back** restores it until then. Bringing it back restores its published version: changes it had that were not published are lost.
* A template that was never published is deleted for good, and can't be brought back.

## Template rules

Each kind of page has its own list of rules. For a product, a category or a content page, the site takes the first rule of its kind that is on and whose conditions all hold, and uses the template that rule names. When no rule matches, the page gets the **Default** template.

With a template open, click **Template rules** in the toolbar. The panel has four parts:

* **Applies to**: the rules that pick the template you have open, and **Add rule**. The **Default** template needs no rules.
* **Use this template for**: suggestions taken from the product, category or page in the preview, such as **Products in Printers**, **Products of type Physical**, **Products with BRAND = XEROX**, or **Pages at /landing**. A click adds the rule at the top of the list.
* **All product rules** (or category, or page rules): every rule of the kind, in order. *"The first rule that matches wins. Drag to change the order."* A rule's switch turns it on and off, the bin removes it, and a click opens it for editing. **Not in the theme** marks a rule whose template the theme has no file for: the site then uses its built-in template of that name if it has one. If it has none, the site skips the rule and goes on to the next one, and uses the default when no rule matches.
* **Test**: which template the previewed product, category or page gets, and from which rule. The rules as they are in the panel decide, saved or not.

### Write a rule

**Add rule** opens a form: pick the **Template**, then fill in the conditions under **When all of these hold**. Conditions left empty are not used, and a rule with no conditions matches everything. **Save rule** puts it in the list.

| Rules for | Conditions |
|---|---|
| Products | **In categories (and their subcategories)**, **Product type**, **Property** (a name and a value) |
| Categories | **In categories (and their subcategories)** |
| Pages | **Page path** (`*` matches anything, as in `/landing/*`), **Language** (such as `de-DE`, or `de` for every German locale), **Kind of page** (**Designer pages** or **Page files**), **Page setting** (a name and a value) |

Values must match exactly, letter case and spaces included, with two exceptions. A page path ignores letter case, spaces around it, and its leading and trailing `/`. A language ignores letter case, and a language alone matches each of its regions: `de` matches `de-DE`.

A rule with a condition the site doesn't know never matches, and the form says so.

**Edit as JSON** shows the whole rules file for editing; **Apply** checks it and goes back to the list.

### Save and publish the rules

Rule changes are saved with **Save** and go live with **Publish theme**. The rules can be edited once the preview has loaded, as the site tells the designer which conditions it knows.

While the theme has no rules of its own for a kind of page, the default rules apply, and the panel says so. The default product rule gives products whose `VirtoFrontend_UI_Layout` property is `B2C` the storefront's B2C product template. A change to the list saves it with the theme.

## Choose a template for one page

A content page can name its page template itself, whatever the rules say. Open the page in the designer and click **Page settings** at the top of the **Sections** list:

* **Template**: the key of the page template the page uses, such as `page.landing`. Empty: the template rules choose.
* **Layout**: see below.

The page's own **Template** wins over the rules, and it must name a page template.

The switcher shows templates by name, but the field needs the key: `page.` and the name the template was created with, in small letters, with hyphens between the words. A page template created as *Spring sale* has the key `page.spring-sale`. **Saved as**, under the name when you create a template, shows it too.

## Layouts

A content page has a layout, which says what the site shows around it:

| Layout | What the page shows |
|---|---|
| **Full** | The site's header and footer |
| **Minimal** | The logo only |
| **Blank** | Just the page |

A page template sets the layout of the pages that use it: open the template, click **Page settings**, and pick **Layout**. **Full** is the default. A page can set its own **Layout** in its **Page settings**, which wins over its template's; empty, it takes its template's.

Product, category, cart, checkout and account pages keep their own layout.


<br>
<br>
********

<div style="display: flex; justify-content: space-between;">
    <a href="../pages">← Edit pages </a>
    <a href="../theme">Theme →</a>
</div>
