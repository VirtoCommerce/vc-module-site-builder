# Fonts, Styles and Menus

The theme holds more than colors and logos. This page describes how to change the fonts, the shape of controls and blocks, the spacing, and the menus of the header and footer.

| What | In the back office | An AI agent (MCP) |
|---|---|---|
| Fonts, basic styles, shadow | Designer, **Theme**, **Fonts and styles** | `edit_theme_draft`, part `styles` |
| Advanced styles: single components, text sizes, spacing | — | `edit_theme_draft`, part `styles` |
| Which menu the header and footer show | Designer, the settings of the header and of the footer's menus | `edit_theme_draft`, parts `header` and `footer` |
| The links of a menu | **Content**, the store, **Link lists** | `search_link_lists`, `change_link_lists` |

## Fonts and styles in the designer

1. Open a page in the designer and click **Theme**, then **Fonts and styles**.
1. Add the fonts the theme uses:
    * **Google Fonts**: write the family as Google Fonts names it and pick its weights. A weight the family does not have keeps the whole font from loading, and the fallback font shows.
    * **Own file**: write a family name, pick one weight and select a `.woff2`, `.woff`, `.ttf` or `.otf` file of the Assets Library. Add the same family again for another weight or for italic. Uploading a file to the library needs `platform:asset:create`.
1. Pick a font for the text and one for the headings, and set the other fields. An empty field keeps the storefront's own value.
1. Click **Save**. The preview shows each change before you save it; customers see it after **Publish theme**.

Fields with a length take `px` or `rem`, and a bare number becomes `px`. A value outside the field's range is marked under the field and does not reach the preview; leaving the field puts its last valid value back.

**Side space** and **Space around header and footer** (`vc_frame_padding_x`, `vc_frame_gap`) apply at every screen width; a design's responsive steps give way to them.

**Background around the page** takes a color of the palette, so the dark theme keeps its own. It fills the space around the header, the footer and the page: a page that paints its own background covers it. To change the page's background, change `color_body_bg` in **Colors**.

Removing a font also clears the fields that use it.

### More styles, through an agent

The section has the styles that are usually set by hand. The storefront lists more: the radius of every component, the scales of text size, line height, weight and letter spacing, the letter case of titles. They are set through an AI agent, and the designer keeps them when you save. A line at the end of the section says how many styles are set without a field.

### What styles do not change

A value the storefront's own component sets stays, whatever the theme says. Examples are the letter case of a category page's title, the corners of checkboxes and of the sign-in card of the home page, and the pill shape of the stock badge. A design other than classic may set the radius of some components itself.

White-labeling replaces colors and logos, and leaves fonts and styles as they are.

## Menus

A menu is a link list of the store. It has a name, one list per language under that name, and links in order. A setting of the type `menu` holds the name:

| Setting | Where it shows |
|---|---|
| Header, **Category menu** | The row of links under the search, or the **Catalog** dropdown, as the storefront's `desktop_menu_mode` says; on phones, the catalog part of the main menu |
| Header, **Icons** | The icons next to the search. Links to Bulk order, Lists, Orders and Cart keep their icon and count |
| Footer, a menu block | One column of links |

The sub-links of a link are the link list named exactly as the link, in the same language. The storefront shows one level of them in the **Catalog** dropdown (`desktop_menu_mode` is `fullscreen`) and on phones; the horizontal row (`horizontal`) and the footer show the first level only. A link that has the name of another list by chance shows that list's links as its sub-links.

White-labeling's main menu and footer links, when set, replace the category menu and the footer's columns.

!!! note
    A link list has no draft. A change of its links shows on the storefront at once wherever the list is named, without a publication of the theme.

## For AI agents

`edit_theme_draft` with the part `styles`, `dryRun` and nothing else returns the current values and `style_token_types`: every token the storefront takes, with its type and its level, `basic` or `advanced`. To change the styles, pass `fonts`, `style_tokens` and `shadow`:

```json
{
  "store_id": "B2B-store",
  "part": "styles",
  "fonts": [
    { "source": "google", "family": "Fredoka", "weights": [400, 600] },
    { "source": "google", "family": "Quicksand", "weights": [400, 700] }
  ],
  "style_tokens": {
    "vc_heading_font_family": "Fredoka",
    "vc_base_font_family": "Quicksand",
    "vc_button_radius": "24px",
    "vc_frame_bg_color": "color_neutral_100"
  },
  "shadow": "none"
}
```

* `fonts` replaces the whole list; a token set to `null` gives the storefront's own value back.
* A font file of `source: "file"` is a `.woff2`, `.woff`, `.ttf` or `.otf` file of the asset library. An agent puts one there with `upload_asset`, then names the `url` it answers in `files`:

  ```json
  { "store_id": "B2B-store", "folder": "fonts", "file_name": "acme-sans-700.woff2", "file_path": "~/brand/acme-sans-700.woff2" }
  ```

  `file_path` needs the client's [file hook](https://github.com/VirtoCommerce/vc-module-site-builder/tree/dev/samples/claude-code-file-hook), which asks the user before it sends the file and sends none where it cannot ask (its README lists the permission modes). Without it, the agent sends the bytes in base64 as `file`. A call carries a file of up to `max_file_bytes`, which every answer of `upload_asset` gives: about 765 KB with the platform's default 1 MB `MCP:MaxRequestBodySize`.
* An unknown token, or a value that is not of its type, is refused with the rule it breaks. The types and their values are in the [theme snapshot](contracts/theme-snapshot.md).
* Customers see the change after `publish_theme`, which waits for a second person's approval. `discard_draft` drops the draft; it asks the user to confirm, so a client that cannot ask is sent to the designer.

`change_link_lists` creates and changes link lists, all lists of a menu in one call, so that they wait for one approval:

```json
{
  "store_id": "B2B-store",
  "link_lists": [
    {
      "name": "Main menu",
      "language": "en-US",
      "links": [
        { "title": "Caps", "url": "/catalog/caps", "links": [{ "title": "Round caps", "url": "/catalog/caps/round" }] },
        { "title": "Plugs", "url": "/catalog/plugs" }
      ]
    }
  ],
  "dryRun": true
}
```

* The links replace the whole list, so read it first with `search_link_lists`.
* The dry run returns `expected_versions`. The call is sent with them unchanged, waits for approval, and is refused if a list changed since the dry run.
* Sub-links that are left out stay as they are; an empty list clears them.
* A link that runs script or carries a `data:` document is refused. Whether a page exists at an address is not checked.
* No tool deletes a list, and a new list shows nowhere until a header or footer setting names it.

| Tool | Permissions |
|---|---|
| `edit_theme_draft` | `builder:read`, `builder:update`, `builder:theme` |
| `upload_asset` | `builder:read`, `builder:update`, `platform:asset:create` |
| `search_link_lists` | `builder:read`, `content:read` |
| `change_link_lists` | `builder:read`, `content:update` |

The full list of tools is in the [README](https://github.com/VirtoCommerce/vc-module-site-builder#ai-agents-mcp).


<br>
<br>
********

<div style="display: flex; justify-content: space-between;">
    <a href="../header-footer-and-brand">← Header, footer, brand and colors </a>
    <a href="../multilanguage-pages">Multilanguage pages →</a>
</div>
