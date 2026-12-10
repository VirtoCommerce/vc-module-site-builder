import { afterEach, beforeEach } from "vitest";
import { config, enableAutoUnmount } from "@vue/test-utils";
import { i18n } from "./i18n";
import { resetVcShell } from "./vcShell";

config.global.plugins = [i18n];

beforeEach(resetVcShell);
afterEach(() => {
  document.body.innerHTML = "";
  localStorage.clear();
  sessionStorage.clear();
  i18n.global.locale.value = "en";
});
enableAutoUnmount(afterEach);
