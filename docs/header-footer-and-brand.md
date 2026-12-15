# Header, Footer, Brand and Colors

The theme is what every page of the store shares: the header and footer, the brand (logos and favicon), the light and dark colors, the fonts and styles, and the [templates and their rules](templates-and-rules.md). It is edited in the designer, from any page, and goes live as a whole with **Publish theme**. This page covers the header, the footer, the brand and the colors; [Fonts, styles and menus](theme-styles.md) covers the rest.

The header, the footer and the **Theme** tab need the permission to edit the theme (`builder:theme`). Without it, the **Sections** list has no **HEADER** and **FOOTER**, and there is no **Theme** tab: the preview still shows the header and footer.

## Header and footer

The **Sections** list shows the header under **HEADER**, above the page's own sections, and the footer under **FOOTER**, below them. A change there shows on every page whose layout includes the header and footer ([Layouts](templates-and-rules.md#layouts)).

Each group has its own **Add section**, which offers only the sections that fit there, and each of them once:

| Group | Sections |
|---|---|
| **HEADER** | **Header**, **Announcement bar** |
| **FOOTER** | **Footer** |

The settings below are those of the Virto Frontend storefront. A storefront of your own may offer other ones.

### Header

* **Logo width (px)**: empty, the logo takes the header's height. The logo itself is the brand's ([Brand](#brand)).
* **Category menu**: **Show the category menu**, and the **Menu** it shows.
* **Icons**: the **Menu** of the icons next to the search.

The menus are the store's link lists: see [Menus](theme-styles.md#menus).

### Announcement bar

A strip in the header, for a sale or a shipping notice.

1. Under **HEADER**, click **Add section** and pick **Announcement bar**.
1. Select its **Announcement** block and type the **Text**, and a **Link** if it should lead somewhere.
1. In the section's settings, pick the **Background color** and the **Text color** among the palette's colors. **Home page only** shows the bar on the home page alone.

The bar's colors must be readable in the light and in the dark colors: **Publish theme** refuses a text color on a background color below the WCAG 2.2 AA contrast.

### Footer

* **Copyright text**: empty, the footer shows the version line.
* **Show the Virto Commerce credit**.
* **Menu** blocks: each is one column of links, with a **Heading**, and a store **Menu** or **Links** of its own. Without any **Menu** block, the footer shows the store's footer links.

The footer shows the logo for dark backgrounds.

### Texts in each language

The texts of the header and footer, such as the announcement, the copyright line and the column headings, can differ by language. On a page of a given language, you edit them in that language. On a template, and on a page with no language of its own, the language button above the preview (**Language of the texts**) picks the language. Where a language has no text of its own yet, visitors in that language see the text of another language, and the settings name it.

## Brand

Open the **Theme** tab, then **Brand**:

| Field | Where it shows |
|---|---|
| **Logo** | On light backgrounds: the header in the light theme |
| **Logo on dark backgrounds** | The footer, and the header in the dark theme |
| **Favicon** | The icon in the browser tab |

Click **Select** to pick a file of the store's asset library, or paste a URL.

## Colors

Open the **Theme** tab, then **Colors**. The **Light theme** and **Dark theme** tabs hold the two palettes. Colors are grouped by family; open a family to change its colors. A color left empty keeps the storefront's own. The palette shows once the preview has loaded, because the storefront tells the designer which colors it uses.

* Without dark colors, the storefront has no dark theme. Setting a dark color adds one.
* Dark colors apply only together with light ones.

The light and dark switch above the preview shows the page in either theme.

### Generate the palettes from your brand colors

**Generate from colors** builds both palettes, header and footer included, from one or two colors, with text that is readable on its background.

1. Enter the **Primary color** and, if you want, a **Second color (optional)**.
1. Click **Generate**. The light and dark palettes are replaced.
1. **Undo**, next to **Generate**, brings the previous palettes back.

### Contrast check

Below the colors, **Contrast (WCAG AA)** checks the palette as you change it. It lists each text and background pair below the WCAG AA contrast, with its ratio and the ratio it needs, or says *"Every pair checked is readable."* It also counts the pairs below AA in the other palette, and the pairs it can't check because their colors are left to the storefront.

**Publish theme** checks the palettes again, and refuses a palette with a pair below WCAG 2.2 AA. The site then keeps the theme it has.

### White-labeling

When white-labeling sets the logo or the colors for a store or an organization, the storefront shows those instead of the theme's. A field it overrides for the visitor the preview shows is marked *"Set by white-labeling for this visitor: a change here doesn't show."*

## Publish the theme

**Save** keeps theme changes as drafts. Theme drafts are shared: the header, the colors or a template that one person saved are the drafts everyone sees in the designer's preview, on every page. Customers see none of them until the theme is published.

**Publish theme** puts every theme draft live at once: the header and footer, the brand, the colors, the fonts and styles, the templates and the template rules, including the drafts other people saved. The button shows how many drafts wait, as **Publish theme (3)**, and needs saved changes and the permission to publish (`builder:publish`).

* When the publication succeeds, the designer says *"Theme published: publication …"* with its number.
* When a check fails, for example a color pair below the contrast, nothing is published: the message lists what to fix, and the site keeps the theme it has.
* **Publish** on a page publishes the page only, and **Publish theme** does not publish pages.

To throw theme drafts away, click **Discard all changes** and tick the theme parts to discard: each goes back to its published version. Theme parts are not ticked at first, as other people may have saved in them.


<br>
<br>
********

<div style="display: flex; justify-content: space-between;">
    <a href="../templates-and-rules">← Templates and rules </a>
    <a href="../theme-styles">Fonts, styles and menus →</a>
</div>
