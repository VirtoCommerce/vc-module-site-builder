import { flushPromises, mount } from "@vue/test-utils";
import { describe, expect, it, vi } from "vitest";
import { defineComponent } from "vue";
import type { ThemeSourcesMessage } from "../../src/modules/designer/previewMessages";
import { designSourcesHash } from "../../src/modules/designer/themeDesign";
import { useDesignLook } from "../../src/modules/designer/useDesignLook";
import { useThemeDesign } from "../../src/modules/designer/useThemeDesign";
import { useThemeLook } from "../../src/modules/designer/useThemeLook";
import { fakePlatform, status } from "./support/fakePlatform";
import { notification, popup } from "./support/vcShell";

const DESIGN = "/api/site-builder/theme/design";
const SOURCES = "/api/site-builder/theme/design/sources";
const PRIMARY = "color_primary_500";
const RED = { [PRIMARY]: "#ff0000" };
const BLACK = { [PRIMARY]: "#000000" };

/** A theme of two own designs, whose sources a PUT over the version read changes. */
async function openAcme(connected = false) {
  const designs = Object.fromEntries(
    ["sb-acme", "sb-beta"].map((name) => [name, { version: 1, deleted: false, files: { [`assets/presets/${name}.json`]: JSON.stringify(BLACK) } as Record<string, string> }]),
  );
  const hash = (name: string) => `${name}-h${designs[name].version}`;
  const sources = (name: string) => ({ name, title: name, files: designs[name].files, sourcesHash: hash(name), stale: false, isLive: true });
  const write = (name: string, files = designs[name].files) => {
    designs[name].version++;
    designs[name].files = files;
    return sources(name);
  };
  const platform = fakePlatform()
    .on("GET", "/api/site-builder/theme/designs", () => ({
      designs: Object.keys(designs).map((name) => ({ name, title: name, sourcesHash: hash(name), status: "changed", deleted: designs[name].deleted })),
      choice: { draft: designs["sb-acme"]?.deleted !== false ? "sb-beta" : "sb-acme" },
      limit: 20,
    }))
    .on("GET", SOURCES, ({ query }) => sources(query.name))
    .on("PUT", SOURCES, ({ body }) => {
      const { name, files, baseHash } = body as { name: string; files: Record<string, string>; baseHash: string };
      return baseHash === hash(name) ? write(name, files) : status(412);
    })
    .on("DELETE", DESIGN, ({ query }) => {
      designs[query.name].deleted = true;
      return { name: null, files: {}, stale: false };
    })
    .on("POST", `${DESIGN}/restore`, ({ query }) => {
      designs[query.name].deleted = false;
      return sources(query.name);
    })
    .on("POST", `${DESIGN}/reset`, ({ query }) => (query.baseHash === hash(query.name) ? write(query.name) : status(412)))
    .on("POST", DESIGN, () => {
      designs["sb-new"] = { version: 1, deleted: false, files: {} };
      return sources("sb-new");
    })
    .install();

  const sent: ThemeSourcesMessage[] = [];
  let page!: { look: ReturnType<typeof useThemeLook>; design: ReturnType<typeof useThemeDesign>; designLook: ReturnType<typeof useDesignLook> };
  mount(
    defineComponent({
      setup() {
        const look = useThemeLook({ paletteTokens: () => ({ light: [PRIMARY, "color_accent_500"], dark: [PRIMARY] }) });
        const leave = (): Promise<boolean> => page.designLook.leave();
        const design = useThemeDesign({
          builds: () => true,
          connected: () => connected,
          send: (message) => sent.push(message),
          frontendVersion: () => undefined,
          designs: () => ["classic", "soft"],
          catalogHash: () => undefined,
          maySave: true,
          leave,
        });
        const designLook = useDesignLook({
          look,
          design,
          flushKept: () => {},
          notifyFailure: (heading) => notification.error(heading),
          notifyForbidden: () => {},
        });
        page = { look, design, designLook };
        return () => null;
      },
    }),
  );
  await page.design.load("B2B-store");
  await flushPromises();
  expect(page.look.design.value?.theme).toBe("sb-acme");
  const puts = () => platform.to(SOURCES, "PUT").map((x) => x.body as { name: string; baseHash: string; files: Record<string, string> });
  return { ...page, sent, platform, designs, write, puts, hold: (method: string, path: string, answer: () => unknown) => holdAnswer(platform, method, path, answer) };
}

/** The next answers wait to be released. */
function holdAnswer(platform: ReturnType<typeof fakePlatform>, method: string, path: string, answer: () => unknown) {
  let release!: () => void;
  const held = new Promise<void>((resolve) => (release = resolve));
  platform.on(method, path, async () => {
    await held;
    return answer();
  });
  return release;
}

describe("the preview of an own design with unsaved edits", () => {
  const FILE = "assets/presets/sb-acme.json";
  const colors = (message: ThemeSourcesMessage) => JSON.parse(message.files[FILE]);

  async function edited() {
    const page = await openAcme(true);
    page.look.setColor("light", PRIMARY, "#ff0000");
    await vi.waitFor(() => expect(page.sent.map(colors)).toEqual([BLACK, RED]), { timeout: 3000 });
    page.sent.length = 0;
    return page;
  }

  it.each([
    ["the preview is loaded again", (page: Awaited<ReturnType<typeof edited>>) => void page.sent.push(...page.design.handshake())],
    ["a rebuild", (page: Awaited<ReturnType<typeof edited>>) => page.design.rebuild()],
    [
      "the design is changed elsewhere",
      async (page: Awaited<ReturnType<typeof edited>>) => {
        page.write("sb-acme");
        await page.design.load("B2B-store");
      },
    ],
  ])("shows them again after %s, and their build is not saved", async (_name, act) => {
    const page = await edited();
    await act(page);
    await vi.waitFor(() => expect(page.sent.map(colors)).toEqual([BLACK, RED]), { timeout: 3000 });

    page.design.onBuilt({ theme: "sb-acme", sourcesHash: await designSourcesHash(page.sent[1].files), builtWith: "2.40.0", css: "a{}", violations: [], hints: [] });
    await flushPromises();

    expect(page.platform.to("/api/site-builder/theme/design/css", "PUT")).toEqual([]);
    expect(page.look.dirty.value).toBe(true);
  });
});

describe("the unsaved edits of an open design that is deleted", () => {
  it("are back, with the design open, once the deletion is undone", async () => {
    const { look, design } = await openAcme();
    look.setColor("light", PRIMARY, "#ff0000");

    await design.remove("sb-acme");
    await flushPromises();
    expect(design.opened.value).toBe("sb-beta");
    expect(look.look.value.light).toEqual(BLACK);
    expect(look.waitingDesigns.value).toEqual(["sb-acme"]);

    await design.restore("sb-acme");
    await flushPromises();
    expect(design.opened.value).toBe("sb-acme");
    expect(look.look.value.light).toEqual(RED);
    expect(look.pendingDesign()?.baseHash).toBe("sb-acme-h1");
  });

  it("are kept as well when it is deleted elsewhere, as by an agent", async () => {
    const { look, design, designs } = await openAcme();
    look.setColor("light", PRIMARY, "#ff0000");

    designs["sb-acme"].deleted = true;
    await design.load("B2B-store");
    await flushPromises();
    designs["sb-acme"].deleted = false;
    await design.load("B2B-store");
    await flushPromises();

    expect(look.design.value?.theme).toBe("sb-acme");
    expect(look.look.value.light).toEqual(RED);
  });

  it("wait while the design open meanwhile has edits of its own", async () => {
    const { look, design } = await openAcme();
    look.setColor("light", PRIMARY, "#ff0000");
    await design.remove("sb-acme");
    await flushPromises();
    look.setColor("light", PRIMARY, "#00ff00");

    await design.restore("sb-acme");
    await flushPromises();

    expect(design.opened.value).toBe("sb-beta");
    expect(look.look.value.light).toEqual({ [PRIMARY]: "#00ff00" });
    expect(look.waitingDesigns.value).toEqual(["sb-acme"]);
  });

  it("go once a publication removes the design", async () => {
    const { look, design, designs } = await openAcme();
    look.setColor("light", PRIMARY, "#ff0000");
    await design.remove("sb-acme");
    await flushPromises();

    delete designs["sb-acme"];
    await design.load("B2B-store");
    await flushPromises();

    expect(look.waitingDesigns.value).toEqual([]);
  });
});

describe("edits made while a new design is being created", () => {
  it("are saved to the design they belong to before the new one opens", async () => {
    const { look, design, designs, hold, puts } = await openAcme();
    const release = hold("POST", DESIGN, () => {
      designs["sb-new"] = { version: 1, deleted: false, files: {} };
      return { name: "sb-new", files: {}, sourcesHash: "sb-new-h1", stale: false };
    });
    const created = design.create("soft", "New");
    await flushPromises();
    look.setColor("light", PRIMARY, "#ff0000");

    release();
    await created;
    await flushPromises();

    expect(puts().map((x) => [x.name, JSON.parse(x.files["assets/presets/sb-acme.json"])])).toEqual([["sb-acme", RED]]);
    expect(design.opened.value).toBe("sb-new");
  });

  it("keep their design open when their save is refused", async () => {
    const { look, design, write, hold, designs } = await openAcme();
    const release = hold("POST", DESIGN, () => {
      designs["sb-new"] = { version: 1, deleted: false, files: {} };
      return { name: "sb-new", files: {}, sourcesHash: "sb-new-h1", stale: false };
    });
    const created = design.create("soft", "New");
    await flushPromises();
    look.setColor("light", PRIMARY, "#ff0000");
    write("sb-acme");

    release();
    expect(await created).toBe(true);
    await flushPromises();

    expect(design.opened.value).toBe("sb-acme");
    expect(look.look.value.light).toEqual(RED);
    expect(design.list.value?.designs.map((x) => x.name)).toContain("sb-new");
  });
});

describe("taking a design back to how it was published", () => {
  it("drops the edits once the server did it", async () => {
    const { look, designLook, platform } = await openAcme();
    look.setColor("light", PRIMARY, "#ff0000");
    popup.showConfirmation.mockResolvedValue(true);

    await designLook.reset();

    expect(platform.to(`${DESIGN}/reset`, "POST")[0].query).toMatchObject({ name: "sb-acme", baseHash: "sb-acme-h1" });
    expect(look.look.value.light).toEqual(BLACK);
    expect(look.dirty.value).toBe(false);
  });

  it("keeps the edits when the design was changed elsewhere first, and goes over that change when asked again", async () => {
    const { look, designLook, platform, write } = await openAcme();
    look.setColor("light", PRIMARY, "#ff0000");
    write("sb-acme");
    popup.showConfirmation.mockResolvedValue(true);

    await designLook.reset();
    await flushPromises();

    expect(look.look.value.light).toEqual(RED);
    expect(notification.error).toHaveBeenCalledWith("The design wasn't changed. Try again.");

    await designLook.reset();

    expect(platform.to(`${DESIGN}/reset`, "POST").map((x) => x.query.baseHash)).toEqual(["sb-acme-h1", "sb-acme-h2"]);
    expect(look.look.value.light).toEqual(BLACK);
    expect(look.dirty.value).toBe(false);
  });

  it("keeps the edits when the server refuses, and says that it did", async () => {
    const { look, designLook, platform } = await openAcme();
    platform.on("POST", `${DESIGN}/reset`, () => status(500));
    look.setColor("light", PRIMARY, "#ff0000");
    popup.showConfirmation.mockResolvedValue(true);

    await designLook.reset();

    expect(platform.to(`${DESIGN}/reset`, "POST")).toHaveLength(1);
    expect(look.look.value.light).toEqual(RED);
    expect(notification.error).toHaveBeenCalledWith("The design wasn't changed. Try again.");
  });

  it("says that it did nothing when another change of the designs runs by the time it is confirmed", async () => {
    const { look, design, designLook, hold, platform } = await openAcme();
    const release = hold("DELETE", DESIGN, () => status(500));
    look.setColor("light", PRIMARY, "#ff0000");
    let removing: Promise<boolean> | undefined;
    popup.showConfirmation.mockImplementationOnce(async () => {
      removing = design.remove("sb-beta");
      return true;
    });

    await designLook.reset();

    expect(platform.to(`${DESIGN}/reset`, "POST")).toEqual([]);
    expect(look.look.value.light).toEqual(RED);
    expect(notification.error.mock.calls).toEqual([
      ["The design wasn't taken back, because another change to the designs was still running. Try again once it's done."],
    ]);

    release();
    await removing;
  });

  it("leaves alone another design, open by the time it is confirmed", async () => {
    const { design, designLook, designs, platform } = await openAcme();
    popup.showConfirmation.mockImplementationOnce(async () => {
      designs["sb-acme"].deleted = true;
      await design.load("B2B-store");
      return true;
    });

    await designLook.reset();

    expect(design.opened.value).toBe("sb-beta");
    expect(platform.to(`${DESIGN}/reset`, "POST")).toEqual([]);
  });
});

describe("a second save while the first is on its way", () => {
  it("waits for it, and goes over the sources it wrote", async () => {
    const { look, designLook, write, hold, puts, platform } = await openAcme();
    const files = { "assets/presets/sb-acme.json": JSON.stringify(RED) };
    const release = hold("PUT", SOURCES, () => write("sb-acme", files));
    look.setColor("light", PRIMARY, "#ff0000");
    const first = designLook.save();
    look.setColor("light", PRIMARY, "#00ff00");
    const second = designLook.save();
    await flushPromises();
    expect(puts()).toHaveLength(1);

    platform.on("PUT", SOURCES, ({ body }) => ((body as { baseHash: string }).baseHash === "sb-acme-h2" ? write("sb-acme", (body as { files: Record<string, string> }).files) : status(412)));
    release();

    expect(await Promise.all([first, second])).toEqual([true, true]);
    expect(puts().map((x) => x.baseHash)).toEqual(["sb-acme-h1", "sb-acme-h2"]);
    expect(notification.error).not.toHaveBeenCalled();
    expect(look.dirty.value).toBe(false);
  });

  it("is not sent when the first is refused, for the user to see what changed first", async () => {
    const { look, designLook, write, puts } = await openAcme();
    write("sb-acme");
    look.setColor("light", PRIMARY, "#ff0000");

    expect(await Promise.all([designLook.save(), designLook.save()])).toEqual([false, false]);

    expect(puts()).toHaveLength(1);
    expect(look.pendingDesign()?.baseHash).toBe("sb-acme-h2");
  });
});

describe("an edit undone while its save is on its way", () => {
  /** The first save stores the edit once released; the next ones are over it. */
  async function undone() {
    const page = await openAcme();
    const release = page.hold("PUT", SOURCES, () => {
      page.platform.on("PUT", SOURCES, ({ body }) => page.write("sb-acme", (body as { files: Record<string, string> }).files));
      return page.write("sb-acme", page.puts()[0].files);
    });
    page.look.setColor("light", PRIMARY, "#ff0000");
    const save = page.designLook.save();
    await flushPromises();
    page.look.undoColors();
    expect(page.look.dirty.value).toBe(false);
    return { ...page, save, release };
  }

  it("is saved as undone before another design opens", async () => {
    const { designLook, design, designs, release } = await undone();
    const opening = designLook.open("sb-beta");
    await flushPromises();
    expect(design.opened.value).toBe("sb-acme");

    release();
    await opening;
    await flushPromises();

    expect(design.opened.value).toBe("sb-beta");
    expect(JSON.parse(designs["sb-acme"].files["assets/presets/sb-acme.json"])).toEqual(BLACK);
  });

  it("keeps its design open when a design with kept edits could open by itself", async () => {
    const { look, design, release, save } = await undone();
    const saved = { light: BLACK, dark: {}, styles: {} };
    look.unsavedEdits.give({
      look: look.storeLook.value,
      eTags: {},
      designs: [{ theme: "sb-beta", sourcesHash: "sb-beta-h1", saved, look: { ...saved, light: RED } }],
    });
    await flushPromises();
    expect(design.opened.value).toBe("sb-acme");

    release();
    await save;
    await flushPromises();

    expect(design.opened.value).toBe("sb-acme");
    expect(look.look.value.light).toEqual(BLACK);
    expect(look.dirty.value).toBe(true);
    expect(look.waitingDesigns.value).toEqual(["sb-beta"]);
  });
});

describe("the message that the design changed elsewhere", () => {
  it("goes once the edits are saved over that change", async () => {
    const { look, designLook, write } = await openAcme();
    write("sb-acme");
    look.setColor("light", PRIMARY, "#ff0000");

    expect(await designLook.save()).toBe(false);
    const { notificationId } = notification.error.mock.calls[0][1];
    expect(notificationId).toBeTruthy();
    expect(notification.remove).not.toHaveBeenCalled();

    expect(await designLook.save()).toBe(true);
    expect(notification.remove).toHaveBeenCalledWith(notificationId);
  });
});

describe("a style field with a value out of range", () => {
  it.each(["opening", "creating", "copying"])("stops %s another design, and is named", async (action) => {
    const { look, design, designLook, platform } = await openAcme();
    look.styles.markOutOfRange("Button radius");

    if (action === "opening") await designLook.open("sb-beta");
    else if (action === "creating") await design.create("soft", "New");
    else await design.copy("sb-beta", "Copy");
    await flushPromises();

    expect(design.opened.value).toBe("sb-acme");
    expect(platform.to(DESIGN, "POST")).toHaveLength(0);
    expect(notification.error).toHaveBeenCalledWith("Nothing was saved: Button radius is out of range. Correct or clear it, then save.");
  });
});

describe("the store's way back to the storefront's default", () => {
  const CHOICE = `${DESIGN}/choice`;

  it("saves the open design's edits first", async () => {
    const page = await openAcme();
    page.platform.on("PUT", CHOICE, { name: "sb-beta", files: {}, stale: false });
    page.look.setColor("light", PRIMARY, "#ff0000");

    expect(await page.design.chooseDefault()).toBe(true);

    expect(JSON.parse(page.designs["sb-acme"].files["assets/presets/sb-acme.json"])).toEqual(RED);
    expect(page.platform.to(CHOICE, "PUT")).toHaveLength(1);
  });

  it("is not taken when those edits are refused, which stay", async () => {
    const page = await openAcme();
    page.platform.on("PUT", SOURCES, status(500)).on("PUT", CHOICE, { files: {}, stale: false });
    page.look.setColor("light", PRIMARY, "#ff0000");

    expect(await page.design.chooseDefault()).toBe(false);

    expect(page.platform.to(CHOICE, "PUT")).toEqual([]);
    expect(page.design.opened.value).toBe("sb-acme");
    expect(page.look.look.value.light).toEqual(RED);
  });
});
