import { mount } from "@vue/test-utils";
import { expect, it, vi } from "vitest";
import { defineComponent, ref } from "vue";
import { ApiError } from "../../src/modules/designer/api";
import type { ThemeStatus } from "../../src/modules/designer/themePublication";
import type { ThemeDesignState } from "../../src/modules/designer/useThemeDesign";
import { useThemePublication } from "../../src/modules/designer/useThemePublication";
import { notification, popup } from "./support/vcShell";

const SOURCES = "design/sb-acme/sources.json";
const themeStatus = (version: string, drafts = [SOURCES]): ThemeStatus => ({
  drafts,
  newDrafts: [],
  draftVersions: Object.fromEntries(drafts.map((x) => [`default/${x}`, version])),
});

function open(options: { status?: ThemeStatus; publishTheme?: ReturnType<typeof vi.fn> } = {}) {
  popup.showConfirmation.mockImplementation(async () => popup.confirm);
  notification.error.mockClear();
  notification.success.mockClear();
  const status = ref<ThemeStatus | undefined>(options.status ?? themeStatus("v1"));
  const send = options.publishTheme ?? vi.fn(async () => 7);
  const designer = { storeId: ref("B2B-store"), themeStatus: status, refreshThemeStatus: vi.fn(async () => {}), publishTheme: send };
  const design = {
    designs: ref(["classic", "soft"]),
    label: () => "Acme",
    readList: vi.fn(async () => ({ designs: [{ name: "sb-acme", title: "Acme", deleted: false }], choice: { draft: "sb-acme" } })),
  };
  const notifyFailure = vi.fn();
  let publication!: ReturnType<typeof useThemePublication>;
  mount(
    defineComponent({
      setup() {
        publication = useThemePublication({
          designer: designer as never,
          design: design as unknown as ThemeDesignState,
          mayReadDesigns: true,
          versionShown: () => false,
          notifyFailure,
        });
        return () => null;
      },
    }),
  );
  const asked = () => popup.showConfirmation.mock.calls.map(([message]) => String(message));
  return { publishTheme: publication.publishTheme, status, send, design, notifyFailure, asked };
}

const refusedOnce = (after: () => void) =>
  vi
    .fn(async (): Promise<number> => 8)
    .mockImplementationOnce(async () => {
      after();
      throw new ApiError(412, "{}");
    });

it("publishes the versions confirmed and names the design the site will show", async () => {
  const page = open();

  expect(await page.publishTheme()).toBe(true);

  expect(page.asked()).toHaveLength(1);
  expect(page.asked()[0]).toContain("Acme");
  expect(page.send).toHaveBeenCalledWith({ [`default/${SOURCES}`]: "v1" });
  expect(notification.success).toHaveBeenCalledTimes(1);
});

it("sends nothing when it is not confirmed", async () => {
  popup.confirm = false;
  const page = open();

  expect(await page.publishTheme()).toBe(false);
  expect(page.send).not.toHaveBeenCalled();
});

it("asks once when it is called again while it runs, and again once it is over", async () => {
  const page = open();

  expect(await Promise.all([page.publishTheme(), page.publishTheme()])).toEqual([true, false]);
  expect(page.asked()).toHaveLength(1);
  expect(page.send).toHaveBeenCalledTimes(1);

  expect(await page.publishTheme()).toBe(true);
  expect(page.send).toHaveBeenCalledTimes(2);
});

it("asks again about the drafts as they are now when they changed meanwhile", async () => {
  const publishTheme = refusedOnce(() => (page.status.value = themeStatus("v2")));
  const page = open({ publishTheme });

  expect(await page.publishTheme()).toBe(true);

  expect(page.asked()).toHaveLength(2);
  expect(page.asked()[1]).not.toBe(page.asked()[0]);
  expect(page.design.readList.mock.calls).toEqual([["B2B-store"], ["B2B-store"]]);
  expect(publishTheme).toHaveBeenLastCalledWith({ [`default/${SOURCES}`]: "v2" });
});

it("stops when no draft is left to publish", async () => {
  const publishTheme = refusedOnce(() => (page.status.value = themeStatus("v2", [])));
  const page = open({ publishTheme });

  expect(await page.publishTheme()).toBe(true);

  expect(page.asked()).toHaveLength(1);
  expect(publishTheme).toHaveBeenCalledTimes(1);
  expect(notification.error).toHaveBeenCalledTimes(1);
});

it("publishes nothing without the versions of the drafts", async () => {
  const page = open({ status: { drafts: [SOURCES], newDrafts: [] } });

  expect(await page.publishTheme()).toBe(true);

  expect(page.asked()).toEqual([]);
  expect(page.send).not.toHaveBeenCalled();
  expect(notification.error).toHaveBeenCalledTimes(1);
});

it("tells of a publication refused for another reason", async () => {
  const page = open({
    publishTheme: vi.fn(async () => {
      throw new ApiError(400, "{}");
    }),
  });

  expect(await page.publishTheme()).toBe(true);
  expect(page.notifyFailure).toHaveBeenCalledTimes(1);
});
