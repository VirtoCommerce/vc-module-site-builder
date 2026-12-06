import { afterEach, beforeEach } from "vitest";
import { config, enableAutoUnmount } from "@vue/test-utils";
import { createI18n } from "vue-i18n";
import locales from "../../../src/modules/locales";
import { resetVcShell } from "./vcShell";

export const i18n = createI18n({ legacy: false, locale: "en", fallbackLocale: "en", missingWarn: false, fallbackWarn: false, messages: { en: locales.en as never } });

config.global.plugins = [i18n];

beforeEach(resetVcShell);
afterEach(() => {
  document.body.innerHTML = "";
  localStorage.clear();
  sessionStorage.clear();
});
enableAutoUnmount(afterEach);
