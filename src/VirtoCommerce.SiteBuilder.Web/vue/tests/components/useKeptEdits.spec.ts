import { afterEach, describe, expect, it, vi } from "vitest";
import { effectScope, nextTick, ref } from "vue";
import { useKeptEdits, type EditsSource } from "../../src/modules/designer/useKeptEdits";

const PREFIX = "vc-page-designer-unsaved-edits/u1/";

function source(key: string) {
  const saved = ref("saved");
  const value = ref("saved");
  const open = ref(true);
  const draft: EditsSource<string> = {
    key: () => (open.value ? key : undefined),
    dirty: () => value.value !== saved.value,
    take: () => value.value,
    give: (kept) => {
      if (typeof kept !== "string") throw new TypeError("not a page");
      value.value = kept;
    },
  };
  return { draft, saved, value, open };
}

function setUp(...sources: ReturnType<typeof source>[]) {
  const scope = effectScope();
  const drafts = scope.run(() => useKeptEdits(() => "u1", sources.map((x) => x.draft)))!;
  return { drafts, scope };
}

const stored = (key: string) => JSON.parse(sessionStorage.getItem(PREFIX + key) ?? "null")?.value;
const keep = (key: string, value: unknown, format = 1) => sessionStorage.setItem(PREFIX + key, JSON.stringify({ format, savedAt: "2026-12-08T10:15:00.000Z", value }));

afterEach(() => vi.useRealTimers());

describe("useKeptEdits", () => {
  it("keeps nothing for a document until its kept draft has been looked for", async () => {
    vi.useFakeTimers();
    const page = source("s/page/1");
    const { drafts } = setUp(page);

    page.value.value = "edited";
    await nextTick();
    vi.runAllTimers();
    expect(stored("s/page/1")).toBeUndefined();

    expect(drafts.found()).toEqual([]);
    page.value.value = "edited again";
    await nextTick();
    vi.runAllTimers();
    expect(stored("s/page/1")).toBe("edited again");
  });

  it("returns a kept draft once, gives it back on restore, and keeps it from then on", () => {
    const page = source("s/page/1");
    keep("s/page/1", "kept");
    const { drafts } = setUp(page);

    const found = drafts.found();
    expect(found.map((x) => [x.key, x.value, x.savedAt.toISOString()])).toEqual([[PREFIX + "s/page/1", "kept", "2026-12-08T10:15:00.000Z"]]);
    expect(drafts.found()).toEqual([]);

    drafts.restore(found);
    expect(page.value.value).toBe("kept");
    expect(stored("s/page/1")).toBe("kept");
  });

  it("deletes a declined draft", () => {
    keep("s/page/1", "kept");
    const { drafts } = setUp(source("s/page/1"));

    drafts.discard(drafts.found());

    expect(sessionStorage.getItem(PREFIX + "s/page/1")).toBeNull();
  });

  it("ignores a kept entry it cannot read, or one another version kept", () => {
    sessionStorage.setItem(PREFIX + "s/page/1", "{not json");
    keep("s/page/2", "kept", 0);
    const { drafts } = setUp(source("s/page/1"), source("s/page/2"));

    expect(drafts.found()).toEqual([]);
  });

  it("drops kept edits the document cannot take, and keeps the document's own from then on", () => {
    const page = source("s/page/1");
    keep("s/page/1", { not: "a page" });
    const { drafts } = setUp(page);

    drafts.restore(drafts.found());
    expect(page.value.value).toBe("saved");
    expect(sessionStorage.getItem(PREFIX + "s/page/1")).toBeNull();

    page.value.value = "edited";
    drafts.flush();
    expect(stored("s/page/1")).toBe("edited");
  });

  it("forgets what another user left in the tab", () => {
    const other = "vc-page-designer-unsaved-edits/u2/s/page/1";
    sessionStorage.setItem(other, JSON.stringify({ format: 1, savedAt: "2026-12-08T10:15:00.000Z", value: "theirs" }));
    sessionStorage.setItem("vc-page-designer-full-view", "true");
    const { drafts } = setUp(source("s/page/1"));

    expect(drafts.found()).toEqual([]);
    expect(sessionStorage.getItem(other)).toBeNull();
    expect(sessionStorage.getItem("vc-page-designer-full-view")).toBe("true");
  });

  it("drops the edits held before another document opened, not the new one's", () => {
    const page = source("s/page/1");
    const { drafts } = setUp(page);
    drafts.found();
    page.value.value = "edited";
    drafts.flush();
    const given = drafts.held();

    keep("s/page/2", "kept for the next one");
    drafts.drop(given);

    expect(sessionStorage.getItem(PREFIX + "s/page/1")).toBeNull();
    expect(stored("s/page/2")).toBe("kept for the next one");
  });

  it("writes on flush, and removes the draft once the document is as saved", () => {
    const page = source("s/page/1");
    const { drafts } = setUp(page);
    drafts.found();

    page.value.value = "edited";
    drafts.flush();
    expect(stored("s/page/1")).toBe("edited");

    page.saved.value = "edited";
    drafts.flush();
    expect(sessionStorage.getItem(PREFIX + "s/page/1")).toBeNull();
  });

  it("drops only the drafts it has offered, and after stop keeps nothing, not even on dispose", () => {
    const page = source("s/page/1");
    const look = source("s/default/look");
    keep("s/default/look", "kept");
    look.open.value = false;
    const { drafts, scope } = setUp(page, look);
    drafts.found();
    page.value.value = "edited";
    drafts.flush();
    look.open.value = true;

    drafts.drop();
    expect(sessionStorage.getItem(PREFIX + "s/page/1")).toBeNull();
    expect(stored("s/default/look")).toBe("kept");

    drafts.stop();
    scope.stop();
    expect(sessionStorage.getItem(PREFIX + "s/page/1")).toBeNull();
  });

  it("writes an edit still waiting for the pause when its scope ends", async () => {
    vi.useFakeTimers();
    const page = source("s/page/1");
    const { drafts, scope } = setUp(page);
    drafts.found();

    page.value.value = "edited";
    await nextTick();
    scope.stop();

    expect(stored("s/page/1")).toBe("edited");
  });

  it("keeps nothing while no user is known", () => {
    const page = source("s/page/1");
    const scope = effectScope();
    const drafts = scope.run(() => useKeptEdits(() => undefined, [page.draft]))!;

    expect(drafts.found()).toEqual([]);
    page.value.value = "edited";
    drafts.flush();
    expect(sessionStorage.length).toBe(0);
  });
});
