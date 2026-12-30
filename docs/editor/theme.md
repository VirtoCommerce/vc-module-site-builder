# Theme

Change what every page of the store shares: the header and footer, the logos, the colors, the fonts and styles, and the menus.

You edit the theme in the designer, from any page. It goes live as a whole with **Publish theme**. [Templates and their rules](templates.md) are part of the theme too.

The header, the footer and the **Theme** tab need the permission `builder:theme`. Without it, you don't see the **Header** and **Footer** groups or the **Theme** tab. Ask your administrator for the permission ([Roles and permissions](../admin/setup.md#roles-and-permissions)).

## Header and footer

A change to the header or footer shows on every page whose layout includes them ([Layouts](templates.md#layouts)).

In **Sections**, the **Header** group is above the page's sections and the **Footer** group is below them. Each group's **Add section** offers only the sections that fit there, once each.

These are the settings of the Virto Frontend storefront. A storefront of your own may offer other ones.

**Header section**

* Leave **Logo width (px)** empty to fit the logo to the header's height. You set the logo itself in [Brand](#brand).
* Under **Category menu**, **Show the category menu** turns it on, and **Menu** picks the [menu](#menus) it shows.
* Under **Icons**, **Menu** picks the menu of the icons next to the search.

**Footer section**

* Leave **Copyright text** empty to show the version line instead.
* **Show the Virto Commerce credit** turns the credit on or off.
* Each **Menu** block is one column of links. It has a **Heading**, and either a store **Menu** or **Links** of its own. With no **Menu** block, the footer shows the store's footer links ([Menus](#menus)).

### Add an announcement bar

An announcement bar is a strip in the header, for a sale or a shipping notice.

1. In the **Header** group, click **Add section** and pick **Announcement bar**.
1. Select its **Announcement** block. Type the **Text**, and a **Link** if it should lead somewhere.
1. In the section's settings, pick the **Background color** and the **Text color** from the palette.

* **Home page only** shows the bar on the home page alone.

### Texts in each language

The texts of the header and footer can differ by language. These include the announcement, the copyright line and the column headings.

* On a page in one language, you edit them in that language.
* On a template, or on a page with no language of its own, pick the language in **Language of the texts** above the preview.
* If a language has no text of its own yet, its visitors see the text of another language. The settings name that language.

## Menus

A menu is a link list of the store. It has a name, one list per language, and links in order. The header and footer settings pick a menu by its name.

| Setting | Where the menu shows |
|---|---|
| Header, **Category menu** | The row of links under the search, or the **Catalog** dropdown, depending on how the storefront is built ([Menu layout](../schemas.md#menu-layout)). On phones, the catalog part of the main menu. |
| Header, **Icons** | The icons next to the search. Links to Bulk order, Lists, Orders and Cart keep their icon and count. |
| Footer, a **Menu** block | One column of links. |

To change the links of a menu:

1. In the classic Manager, open **Content**, find the store, and open **Link lists**.
1. Open the list in the language you need.
1. Change its links and save.

* A link list has no draft. A change to its links shows on the storefront at once, wherever the list is used, without **Publish theme**.
* To give a link sub-links, make a link list named exactly as the link, in the same language. The **Catalog** dropdown and the phone menu show one level of sub-links. The row of links under the search shows the menu's links without their sub-links, and so does a footer column with a **Menu**.
* With no **Menu** block, the footer shows the store's footer links, the link list `footer-links`. Each of its links heads a column, and the link's sub-links fill the column.

## Brand

Set the logos and the icon in the browser tab.

1. Open the **Theme** tab, then **Brand**.
1. For each field, click **Select** to pick a file from the store's **Assets Library** ([Images and files](pages.md#images-and-files)), or paste a URL.

| Field | Where it shows |
|---|---|
| **Logo** | The header in the light theme |
| **Logo on dark backgrounds** | The footer, and the header in the dark theme |
| **Favicon** | The icon in the browser tab |

## Colors

Set the store's colors for the light and the dark theme.

If a design of the store's own is open, you change the colors of that design, and only it shows them. A note above the colors names the design. Otherwise you change the store's palette, which the storefront's built-in designs share. The **Theme** tab then starts with the note "These settings are the whole store's: every page shows them, not only this one."

1. Open the **Theme** tab, then **Colors**. The palette shows once the preview has loaded.
1. Pick the **Light theme** or the **Dark theme** tab.
1. Open a color family and change its colors. Leave a color empty to keep the storefront's own.

* The storefront has a dark theme only if you set dark colors. Dark colors apply only together with light ones.
* **Light or dark theme**, above the preview, shows the page in either theme.

### Start from a preset

If the storefront offers color presets, **Start from a preset** lists them. Click one to take its light and dark colors, then change any color you like. To go back, click **Undo** next to **Generate**.

* For the store's palette, the preset replaces the light and dark colors.
* For an open design of your own, colors that the preset doesn't set stay as they are. The first option is the design itself. It brings back the colors the design had when you opened it.

### Go back to the published design

**Back to the published design** is there when the open design of your own is published and you may change it. Click it and confirm. All unpublished changes of the design are dropped, saved and unsaved: its colors, its fonts and styles, and changes made elsewhere, such as by an AI agent. The design keeps its name.

### Generate the palettes from your brand colors

Build both palettes from one or two colors, with text that is readable on its background.

1. Under **Generate from colors**, enter the **Primary color**, and a **Second color (optional)** if you want one.
1. Click **Generate**. The light and dark palettes are replaced, header and footer included.
1. To go back, click **Undo** next to **Generate**.

### Check the contrast

**Contrast (WCAG AA)**, below the colors, checks the palette as you change it. It lists each text and background pair below WCAG AA, with its ratio and the ratio it needs.

* **Publish theme** checks the palettes again and refuses a pair below WCAG 2.2 AA. It checks the colors of an announcement bar the same way, in both themes. While the store shows a design of its own, the bar is checked in the colors of that design, and a pair of the design's own colors below WCAG 2.2 AA is a warning: the theme is still published.

## Fonts and styles

Set the fonts, spaces and shapes that the whole store uses.

If a design of the store's own is open, you change the fonts and styles of that design, and only it shows them. A note above the fields names the design. [Back to the published design](#go-back-to-the-published-design), under **Colors**, drops the unpublished changes to them too.

1. Open **Theme**, then **Fonts and styles**.
1. Click **Add font** for each font the theme uses:
    * **Google Fonts**: type the family as Google Fonts names it, and pick its weights. Pick only weights the family has. One missing weight stops the whole font from loading, and the fallback font shows.
    * **Own file**: type a family name, pick one weight, and pick a font file of the **Assets Library** with **Select a font file**. Add the same family again for each other weight, or for italic.
1. Pick the **Text font** and the **Heading font**.
1. Set the other fields you need, such as weights, letter case, corner radii, **Content width**, spaces, **Background around the page** and **Shadow of blocks**. Leave a field empty to keep the storefront's own value.
1. Click **Save**. The preview shows each change at once. Customers see it after **Publish theme**.

* Fields with a length take `px` or `rem`. A bare number means `px`. A value outside the field's range is marked under the field and doesn't reach the preview.
* Removing a font also clears the fields that use it.
* Uploading a font file needs a permission ([Images and files](pages.md#images-and-files)).

## White-labeling

White-labeling can replace the theme's logo, colors, main menu or footer links for a store or an organization. The designer marks each field that white-labeling overrides for the visitor the preview shows. A change to such a field doesn't show. White-labeling never changes the fonts and styles, which come from the theme or from the store's own design.

## Publish the theme

Theme changes reach customers only when someone publishes the theme. This needs a permission ([Save and publish](pages.md#save-and-publish)).

Theme drafts are shared. When one person saves a header, a color or a template, everyone sees that draft in the designer's preview, on every page.

1. Save your changes.
1. Click **Publish theme**. The button shows how many drafts wait, such as **Publish theme (3)**.

* **Publish theme** puts every theme draft live at once, including the drafts other people saved: header and footer, brand, colors, fonts and styles, templates and template rules. To throw theme drafts away instead, see [Discard saved drafts](pages.md#discard-saved-drafts).
* If a check fails, nothing is published. The message lists what to fix, and the site keeps its current theme.
* **Publish theme** doesn't publish pages, and a page's **Publish** doesn't publish the theme.


<br>
<br>
********

<div style="display: flex; justify-content: space-between;">
    <a href="../templates">← Templates </a>
    <a href="../languages">Languages →</a>
</div>
