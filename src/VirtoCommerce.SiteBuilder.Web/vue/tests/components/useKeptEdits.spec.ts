import { afterEach, describe, expect, it, vi } from "vitest";
import { effectScope, nextTick, ref } from "vue";
import { useKeptEdits, type EditsSource } from "../../src/modules/designer/useKeptEdits";

const PREFIX = "vc-page-designer-unsaved-edits/u1/";

function source(key: string) {
  const saved = ref("saved");
  const value = ref("saved");
  const open = ref(true);
  const name = ref(key);
  const edits: EditsSource<string> = {
    key: () => (open.value ? name.value : undefined),
    dirty: () => value.value !== saved.value,
    take: () => value.value,
    give: (kept) => {
      if (typeof kept !== "string") throw new TypeError("not a page");
      value.value = kept;
    },
  };
  return { edits, saved, value, open, name };
}

function setUp(...sources: ReturnType<typeof source>[]) {
  const scope = effectScope();
  const kept = scope.run(() => useKeptEdits(() => "u1", sources.map((x) => x.edits)))!;
  return { kept, scope };
}

const stored = (key: string) => JSON.parse(sessionStorage.getItem(PREFIX + key) ?? "null")?.value;
const keep = (key: string, value: unknown, format = 1) => sessionStorage.setItem(PREFIX + key, JSON.stringify({ format, savedAt: "2026-12-08T10:15:00.000Z", value }));

afterEach(() => vi.useRealTimers());

describe("useKeptEdits", () => {
  it("writes over no kept edits before they are offered, and keeps a document with none from its first edit", async () => {
    vi.useFakeTimers();
    const page = source("s/page/1");
    const look = source("s/default/look");
    keep("s/page/1", "kept");
    const { kept } = setUp(page, look);

    page.value.value = "edited";
    look.value.value = "edited";
    await nextTick();
    vi.runAllTimers();

    expect(stored("s/page/1")).toBe("kept");
    expect(stored("s/default/look")).toBe("edited");
    expect(kept.found().map((x) => x.value)).toEqual(["kept"]);
  });

  it("returns kept edits once, gives them back on restore, and keeps them from then on", () => {
    const page = source("s/page/1");
    keep("s/page/1", "kept");
    const { kept } = setUp(page);

    const found = kept.found();
    expect(found.map((x) => [x.key, x.value, x.savedAt.toISOString()])).toEqual([[PREFIX + "s/page/1", "kept", "2026-12-08T10:15:00.000Z"]]);
    expect(kept.found()).toEqual([]);

    kept.restore(found);
    expect(page.value.value).toBe("kept");
    expect(stored("s/page/1")).toBe("kept");
  });

  it("deletes declined kept edits", () => {
    keep("s/page/1", "kept");
    const { kept } = setUp(source("s/page/1"));

    kept.discard(kept.found());

    expect(sessionStorage.getItem(PREFIX + "s/page/1")).toBeNull();
  });

  it("leaves put-off kept edits as they are, writes nothing over them, and offers them again", async () => {
    vi.useFakeTimers();
    const page = source("s/page/1");
    keep("s/page/1", "kept");
    const { kept, scope } = setUp(page);

    kept.postpone(kept.found());
    page.value.value = "edited";
    await nextTick();
    vi.runAllTimers();
    kept.flush();
    expect(kept.held()).toEqual([]);
    expect(stored("s/page/1")).toBe("kept");
    expect(kept.found().map((x) => x.value)).toEqual(["kept"]);

    scope.stop();
    expect(stored("s/page/1")).toBe("kept");
  });

  it("ignores a kept entry it cannot read, or one another version kept", () => {
    sessionStorage.setItem(PREFIX + "s/page/1", "{not json");
    keep("s/page/2", "kept", 0);
    const { kept } = setUp(source("s/page/1"), source("s/page/2"));

    expect(kept.found()).toEqual([]);
  });

  it("drops kept edits the document cannot take, and keeps the document's own from then on", () => {
    const page = source("s/page/1");
    keep("s/page/1", { not: "a page" });
    const { kept } = setUp(page);

    kept.restore(kept.found());
    expect(page.value.value).toBe("saved");
    expect(sessionStorage.getItem(PREFIX + "s/page/1")).toBeNull();

    page.value.value = "edited";
    kept.flush();
    expect(stored("s/page/1")).toBe("edited");
  });

  it("forgets what another user left in the tab", () => {
    const other = "vc-page-designer-unsaved-edits/u2/s/page/1";
    sessionStorage.setItem(other, JSON.stringify({ format: 1, savedAt: "2026-12-08T10:15:00.000Z", value: "theirs" }));
    sessionStorage.setItem("vc-page-designer-full-view", "true");
    const { kept } = setUp(source("s/page/1"));

    expect(kept.found()).toEqual([]);
    expect(sessionStorage.getItem(other)).toBeNull();
    expect(sessionStorage.getItem("vc-page-designer-full-view")).toBe("true");
  });

  it("drops the edits held before another document opened, not the new one's", () => {
    const page = source("s/page/1");
    const { kept } = setUp(page);
    kept.found();
    page.value.value = "edited";
    kept.flush();
    const given = kept.held();

    // the next document opens in its place
    page.name.value = "s/page/2";
    keep("s/page/2", "kept for the next one");
    kept.drop(given);

    expect(sessionStorage.getItem(PREFIX + "s/page/1")).toBeNull();
    expect(stored("s/page/2")).toBe("kept for the next one");
  });

  it("writes on flush, and removes the kept edits once the document is as saved", () => {
    const page = source("s/page/1");
    const { kept } = setUp(page);
    kept.found();

    page.value.value = "edited";
    kept.flush();
    expect(stored("s/page/1")).toBe("edited");

    page.saved.value = "edited";
    kept.flush();
    expect(sessionStorage.getItem(PREFIX + "s/page/1")).toBeNull();
  });

  it("drops only the kept edits it has offered", () => {
    const page = source("s/page/1");
    const look = source("s/default/look");
    keep("s/default/look", "kept");
    look.open.value = false;
    const { kept } = setUp(page, look);
    kept.found();
    page.value.value = "edited";
    kept.flush();
    look.open.value = true;

    kept.drop();
    expect(sessionStorage.getItem(PREFIX + "s/page/1")).toBeNull();
    expect(stored("s/default/look")).toBe("kept");
  });

  it("drops the edits given up when its scope ends, and keeps them again after an edit made first", async () => {
    vi.useFakeTimers();
    const page = source("s/page/1");
    const { kept, scope } = setUp(page);
    kept.found();
    page.value.value = "edited";
    kept.flush();

    kept.giveUp();
    page.value.value = "edited after a close that did not happen";
    await nextTick();
    vi.runAllTimers();
    expect(stored("s/page/1")).toBe("edited after a close that did not happen");

    kept.giveUp();
    scope.stop();
    expect(sessionStorage.getItem(PREFIX + "s/page/1")).toBeNull();
  });

  it("writes an edit still waiting for the pause when its scope ends", async () => {
    vi.useFakeTimers();
    const page = source("s/page/1");
    const { kept, scope } = setUp(page);
    kept.found();

    page.value.value = "edited";
    await nextTick();
    scope.stop();

    expect(stored("s/page/1")).toBe("edited");
  });

  it("keeps nothing while no user is known", () => {
    const page = source("s/page/1");
    const scope = effectScope();
    const kept = scope.run(() => useKeptEdits(() => undefined, [page.edits]))!;

    expect(kept.found()).toEqual([]);
    page.value.value = "edited";
    kept.flush();
    expect(sessionStorage.length).toBe(0);
  });
});
