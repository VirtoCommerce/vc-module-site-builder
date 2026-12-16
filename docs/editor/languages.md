# Languages

How to make one page in several languages, so that a visitor who switches the storefront language stays on the same page.

A **Multilanguage Page** has a version for each store language. Each version is a page of its own, with its own content, permalink, status and design; the Multilanguage Page keeps what they share: the name and the default settings. `/veelgestelde-vragen` in Dutch and `/faq` in English can be the same page: a visitor who switches from Dutch to English lands on `/faq`. A **Landing Page** is a page in one language.

## Create a Multilanguage Page

The store needs more than one language.

1. Open the store's **Site Builder** widget and click **Add**.
1. Select **Multilanguage Page**.
1. Fill in **Name** and **Permalink**. **Default language** is the store's default language unless you pick another one. It is the source language: new versions copy its content.
1. Optionally set **Advanced options** (**Personalization & Access control**, **Scheduling**). They are the defaults for every language.
1. Click **Save**. The **Languages** table appears.

To turn a Landing Page into a Multilanguage Page, open it and click **Convert to multilanguage**. It becomes the version in its language, and nothing changes on the storefront.

## Add and edit the language versions

The **Languages** table lists every store language, the default language first, with each version's **Permalink** and **Status**. *default* marks the source language, and *not a store language* a version whose language was removed from the store.

For a language without a version:

* **Create** makes a draft version that starts from the default language's content.
* **Link existing** makes an existing Landing Page in that language the version: pick the page in the row that opens, and click **Link**. The page keeps its permalink and settings and takes the shared name, so the storefront keeps serving it at the same address.

For a language with a version:

* **Open** opens the version's details, where you edit its permalink and advanced options.
* **Edit in designer** edits its content.
* **Mark up to date** clears *Outdated* when the change of the source needs no translation.
* **Unlink** turns the version into a separate Landing Page with its current values.

## Shared and own settings

A version takes the Multilanguage Page's permalink, **Visibility**, **User groups**, **Organization**, **Start date** and **End date** until you set its own. Each field of a version says whether it is *inherited from the multilanguage page* or *set for this language*. Setting a field back to the Multilanguage Page's value makes it inherited again.

When you change a setting of the Multilanguage Page that some languages set themselves, saving asks how to apply it:

* **Apply to all languages**: those languages lose their own value and take the new one.
* **Apply to inheriting languages only**: languages with their own value keep it.
* **Cancel**.

## Publish and archive

1. Click **Publish all** to publish the draft of every version that has one. The source language goes first; versions without a draft are reported as skipped.
1. Each version can also be published, unpublished or archived on its own, from its details.

* **Archive all** archives every version.
* **Delete** is available only for a Multilanguage Page without versions. To keep a version as a separate Landing Page, **Unlink** it first.
* **Clone** copies the Multilanguage Page with every version, as drafts, numbered as a page's clone is ([Good to know](pages.md#good-to-know)).

## Outdated translations

Publishing the source language version starts a new revision. A translation published, created as a copy or marked up to date before that is **Outdated**, in the **Languages** table and in the pages list, until it is published again or marked up to date.

Until the source language version is first published as part of the Multilanguage Page, there is no revision, so no translation is **Outdated**.

## Find pages by language

The store's page list shows a Multilanguage Page as one row of type *Multilanguage*, with a status for each language: published, published with unpublished changes, draft, outdated (dashed yellow), archived (red) or missing (dashed gray). The list's filters add:

* **Page type**: Landing Page or Multilanguage.
* **Language**: pages with a version in that language.
* **Translation status**: *Missing* (no version in the selected language, or in some store language) or *Outdated*.

## Good to know

* Switching the language on the storefront opens the version's own permalink, such as `/fr/questions` → `/faq`.
* Each version tells search engines where the other published versions are.
* A visitor whose language has no version sees the default language version, unless the store is set to show a not-found page instead ([Multilanguage pages](../admin/setup.md#multilanguage-pages)).
* The texts of the header, the footer and the templates have their own way to differ by language: see [Texts in each language](theme.md#texts-in-each-language).


<br>
<br>
********

<div style="display: flex; justify-content: space-between;">
    <a href="../theme">← Theme </a>
    <a href="../history">History →</a>
</div>
