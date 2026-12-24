import { flushPromises } from "@vue/test-utils";
import { effectScope } from "vue";
import { describe, expect, it } from "vitest";
import { useThemeDesign } from "../../src/modules/designer/useThemeDesign";
import { fakePlatform } from "./support/fakePlatform";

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
