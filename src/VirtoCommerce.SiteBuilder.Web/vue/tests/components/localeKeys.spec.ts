import { expect, it } from "vitest";
import { i18n } from "./support/i18n";

const sources = import.meta.glob<string>("../../src/**/*.{vue,ts}", { query: "?raw", import: "default", eager: true });

it("the messages the source names in full are in the English dictionary", () => {
  const named = Object.entries(sources).flatMap(([file, source]) =>
    [...source.matchAll(/["'`](SITE_BUILDER(?:\.[A-Z0-9_]+)+)["'`]/g)].map((x) => ({ file, key: x[1]! })),
  );

  expect(named.length).toBeGreaterThan(0);
  // a constant may name a group, which the source completes with a key of it
  expect(named.filter((x) => !i18n.global.te(x.key) && !Object.keys(i18n.global.tm(x.key)).length)).toEqual([]);
});
