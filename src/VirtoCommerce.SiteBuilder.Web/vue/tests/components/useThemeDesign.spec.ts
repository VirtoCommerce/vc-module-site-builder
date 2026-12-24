import { flushPromises } from "@vue/test-utils";
import { effectScope } from "vue";
import { describe, expect, it } from "vitest";
import { designSourcesHash } from "../../src/modules/designer/themeDesign";
import { useThemeDesign } from "../../src/modules/designer/useThemeDesign";
import { fakePlatform, status } from "./support/fakePlatform";

const STORE = "B2B-store";
const CSS = "/api/site-builder/theme/css";

const summary = (name: string) => ({ name, title: name, base: "soft", sourcesHash: `${name}-hash`, status: "new", deleted: false });

describe("the CSS built from an own design", () => {
  it("is saved as the open design's, not as the one's the store shows", async () => {
    const platform = fakePlatform()
      .on("GET", "/api/site-builder/theme/designs", { designs: [summary("sb-acme"), summary("sb-spring")], choice: { draft: "sb-acme" }, limit: 20 })
      .on("GET", "/api/site-builder/theme/sources", ({ query }: { query: Record<string, string> }) => ({
        theme: query.theme,
        files: { [`designs/${query.theme}/index.scss`]: "" },
        sourcesHash: `${query.theme}-hash`,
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
    expect(design.design.value?.theme).toBe("sb-spring");

    design.onBuilt({ type: "themeBuilt", theme: "sb-spring", sourcesHash: "sb-spring-hash", builtWith: "2.40.0", css: "a{}", violations: [], hints: [] } as never);
    await flushPromises();

    expect(platform.to(CSS, "PUT").map((x) => (x.body as { theme?: string }).theme)).toEqual(["sb-spring"]);
  });
});

describe("the open own design", () => {
  const DESIGN = "/api/site-builder/theme/design";
  const SOURCES = "/api/site-builder/theme/sources";

  async function openAcme(leave?: () => Promise<boolean>) {
    const platform = fakePlatform()
      .on("GET", "/api/site-builder/theme/designs", { designs: [summary("sb-acme"), summary("sb-spring")], choice: { draft: "sb-acme" }, limit: 20 })
      .on("GET", SOURCES, ({ query }: { query: Record<string, string> }) => ({ theme: query.theme, files: { a: "1" }, sourcesHash: `${query.theme}-hash`, stale: false }))
      .on("POST", DESIGN, { theme: "sb-spring", files: { a: "1" }, sourcesHash: "sb-spring-hash", stale: false })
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
    expect(steps).toEqual(["leave after 0 writes", "leave after 0 writes"]);
    expect(design.opened.value).toBe("sb-spring");
  });

  it("says that it could not be read, locks its look, and is read when opened again", async () => {
    const { design, platform } = await openAcme();
    platform.on("GET", SOURCES, status(500));
    await design.open("sb-spring");
    expect([design.status.value, design.locked.value]).toEqual(["unread", true]);

    platform.on("GET", SOURCES, { theme: "sb-spring", files: { a: "1" }, sourcesHash: "sb-spring-hash", stale: false });
    await design.open("sb-spring");

    expect(design.design.value?.theme).toBe("sb-spring");
    expect([design.status.value, design.locked.value]).toEqual(["building", false]);
  });

  it("is read again when its deletion is refused because it changed meanwhile (412)", async () => {
    const { design, platform } = await openAcme();
    platform
      .on("DELETE", DESIGN, status(412))
      .on("GET", SOURCES, { theme: "sb-acme", files: { a: "2" }, sourcesHash: "h2", stale: false });

    expect(await design.remove("sb-acme")).toBe(false);
    await flushPromises();

    expect(design.design.value?.sourcesHash).toBe("h2");
  });

  it("is not shown as building once an edit goes back to an earlier saved look", async () => {
    const { design, platform } = await openAcme();
    const first = await designSourcesHash({ a: "1" });
    platform
      .on("GET", SOURCES, { theme: "sb-acme", files: { a: "1" }, sourcesHash: first, stale: false })
      .on("PUT", SOURCES, { theme: "sb-acme", files: { a: "2" }, sourcesHash: "second", stale: false })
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
});
