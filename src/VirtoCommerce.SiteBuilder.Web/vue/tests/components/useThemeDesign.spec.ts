import { flushPromises } from "@vue/test-utils";
import { effectScope } from "vue";
import { describe, expect, it, vi } from "vitest";
import { designSourcesHash } from "../../src/modules/designer/themeDesign";
import { useThemeDesign } from "../../src/modules/designer/useThemeDesign";
import { fakePlatform, status } from "./support/fakePlatform";

const STORE = "B2B-store";
const CSS = "/api/site-builder/theme/design/css";

const summary = (name: string) => ({ name, title: name, base: "soft", sourcesHash: `${name}-hash`, status: "new", deleted: false });

const openDesigns = () =>
  effectScope().run(() =>
    useThemeDesign({
      builds: () => true,
      connected: () => true,
      send: () => {},
      frontendVersion: () => "2.40.0",
      designs: () => ["classic", "soft"],
      catalogHash: () => "abc12345",
      maySave: true,
    }),
  )!;

describe("the CSS built from an own design", () => {
  it("is saved as the open design's, not as the one's the store shows", async () => {
    const platform = fakePlatform()
      .on("GET", "/api/site-builder/theme/designs", { designs: [summary("sb-acme"), summary("sb-spring")], choice: { draft: "sb-acme" }, limit: 20 })
      .on("GET", "/api/site-builder/theme/design/sources", ({ query }: { query: Record<string, string> }) => ({
        name: query.name,
        files: { [`designs/${query.name}/index.scss`]: "" },
        sourcesHash: `${query.name}-hash`,
        stale: true,
      }))
      .on("PUT", CSS, {})
      .install();
    const design = effectScope().run(() =>
      useThemeDesign({
        builds: () => true,
        connected: () => true,
        send: () => {},
        frontendVersion: () => "2.40.0",
        designs: () => ["classic", "soft"],
        catalogHash: () => "abc12345",
        maySave: true,
      }),
    )!;
    await design.load(STORE);
    await design.open("sb-spring");
    expect(design.design.value?.name).toBe("sb-spring");

    design.onBuilt({ type: "themeBuilt", theme: "sb-spring", sourcesHash: "sb-spring-hash", builtWith: "2.40.0", css: "a{}", violations: [], hints: [] } as never);
    await flushPromises();

    expect(platform.to(CSS, "PUT").map((x) => (x.body as { name?: string }).name)).toEqual(["sb-spring"]);
  });
});

it("empty CSS built from an own design is not saved, which the server would refuse", async () => {
  const platform = fakePlatform()
    .on("GET", "/api/site-builder/theme/designs", { designs: [summary("sb-acme")], choice: { draft: "sb-acme" }, limit: 20 })
    .on("GET", "/api/site-builder/theme/design/sources", { name: "sb-acme", files: { a: "" }, sourcesHash: "sb-acme-hash", stale: true })
    .on("PUT", CSS, {})
    .install();
  const design = openDesigns();
  await design.load(STORE);

  design.onBuilt({ theme: "sb-acme", sourcesHash: "sb-acme-hash", builtWith: "2.40.0", css: "", violations: [], hints: [] });
  await flushPromises();

  expect(platform.to(CSS, "PUT")).toEqual([]);
  expect(design.status.value).toBe("stale");
});

describe("a build of the open own design", () => {
  const BUILT = { theme: "sb-acme", sourcesHash: "sb-acme-hash", builtWith: "2.40.0", css: "a{}", violations: [], hints: [] };
  const VIOLATION = { file: "index.scss", line: 1, rule: "selector", message: "Not allowed" };

  async function openStale() {
    const platform = fakePlatform()
      .on("GET", "/api/site-builder/theme/designs", { designs: [summary("sb-acme")], choice: { draft: "sb-acme" }, limit: 20 })
      .on("GET", "/api/site-builder/theme/design/sources", { name: "sb-acme", files: { a: "" }, sourcesHash: "sb-acme-hash", stale: true })
      .on("PUT", CSS, {})
      .install();
    const design = openDesigns();
    await design.load(STORE);
    return { design, platform };
  }

  it.each([
    ["it failed", { error: "Undefined variable" }, "failed"],
    ["it breaks the rules", { violations: [VIOLATION] }, "failed"],
    ["it is of sources sent earlier", { sourcesHash: "older-hash" }, "building"],
    ["it is of another design", { theme: "sb-spring" }, "building"],
  ])("is not saved when %s", async (_, answer, shown) => {
    const { design, platform } = await openStale();

    design.onBuilt({ ...BUILT, ...answer });
    await flushPromises();

    expect(platform.to(CSS, "PUT")).toEqual([]);
    expect(design.status.value).toBe(shown);
  });

  it("is saved once when the preview sends it again", async () => {
    const { design, platform } = await openStale();

    design.onBuilt(BUILT);
    design.onBuilt(BUILT);
    await flushPromises();
    design.onBuilt(BUILT);
    await flushPromises();

    expect(platform.to(CSS, "PUT")).toHaveLength(1);
    expect(design.status.value).toBe("built");
  });
});

it("a list that could not be read is still said so once a built-in design is opened, until it is read", async () => {
  const LIST = "/api/site-builder/theme/designs";
  const platform = fakePlatform().on("GET", LIST, status(500)).install();
  const design = openDesigns();
  await design.load(STORE);
  expect([design.status.value, design.locked.value]).toEqual(["unread", true]);

  await design.open("soft");
  expect([design.status.value, design.locked.value]).toEqual(["unread", true]);

  platform.on("GET", LIST, { designs: [], choice: { draft: "soft" }, limit: 20 });
  await design.retry();
  expect([design.status.value, design.locked.value]).toEqual([undefined, false]);
});

describe("the open own design", () => {
  const DESIGN = "/api/site-builder/theme/design";
  const SOURCES = "/api/site-builder/theme/design/sources";

  async function openAcme(leave?: () => Promise<boolean>) {
    const platform = fakePlatform()
      .on("GET", "/api/site-builder/theme/designs", { designs: [summary("sb-acme"), summary("sb-spring")], choice: { draft: "sb-acme" }, limit: 20 })
      .on("GET", SOURCES, ({ query }: { query: Record<string, string> }) => ({ name: query.name, files: { a: "1" }, sourcesHash: `${query.name}-hash`, stale: false }))
      .on("POST", DESIGN, { name: "sb-spring", files: { a: "1" }, sourcesHash: "sb-spring-hash", stale: false })
      .install();
    const design = effectScope().run(() =>
      useThemeDesign({
        builds: () => true,
        connected: () => true,
        send: () => {},
        frontendVersion: () => undefined,
        designs: () => ["classic", "soft"],
        catalogHash: () => "abc12345",
        maySave: true,
        leave,
      }),
    )!;
    await design.load(STORE);
    return { design, platform };
  }

  it("has its unsaved edits saved before a new design takes its place, and stays when they are refused", async () => {
    const steps: string[] = [];
    let saved = false;
    const { design, platform } = await openAcme(async () => {
      steps.push(`leave after ${platform.to(DESIGN, "POST").length} writes`);
      return saved;
    });

    expect(await design.create("soft", "Spring")).toBe(false);
    expect(platform.to(DESIGN, "POST")).toHaveLength(0);
    expect(design.opened.value).toBe("sb-acme");

    saved = true;
    expect(await design.create("soft", "Spring")).toBe(true);
    expect(steps).toEqual(["leave after 0 writes", "leave after 0 writes", "leave after 1 writes"]);
    expect(design.opened.value).toBe("sb-spring");
  });

  it("says that it could not be read, locks its look, and is read when opened again", async () => {
    const { design, platform } = await openAcme();
    platform.on("GET", SOURCES, status(500));
    await design.open("sb-spring");
    expect([design.status.value, design.locked.value]).toEqual(["unread", true]);

    platform.on("GET", SOURCES, { name: "sb-spring", files: { a: "1" }, sourcesHash: "sb-spring-hash", stale: false });
    await design.open("sb-spring");

    expect(design.design.value?.name).toBe("sb-spring");
    expect([design.status.value, design.locked.value]).toEqual(["building", false]);
  });

  it("is renamed over the version it is listed at, and read again when it changed meanwhile (412)", async () => {
    const { design, platform } = await openAcme();
    platform
      .on("PATCH", DESIGN, status(412))
      .on("GET", SOURCES, { name: "sb-acme", files: { a: "2" }, sourcesHash: "h2", stale: false });

    expect(await design.rename("sb-acme", "Acme two")).toBe(false);
    await flushPromises();

    expect(platform.to(DESIGN, "PATCH").map((x) => x.body)).toEqual([{ name: "sb-acme", title: "Acme two", baseHash: "sb-acme-hash" }]);
    expect(design.design.value?.sourcesHash).toBe("h2");
    // the gallery shows that the design was not changed
    expect(design.actionErrors.value).toEqual([]);
  });

  it("is read again when its deletion is refused because it changed meanwhile (412)", async () => {
    const { design, platform } = await openAcme();
    platform
      .on("DELETE", DESIGN, status(412))
      .on("GET", SOURCES, { name: "sb-acme", files: { a: "2" }, sourcesHash: "h2", stale: false });

    expect(await design.remove("sb-acme")).toBe(false);
    await flushPromises();

    expect(design.design.value?.sourcesHash).toBe("h2");
  });

  it("stays open when the save of the one open before is answered late", async () => {
    const { design, platform } = await openAcme();
    let answer!: () => void;
    const waiting = new Promise<void>((resolve) => (answer = resolve));
    platform.on("PUT", SOURCES, async () => {
      await waiting;
      return { name: "sb-acme", files: { a: "2" }, sourcesHash: "second", stale: false };
    });
    const saving = design.saveSources({ theme: "sb-acme", files: { a: "2" }, baseHash: "sb-acme-hash" });
    await design.open("sb-spring");

    answer();

    expect((await saving)?.sourcesHash).toBe("second");
    expect(design.design.value?.name).toBe("sb-spring");
  });

  it("is not shown as building once an edit goes back to an earlier saved look", async () => {
    const { design, platform } = await openAcme();
    const first = await designSourcesHash({ a: "1" });
    platform
      .on("GET", SOURCES, { name: "sb-acme", files: { a: "1" }, sourcesHash: first, stale: false })
      .on("PUT", SOURCES, { name: "sb-acme", files: { a: "2" }, sourcesHash: "second", stale: false })
      .on("PUT", CSS, {});
    await design.load(STORE);
    const built = (sourcesHash: string) =>
      design.onBuilt({ type: "themeBuilt", theme: "sb-acme", sourcesHash, builtWith: "2.40.0", css: "a{}", violations: [], hints: [] } as never);
    built(first);
    await design.saveSources({ theme: "sb-acme", files: { a: "2" }, baseHash: first });
    built("second");
    await flushPromises();

    await design.preview({ a: "1" });
    expect(design.status.value).toBe("building");
    built(first);

    expect(design.status.value).toBe("built");
  });

  it("leaves the list, with the server's reason shown, when its deletion is refused because it was deleted elsewhere (400)", async () => {
    const { design, platform } = await openAcme();
    platform
      .on("DELETE", DESIGN, () => new Response(JSON.stringify({ errors: ["The theme has no design sb-acme."] }), { status: 400 }))
      .on("GET", "/api/site-builder/theme/designs", { designs: [summary("sb-spring")], choice: { draft: "sb-spring" }, limit: 20 });

    expect(await design.remove("sb-acme")).toBe(false);
    await flushPromises();

    expect(design.list.value?.designs.map((x) => x.name)).toEqual(["sb-spring"]);
    expect(design.actionErrors.value).toEqual(["The theme has no design sb-acme."]);
  });
});

describe("another design opened while the first one's answer is on its way", () => {
  const LIST = "/api/site-builder/theme/designs";
  const SOURCES = "/api/site-builder/theme/design/sources";

  async function openAcme(stale: boolean) {
    const onSaved = vi.fn();
    const platform = fakePlatform()
      .on("GET", LIST, { designs: [summary("sb-acme"), summary("sb-spring")], choice: { draft: "sb-acme" }, limit: 20 })
      .on("GET", SOURCES, ({ query }: { query: Record<string, string> }) => ({ name: query.name, files: { a: "1" }, sourcesHash: `${query.name}-hash`, stale }))
      .install();
    const design = effectScope().run(() =>
      useThemeDesign({
        builds: () => true,
        // no build starts by itself, so "building" can only come from the save
        connected: () => false,
        send: () => {},
        frontendVersion: () => "2.40.0",
        designs: () => ["classic", "soft"],
        catalogHash: () => "abc12345",
        maySave: true,
        onSaved,
      }),
    )!;
    await design.load(STORE);
    return { design, platform, onSaved };
  }

  function late<T>(answer: T) {
    let give!: () => void;
    const waiting = new Promise<void>((resolve) => (give = resolve));
    return { answer: async () => (await waiting, answer), give };
  }

  const build = { type: "themeBuilt", theme: "sb-acme", sourcesHash: "sb-acme-hash", builtWith: "2.40.0", css: "a{}", violations: [], hints: [] } as never;

  it("is not shown the refusal of the first one's CSS", async () => {
    const { design, platform } = await openAcme(true);
    const refusal = late(status(400));
    platform.on("PUT", CSS, refusal.answer);
    design.onBuilt(build);
    expect(design.status.value).toBe("building");

    await design.open("sb-spring");
    expect(design.status.value).toBe("stale");
    refusal.give();
    await flushPromises();

    expect([design.status.value, design.refused.value]).toEqual(["stale", undefined]);
  });

  it("still says that the theme's drafts changed once the first one's CSS is saved", async () => {
    const { design, platform, onSaved } = await openAcme(true);
    const saved = late({});
    platform.on("PUT", CSS, saved.answer);
    design.onBuilt(build);

    await design.open("sb-spring");
    saved.give();
    await flushPromises();

    expect(onSaved).toHaveBeenCalledTimes(1);
    expect(design.design.value).toMatchObject({ name: "sb-spring", stale: true });
  });

  it("keeps the list that was being read", async () => {
    const { design, platform } = await openAcme(false);
    const list = late({ designs: [summary("sb-acme"), summary("sb-spring"), summary("sb-new")], choice: { draft: "sb-new" }, limit: 20 });
    platform.on("GET", LIST, list.answer);
    const reading = design.load(STORE);

    await design.open("sb-spring");
    list.give();
    await reading;

    expect(design.list.value?.designs.map((x) => x.name)).toContain("sb-new");
    expect([design.choice.value, design.opened.value, design.design.value?.name]).toEqual(["sb-new", "sb-spring", "sb-spring"]);
  });
});

it("the look is locked until the first list of designs is there, as the store may show an own one", async () => {
  fakePlatform().on("GET", "/api/site-builder/theme/designs", { designs: [], choice: { draft: "soft" }, limit: 20 }).install();
  const design = openDesigns();

  const loading = design.load(STORE);
  expect(design.locked.value).toBe(true);
  await loading;

  expect(design.locked.value).toBe(false);
});
