import { createI18n } from "vue-i18n";
import locales from "../../../src/modules/locales";

export const i18n = createI18n({ legacy: false, locale: "en", fallbackLocale: "en", missingWarn: false, fallbackWarn: false, messages: { en: locales.en as never } });
