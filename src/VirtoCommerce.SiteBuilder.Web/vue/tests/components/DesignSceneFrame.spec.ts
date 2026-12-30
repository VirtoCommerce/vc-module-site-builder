import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { flushPromises, mount } from "@vue/test-utils";
import DesignScene from "../../src/modules/designer/components/DesignScene.vue";
import type { DesignScene as Scene } from "../../src/modules/designer/useDesignScenes";

let show: (...visible: boolean[]) => Promise<void>;

beforeEach(() => {
  vi.useFakeTimers();
  vi.stubGlobal(
    "IntersectionObserver",
    class {
      constructor(callback: (entries: { isIntersecting: boolean }[]) => void) {
        show = (...visible) => {
          callback(visible.map((isIntersecting) => ({ isIntersecting })));
          return flushPromises();
        };
      }
      observe() {}
      disconnect() {}
    },
  );
});

afterEach(() => {
  vi.useRealTimers();
});

async function mountScene(...answers: Scene[]) {
  const scene = vi.fn<(design: string, wanted: () => boolean) => Promise<Scene | undefined>>();
  answers.forEach((x) => scene.mockResolvedValueOnce(x));
  const wrapper = mount(DesignScene, { props: { design: "soft", scene, revision: "1" } });
  // the observer starts a tick after the mount
  await flushPromises();
  const revise = async (revision: string) => {
    await wrapper.setProps({ revision });
    // longer than the pause an edited look waits for
    await vi.advanceTimersByTimeAsync(1000);
    await flushPromises();
  };
  const shown = () => (wrapper.find("iframe").exists() ? wrapper.find("iframe").attributes("srcdoc") : undefined);
  return { wrapper, scene, revise, shown };
}

describe("a design's scene on its card", () => {
  it("is drawn once it shows, and holds its document only while it does", async () => {
    const { scene, shown } = await mountScene({ srcdoc: "one" });
    expect(scene).not.toHaveBeenCalled();

    await show(true);
    expect(shown()).toBe("one");

    await show(false);
    expect(shown()).toBeUndefined();

    await show(true);
    expect(shown()).toBe("one");
    expect(scene).toHaveBeenCalledTimes(1);
  });

  it("is shown in a frame with every sandbox restriction on", async () => {
    const { wrapper } = await mountScene({ srcdoc: "one" });
    await show(true);

    expect(wrapper.find("iframe").attributes("sandbox")).toBe("");
  });

  it("stays while the preview reloads, and is drawn again once the preview is back", async () => {
    const { revise, shown } = await mountScene({ srcdoc: "one" }, { unavailable: "connecting" }, { srcdoc: "two" });
    await show(true);

    await revise("away");
    expect(shown()).toBe("one");

    await revise("1");
    expect(shown()).toBe("two");
  });

  it("does not let an answer that comes late replace the newer scene", async () => {
    const { scene, revise, shown } = await mountScene();
    let answerLate!: (scene: Scene) => void;
    scene.mockReturnValueOnce(new Promise((resolve) => (answerLate = resolve))).mockResolvedValueOnce({ srcdoc: "new" });
    await show(true);
    await revise("2");

    answerLate({ srcdoc: "old" });
    await flushPromises();

    expect(shown()).toBe("new");
  });

  it.each([
    ["the preview does not answer", () => Promise.resolve<Scene>({ unavailable: "unanswered" })],
    ["the server fails", () => Promise.reject(new Error("500"))],
  ])("stays when %s, and is drawn again the next time it shows", async (_, answer) => {
    vi.spyOn(console, "warn").mockImplementation(() => undefined);
    const { wrapper, scene, revise, shown } = await mountScene({ srcdoc: "one" });
    await show(true);
    scene.mockImplementationOnce(answer).mockResolvedValueOnce({ srcdoc: "two" });

    await revise("2");
    expect(shown()).toBe("one");
    expect(wrapper.text()).toBe("");

    await show(false);
    await show(true);
    expect(shown()).toBe("two");
  });

  it("is drawn again after a reload shorter than the pause, which leaves the same revision", async () => {
    const { wrapper, scene, revise, shown } = await mountScene({ unavailable: "unanswered" }, { srcdoc: "one" });
    await show(true);
    expect(shown()).toBeUndefined();

    await wrapper.setProps({ revision: "away" });
    await revise("1");

    expect(scene).toHaveBeenCalledTimes(2);
    expect(shown()).toBe("one");
  });

  it("is wanted until it hides, a newer one is asked for or its card goes", async () => {
    const { wrapper, scene, revise } = await mountScene();
    scene.mockReturnValue(new Promise(() => undefined));
    const wanted = () => scene.mock.calls.map(([, isWanted]) => isWanted());

    await show(true);
    expect(wanted()).toEqual([true]);
    await show(false);
    expect(wanted()).toEqual([false]);

    await show(true);
    await revise("2");
    expect(wanted()).toEqual([false, true]);

    wrapper.unmount();
    expect(wanted()).toEqual([false, false]);
  });

  it("is drawn when it shows again after its turn was skipped", async () => {
    const { scene, shown } = await mountScene();
    scene.mockResolvedValueOnce(undefined).mockResolvedValueOnce({ srcdoc: "one" });
    await show(true);
    await show(false);

    await show(true);

    expect(shown()).toBe("one");
  });

  it("goes by the last of the changes seen at once", async () => {
    const { shown } = await mountScene({ srcdoc: "one" });

    await show(false, true);

    expect(shown()).toBe("one");
  });

  it("says why there is none", async () => {
    const { wrapper } = await mountScene({ unavailable: "unbuilt" });
    await show(true);

    expect(wrapper.text()).toBe("The preview shows once the design's CSS is built.");
  });
});
