# Theme

How to change what every page of the store shares: the header and footer, the logos, the colors, the fonts and styles, and the menus.

The theme is edited in the designer, from any page, and goes live as a whole with **Publish theme**. [Templates and their rules](templates.md) belong to the theme too.

The header, the footer and the **Theme** tab need the permission **Allow to edit theme settings**. Without it, **Sections** has no **Header** and **Footer** groups and there is no **Theme** tab; the preview still shows the header and footer. Ask your administrator for the permission ([Roles and permissions](../admin/setup.md#roles-and-permissions)).

## Header and footer

**Sections** shows the header in the **Header** group, above the page's own sections, and the footer in the **Footer** group, below them. A change there shows on every page whose layout includes the header and footer ([Layouts](templates.md#layouts)).

Each group has its own **Add section**, which offers only the sections that fit there, each of them once:

| Group | Sections |
|---|---|
| **Header** | **Header**, **Announcement bar** |
| **Footer** | **Footer** |

The settings below are those of the Virto Frontend storefront. A storefront of your own may offer other ones.

**Header section**

* **Logo width (px)**: empty, the logo takes the header's height. The logo itself is set in [Brand](#brand).
* **Category menu**: **Show the category menu**, and the **Menu** it shows.
* **Icons**: the **Menu** of the icons next to the search.

**Footer section**

* **Copyright text**: empty, the footer shows the version line.
* **Show the Virto Commerce credit**.
* **Menu** blocks: each is one column of links, with a **Heading**, and a store **Menu** or **Links** of its own. Without any **Menu** block, the footer shows the store's footer links.

The footer shows the logo for dark backgrounds.

### Add an announcement bar

A strip in the header, for a sale or a shipping notice.

1. In the **Header** group, click **Add section** and pick **Announcement bar**.
1. Select its **Announcement** block and type the **Text**, and a **Link** if it should lead somewhere.
1. In the section's settings, pick the **Background color** and the **Text color** among the palette's colors. **Home page only** shows the bar on the home page alone.

### Texts in each language

The texts of the header and footer, such as the announcement, the copyright line and the column headings, can differ by language. On a page of a given language, you edit them in that language. On a template, and on a page with no language of its own, **Language of the texts** above the preview picks the language. Where a language has no text of its own yet, visitors in that language see the text of another language, and the settings name it.

## Menus

A menu is a link list of the store: a name, one list per language under that name, and links in order. The header and footer settings pick a menu by its name.

| Setting | Where the menu shows |
|---|---|
| Header, **Category menu** | The row of links under the search, or the **Catalog** dropdown, as the storefront is set up; on phones, the catalog part of the main menu |
| Header, **Icons** | The icons next to the search. Links to Bulk order, Lists, Orders and Cart keep their icon and count |
| Footer, a **Menu** block | One column of links |

To change the links of a menu:

1. In the classic Manager, open **Content**, find the store, and open **Link lists**.
1. Open the list in the language you need, change its links, and save.

* The sub-links of a link are the link list named exactly as the link, in the same language. The **Catalog** dropdown and the phone menu show one level of them; the row of links and the footer show the first level only. A link that has the name of another list by chance shows that list's links as its sub-links.
* A link list has no draft: a change of its links shows on the storefront at once, wherever the list is named, without **Publish theme**.

## Brand

Open the **Theme** tab, then **Brand**:

| Field | Where it shows |
|---|---|
| **Logo** | On light backgrounds: the header in the light theme |
| **Logo on dark backgrounds** | The footer, and the header in the dark theme |
| **Favicon** | The icon in the browser tab |

Click **Select** to pick a file of the store's asset library, or paste a URL.

## Colors

Open the **Theme** tab, then **Colors**. The **Light theme** and **Dark theme** tabs hold the two palettes. Colors are grouped by family; open a family to change its colors. A color left empty keeps the storefront's own. The palette shows once the preview has loaded.

* Without dark colors, the storefront has no dark theme. Setting a dark color adds one.
* Dark colors apply only together with light ones.
* **Light or dark theme**, above the preview, shows the page in either theme.

### Generate the palettes from your brand colors

**Generate from colors** builds both palettes, header and footer included, from one or two colors, with text that is readable on its background.

1. Enter the **Primary color** and, if you want, a **Second color (optional)**.
1. Click **Generate**. The light and dark palettes are replaced.
1. **Undo**, next to **Generate**, brings the previous palettes back.

### Check the contrast

Below the colors, **Contrast (WCAG AA)** checks the palette as you change it. It lists each text and background pair below the WCAG AA contrast, with its ratio and the ratio it needs, or says *"Every pair checked is readable."* It also counts the pairs below AA in the other palette, and the pairs it can't check because their colors are left to the storefront.

**Publish theme** checks the palettes again, and refuses a palette with a pair below WCAG 2.2 AA. It checks the colors of an announcement bar the same way, in the light and the dark theme.

## Fonts and styles

1. Click **Theme**, then **Fonts and styles**.
1. Add the fonts the theme uses, with **Add font**:
    * **Google Fonts**: write the family as Google Fonts names it, and pick its weights. A weight the family does not have keeps the whole font from loading, and the fallback font shows.
    * **Own file**: write a family name, pick one weight, and select a font file of the asset library (**Select a font file**). Add the same family again for another weight or for italic.
1. Pick the **Text font** and the **Heading font**, and set the other fields: weights, letter case, corner radii, **Content width**, spaces, **Background around the page** and **Shadow of blocks**. An empty field keeps the storefront's own value.
1. Click **Save**. The preview shows each change before you save it; customers see it after **Publish theme**.

* Fields with a length take `px` or `rem`, and a bare number becomes `px`. A value outside the field's range is marked under the field and does not reach the preview; leaving the field puts its last valid value back.
* **Side space** and **Space around header and footer** apply at every screen width, over the storefront's own steps for phones and tablets.
* **Background around the page** takes a color of the palette, so the dark theme keeps its own. It fills the space around the header, the footer and the page; a page that paints its own background covers it. The page's own background is **Body bg** in **Colors**.
* Removing a font also clears the fields that use it.
* Uploading a font file to the asset library needs the permission **platform:asset:create**.
* The storefront has more styles than the fields show, such as the radius of each component and the scales of text size and spacing. An [AI agent](../admin/ai-agents.md) can set them, and the designer keeps them when you save; a line at the end of the section counts them.
* A value the storefront's own component sets stays, whatever the theme says: for example, the letter case of a category page's title, the corners of checkboxes and of the sign-in card of the home page, and the pill shape of the stock badge. A design other than classic may set the radius of some components itself.

## White-labeling

When white-labeling sets the logo, the colors, the main menu or the footer links for a store or an organization, the storefront shows those instead of the theme's. A field it overrides for the visitor the preview shows is marked *"Set by white-labeling for this visitor: a change here doesn't show."* Fonts and styles stay as the theme sets them.

## Publish the theme

**Save** keeps theme changes as drafts. Theme drafts are shared: the header, the colors or a template that one person saved are the drafts everyone sees in the designer's preview, on every page. Customers see none of them until the theme is published.

1. Save your changes.
1. Click **Publish theme**. It shows how many drafts wait, as **Publish theme (3)**.
1. When the publication succeeds, the designer says *"Theme published: publication …"* with its number.

**Publish theme** puts every theme draft live at once: the header and footer, the brand, the colors, the fonts and styles, the templates and the template rules, including the drafts other people saved. When a check fails, nothing is published: the message lists what to fix, and the site keeps the theme it has.

To throw theme drafts away, click **Discard all changes** and tick the theme parts to discard: each goes back to its published version. Theme parts are not ticked at first, as other people may have saved in them.

## Good to know

* **Publish theme** needs the permission **builder:publish**.
* **Publish** on a page publishes the page only, and **Publish theme** does not publish pages.


<br>
<br>
********

<div style="display: flex; justify-content: space-between;">
    <a href="../templates">← Templates </a>
    <a href="../languages">Languages →</a>
</div>
