# Languages

Make one page in several languages, so a visitor who switches the storefront language stays on the same page.

A **Multilanguage Page** has a version for each store language. Each version is a page of its own, with its own content, permalink, status and design. For example, `/veelgestelde-vragen` in Dutch and `/faq` in English can be one page. A visitor who switches from Dutch to English lands on `/faq`. A **Landing Page** is a page in one language.

## Create a Multilanguage Page

You need a store with more than one language.

1. Open the store's **Site Builder** widget and click **Add**.
1. Select **Multilanguage Page**.
1. Fill in **Name** and **Permalink**.
1. Check the **Default language**. It is the store's default language unless you pick another one. Versions you create copy its content.
1. If you need them, set the **Advanced options** (**Personalization & Access control**, **Scheduling**). Every language takes them as its defaults.
1. Click **Save**. The **Languages** table appears.

* To turn a Landing Page into a Multilanguage Page, open it and click **Convert to multilanguage**. It becomes the version in its language, and nothing changes on the storefront.

## Add and edit the language versions

The **Languages** table lists every store language, the default language first, with each version's **Permalink** and **Status**.

For a language without a version:

* **Create** makes a draft version that starts from the default language's content.
* **Link existing** makes an existing Landing Page in that language the version. Pick the page and click **Link**. The page keeps its permalink and settings and takes the shared name, so the storefront keeps serving it at the same address.

For a language with a version:

* **Open** opens the version's details, where you edit its permalink and advanced options.
* **Edit in designer** edits its content.
* **Mark up to date** clears *Outdated* when the change in the source needs no translation.
* **Unlink** turns the version into a separate Landing Page with its current values.

## Shared and own settings

A version takes the Multilanguage Page's permalink, **Visibility**, **User groups**, **Organization**, **Start date** and **End date** until you set its own.

* Each field of a version says whether it is inherited or set for this language. Set it back to the Multilanguage Page's value to inherit again.
* If you change a setting of the Multilanguage Page that some languages set themselves, saving asks how to apply it. **Apply to all languages** replaces their own values. **Apply to inheriting languages only** keeps them.

## Publish and archive

1. Click **Publish all** to publish the draft of every version that has one. The source language goes first, and versions without a draft are skipped.
1. To publish, unpublish or archive one version, open its details.

* **Archive all** archives every version.
* **Delete** works only on a Multilanguage Page without versions. To keep a version as a separate Landing Page, **Unlink** it first.
* **Clone** copies the Multilanguage Page with every version, as drafts.

## Outdated translations

Each time you publish the source language version, the other versions become **Outdated**. A version stays **Outdated** until you publish it again or mark it up to date. A version created as a copy of the source is up to date with it. Before the source language version is first published, no version is **Outdated**. You see **Outdated** in the **Languages** table and in the pages list.

## Find pages by language

The store's page list shows a Multilanguage Page as one row of type *Multilanguage*. Each language shows its status, such as draft, published, outdated or missing.

Filter the list with:

* **Page type**: Landing Page or Multilanguage.
* **Language**: pages with a version in that language.
* **Translation status**: *Missing* (no version in the selected language, or in some store language) or *Outdated*.

## Good to know

* A visitor whose language has no version sees the default language version, unless the store is set to show a not-found page instead ([Multilanguage pages](../admin/setup.md#multilanguage-pages)).
* The texts of the header, the footer and the templates differ by language in their own way. See [Texts in each language](theme.md#texts-in-each-language).


<br>
<br>
********

<div style="display: flex; justify-content: space-between;">
    <a href="../theme">← Theme </a>
    <a href="../history">History →</a>
</div>
