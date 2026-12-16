# AI Assistant

Have the AI assistant (Virto OZ) write or change pages for you from a request in plain words, or do the same from Claude or ChatGPT.

## Ask the assistant

1. Open a page in the designer and click **AI Assistant** in the toolbar. The assistant opens in a side panel and knows which store and page you have open.
1. Write what you want, as text. The assistant can't read documents or links to them. For example:
    * *"Write a blog post about sustainable packaging."*
    * *"Add an FAQ section to the winter page."*
    * *"Why isn't /winter showing?"*
    * *"Add a newsletter call to action to every landing page."*
1. Before it saves anything, the assistant asks for your approval. Read what it is about to do, and approve or decline.
1. Check the result in the preview. The assistant saves pages as drafts.
1. When the draft is right, click **Publish** yourself.

## What it does

* **New pages.** It plans the sections, writes the texts, and creates the page as a draft. It uses only the sections your storefront offers.
* **Changes to a page.** It changes what you asked for and leaves the other sections alone. If the request is unclear, it asks which section you mean. It saves into the page's draft, next to any saved changes you haven't published yet. **Publish** puts both live.
* **Why a page doesn't show.** It checks the page's status, **Visibility**, dates and user groups, and tells you the first cause it finds. It changes nothing.
* **Changes to many pages.** It lists the pages it will change and the ones it skips, with a reason, and waits for your go-ahead. It saves in batches and asks before each next batch. If an error occurs, it stops and tells you how many pages it already saved.

## Work from Claude or ChatGPT

An AI app you already use, such as Claude or ChatGPT, can work on the site through the platform's MCP connection: pages, translations, templates and the theme.

1. Ask your administrator for the connection address. ChatGPT and some other apps also need a client id ([AI agents](../admin/ai-agents.md)).
1. Add the address to your app as a connector, for example in Claude: **Settings → Connectors → Add custom connector**. Sign in with your back-office account.
1. Ask in plain words: *"Make a landing page for the winter sale from this brief"*, *"Which pages have no German translation?"*. The app also lists ready requests, such as a weekly content review, a landing page from a brief, or translating the site.

The app works with your permissions. It shows what it will change before it changes it. Publishing a page or the theme, and changing what a published page or a menu shows, wait until someone with approval rights approves them. It can't archive pages or delete shared components and menus: do that yourself ([The list of pages](pages.md#the-list-of-pages), [Shared components](pages.md#shared-components)).

## Good to know

* It works with your permissions. It publishes only when you ask and confirm, page by page, and never as part of a change to many pages.
* It can't turn a page's **Visibility** on or off, restore an archived page, or undo its own changes. To take a change back, use [History](history.md) or [Discard all changes](pages.md#discard-saved-drafts).
* If you see no **AI Assistant** in the toolbar, it is not set up on your platform. Ask your administrator ([AI assistant](../admin/setup.md#ai-assistant)).


<br>
<br>
********

<div style="display: flex; justify-content: space-between;">
    <a href="../history">← History </a>
    <a href="../sections">Sections →</a>
</div>
