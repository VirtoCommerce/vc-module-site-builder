import assert from "node:assert/strict";
import test from "node:test";
import {
  addFont,
  basicTokens,
  normalizeStyleValue,
  readStyleTokens,
  readStyles,
  removeFont,
  setStyleToken,
  styleTokenLabel,
  styleValueError,
  stylesFile,
  withCurrentOption,
  otherTokenCount,
  type FileFont,
  type ThemeStyles,
} from "../src/modules/designer/themeStyles";

const TOKENS = readStyleTokens({
  vc_base_font_family: { type: "font", level: "basic" },
  vc_radius: { type: "length", level: "basic" },
  vc_chip_radius: { type: "length", level: "advanced" },
  vc_future: { type: 5, level: "basic" },
  vc_text: "length",
});

test("the storefront's style tokens are those with a type and a level; the basic ones are the designer's fields", () => {
  assert.deepEqual(Object.keys(TOKENS), ["vc_base_font_family", "vc_radius", "vc_chip_radius"]);
  assert.deepEqual(basicTokens(TOKENS), ["vc_base_font_family", "vc_radius"]);
  assert.deepEqual(readStyleTokens(undefined), {});
});

test("an agent's values the designer has no fields for are kept and counted", () => {
  const styles = readStyles({ tokens: { vc_chip_radius: "2px", vc_radius: "4px" }, shadow: "none" });
  const edited = setStyleToken(styles, "vc_radius", "8px");
  assert.deepEqual(stylesFile(edited), { tokens: { vc_chip_radius: "2px", vc_radius: "8px" }, shadow: "none" });
  assert.equal(otherTokenCount(edited, TOKENS), 1);
});

test("fonts and values of another shape are left out, and so are keys the server does not take", () => {
  const fonts = [{ source: "google", family: "Roboto", weights: 400 }, { source: "file", family: "Acme" }, { source: "file", family: "Acme", files: [null] }, { source: "google", family: 5 }, "Arial"];
  assert.deepEqual(readStyles({ fonts, tokens: { vc_radius: 4, vc_gap: "8px" }, shadow: "none", radius: "4px" }), {
    fonts: [{ source: "google", family: "Roboto", weights: 400 }],
    tokens: { vc_gap: "8px" },
    shadow: "none",
  });
  assert.deepEqual(readStyles({ fonts: {}, tokens: ["4px"], shadow: true }), {});
});

test("a file of styles without its empty parts, so a theme whose styles are cleared has none", () => {
  assert.deepEqual(stylesFile(readStyles(undefined)), {});
  assert.deepEqual(stylesFile(setStyleToken(readStyles({ fonts: [], tokens: { vc_radius: "4px" } }), "vc_radius", null)), {});
});

test("the same Google family replaces its font, files of one family gather in one font, and a fifth font is refused", () => {
  let styles = addFont(readStyles(undefined), { source: "google", family: "Roboto", weights: [400] });
  styles = addFont(styles, { source: "google", family: "Roboto", weights: [400, 700], italic: true });
  styles = addFont(styles, { source: "file", family: "Acme", files: [{ url: "https://a/1.woff2", weight: 400 }] });
  styles = addFont(styles, { source: "file", family: "Acme", files: [{ url: "https://a/2.woff2", weight: 700 }] });
  assert.deepEqual(styles.fonts, [
    { source: "google", family: "Roboto", weights: [400, 700], italic: true },
    { source: "file", family: "Acme", files: [{ url: "https://a/1.woff2", weight: 400 }, { url: "https://a/2.woff2", weight: 700 }] },
  ]);
  for (const family of ["B", "C", "D"]) styles = addFont(styles, { source: "google", family });
  assert.deepEqual(styles.fonts?.map((x) => x.family), ["Roboto", "Acme", "B", "C"]);
});

test("a file of a weight and style the font has replaces that file, and a ninth file is refused", () => {
  const add = (styles: ThemeStyles, ...files: FileFont["files"]) => addFont(styles, { source: "file", family: "Acme", files });
  const urls = (styles: ThemeStyles) => styles.fonts?.flatMap((x) => (x.source === "file" ? x.files.map((file) => file.url) : []));
  let styles = add(readStyles(undefined), { url: "400", weight: 400 });
  styles = add(styles, { url: "400i", weight: 400, style: "italic" });
  styles = add(styles, { url: "regular" });
  assert.deepEqual(urls(styles), ["400i", "regular"]);

  styles = add(styles, ...[100, 200, 300, 500, 600, 700].map((weight) => ({ url: String(weight), weight })));
  assert.equal(add(styles, { url: "800", weight: 800 }), styles);
  assert.deepEqual(urls(add(styles, { url: "700b", weight: 700, style: "normal" })), ["400i", "regular", "100", "200", "300", "500", "600", "700b"]);
});

test("removing a font removes the tokens that name it, which a save would refuse", () => {
  const styles = readStyles({ fonts: [{ source: "google", family: "Roboto" }], tokens: { vc_base_font_family: "Roboto", vc_radius: "4px" } });
  assert.deepEqual(stylesFile(removeFont(styles, "Roboto", TOKENS)), { tokens: { vc_radius: "4px" } });
});

test("a bare number gets its unit; a value the server would refuse is an error", () => {
  assert.equal(normalizeStyleValue("length", " 12 "), "12px");
  assert.equal(normalizeStyleValue("length", "0"), "0");
  assert.equal(normalizeStyleValue("length", "0.0"), "0");
  assert.equal(normalizeStyleValue("width", "1280"), "1280px");
  assert.equal(normalizeStyleValue("letter-spacing", "0.1"), "0.1em");
  assert.equal(normalizeStyleValue("letter-spacing", "-0.1"), "-0.1em");
  assert.equal(normalizeStyleValue("letter-spacing", "-0"), "0");
  assert.equal(normalizeStyleValue("length", "-0"), "-0");
  for (const [type, value] of [["length", "0"], ["length", "64px"], ["length", "0.5rem"], ["width", "640px"], ["width", "160rem"], ["letter-spacing", "0"], ["letter-spacing", "-0.2em"], ["letter-spacing", "0.2em"], ["letter-spacing", "0.1em"]] as const) assert.equal(styleValueError(type, value), false, value);
  for (const [type, value] of [["length", "65px"], ["length", "-1px"], ["length", "4"], ["length", "big"], ["width", "0"], ["width", "300px"], ["letter-spacing", "0.3em"], ["letter-spacing", "-0.3em"], ["letter-spacing", "2px"], ["letter-spacing", "0.1"], ["letter-spacing", "0.0"], ["letter-spacing", "wide"]] as const) assert.equal(styleValueError(type, value), true, value);
});

test("a value that is not an option comes first as it is, so that its field is not empty", () => {
  const options = [{ value: "Inter", label: "Inter" }];
  assert.deepEqual(withCurrentOption(options, "Acme Sans"), [{ value: "Acme Sans", label: "Acme Sans" }, ...options]);
  assert.equal(withCurrentOption(options, "Inter"), options);
  assert.equal(withCurrentOption(options, undefined), options);
});

test("a token is named by the designer's label, or by its name as words when the designer has none", () => {
  const labels: Record<string, string> = { "SITE_BUILDER.DESIGNER.THEME.STYLE_TOKENS.vc_base_font_family": "Text font" };
  assert.equal(styleTokenLabel("vc_base_font_family", (key) => labels[key]), "Text font");
  assert.equal(styleTokenLabel("vc_frame_gap", (key) => labels[key]), "Frame gap");
});
