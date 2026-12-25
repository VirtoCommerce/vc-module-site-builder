import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { flushPromises, mount } from "@vue/test-utils";
import DesignScene from "../../src/modules/designer/components/DesignScene.vue";
import type { DesignScene as Scene } from "../../src/modules/designer/useDesignScenes";

let show: (visible: boolean) => Promise<void>;

beforeEach(() => {
  vi.useFakeTimers();
  vi.stubGlobal(
    "IntersectionObserver",
    class {
      constructor(callback: (entries: { isIntersecting: boolean }[]) => void) {
        show = (isIntersecting) => {
          callback([{ isIntersecting }]);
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
  const scene = vi.fn<(design: string) => Promise<Scene>>();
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

  it("says why there is none", async () => {
    const { wrapper } = await mountScene({ unavailable: "unbuilt" });
    await show(true);

    expect(wrapper.text()).toBe("The preview shows once the design's CSS is built.");
  });
});
