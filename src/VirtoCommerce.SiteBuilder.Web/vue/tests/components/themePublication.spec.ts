import { expect, it } from "vitest";
import { parseThemeStatus } from "../../src/modules/designer/themePublication";

it("reads the drafts' versions only when each is one", () => {
  const read = (draftVersions: unknown) => parseThemeStatus({ drafts: ["a"], draftVersions }).draftVersions;

  expect(read({ "default/a": "v1" })).toEqual({ "default/a": "v1" });
  for (const broken of [undefined, null, "v1", ["v1"], { "default/a": 1 }, { "default/a": "v1", "default/b": null }]) expect(read(broken)).toBeUndefined();
});
