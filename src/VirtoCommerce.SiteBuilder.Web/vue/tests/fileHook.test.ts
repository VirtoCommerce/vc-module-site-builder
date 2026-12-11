import assert from "node:assert/strict";
import { mkdtemp, realpath, rm, symlink, writeFile } from "node:fs/promises";
import { tmpdir } from "node:os";
import { join } from "node:path";
import test, { before, type TestContext } from "node:test";

// The hook awaits at its top level, which a require of the module cannot load.
let hook: typeof import("../../../../samples/claude-code-file-hook/file-hook.mjs");
before(async () => {
  hook = await import("../../../../samples/claude-code-file-hook/file-hook.mjs");
});

const tool = "mcp__virto__upload_asset";
const png = Buffer.from([0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a]);

function call(input: Record<string, unknown>, cwd?: string) {
  return { tool_name: tool, tool_input: { store_id: "B2B-store", ...input }, cwd };
}

async function savePng(t: TestContext) {
  // macOS gives the temporary folder through a link, which the question would name
  const folder = await realpath(await mkdtemp(join(tmpdir(), "file-hook-")));
  t.after(() => rm(folder, { recursive: true, force: true }));
  await writeFile(join(folder, "logo.png"), png);
  return folder;
}

test("a call that names no file_path, or another tool, goes on unchanged", async () => {
  assert.equal(await hook.rewrite(call({ file: png.toString("base64"), file_name: "logo.png" })), null);
  assert.equal(await hook.rewrite({ tool_name: "mcp__virto__search_assets", tool_input: { file_path: "logo.png" } }), null);
});

test("a call that names file_path and file both is refused", async () => {
  await assert.rejects(hook.rewrite(call({ file_path: "logo.png", file: "AAAA" })), { message: "Send file_path or file, not both." });
});

test("a file whose extension upload_asset does not take is refused before it is read", async (t) => {
  // neither file exists: a refusal for the extension shows that nothing looked for them
  await assert.rejects(hook.rewrite(call({ file_path: "/nowhere/.ssh/id_rsa" })), /file_path .*[\\/]\.ssh[\\/]id_rsa is not a JPEG/);
  await assert.rejects(hook.rewrite(call({ file_path: "/nowhere/.env" })), /is not a JPEG/);

  const folder = await savePng(t);
  await assert.rejects(hook.rewrite(call({ file_path: "logo.png", file_name: "logo.svg" }, folder)), /file_name logo\.svg is not a JPEG/);
});

// Windows makes a link only with Developer Mode or as an administrator
test("a link is read as the file it points to, whose extension must pass too", { skip: process.platform === "win32" }, async (t) => {
  const folder = await savePng(t);
  await writeFile(join(folder, "id_rsa"), "secret");
  await symlink(join(folder, "id_rsa"), join(folder, "brand.png"));
  await assert.rejects(hook.rewrite(call({ file_path: "brand.png" }, folder)), /a link to .*id_rsa, is not a JPEG/);
});

// Windows makes a link only with Developer Mode or as an administrator
test("the link check refuses a path through a link before it is resolved, and other platforms follow the link", { skip: process.platform === "win32" }, async (t) => {
  const folder = await savePng(t);
  await symlink(folder, join(folder, "brand"));
  await symlink(join(folder, "logo.png"), join(folder, "linked.png"));

  for (const link of [join(folder, "linked.png"), join(folder, "brand", "logo.png")]) {
    await assert.rejects(hook.checkNoLinks(link, "win32"), /goes through a link/, link);
    await hook.checkNoLinks(link, "linux");
  }

  await hook.checkNoLinks(join(folder, "logo.png"), "win32");
  await assert.rejects(hook.checkNoLinks(join(folder, "missing.png"), "win32"), /was not found/);
});

test("a network or device path is refused on Windows, and is a local path elsewhere", () => {
  for (const path of ["\\\\host\\share\\logo.png", "//host/share/logo.png", "\\\\?\\UNC\\host\\share\\logo.png", "\\\\.\\pipe\\logo.png"]) {
    assert.equal(hook.isUncOrDevicePath(path, "win32"), true, path);
    assert.equal(hook.isUncOrDevicePath(path, "linux"), false, path);
  }

  assert.equal(hook.isUncOrDevicePath("C:\\brand\\logo.png", "win32"), false);
});

test("a network path is refused before it is opened", { skip: process.platform !== "win32" }, async () => {
  await assert.rejects(hook.rewrite(call({ file_path: "//host/share/logo.png" })), /file_path \\\\host\\share\\logo\.png is a network or device path/);
});

test("a file over the platform's request limit is refused before the call", async (t) => {
  const folder = await savePng(t);
  await writeFile(join(folder, "hero.png"), new Uint8Array(800 * 1024));

  await assert.rejects(hook.rewrite(call({ file_path: "hero.png" }, folder), 1_048_576), /MCP calls of up to 1024 KB/);
  assert.equal((await hook.rewrite(call({ file_path: "hero.png" }, folder), null))?.input.file_name, "hero.png");
});

test("MCP_MAX_REQUEST_BYTES gives the platform's limit, 0 none, and without it the platform's default", () => {
  assert.equal(hook.getMaxRequestBytes("2097152"), 2_097_152);
  assert.equal(hook.getMaxRequestBytes("0"), null);
  assert.equal(hook.getMaxRequestBytes("00"), null);
  assert.equal(hook.getMaxRequestBytes("0.0"), null);
  assert.equal(hook.getMaxRequestBytes(undefined), 1_048_576);
  assert.equal(hook.getMaxRequestBytes(""), 1_048_576);
  assert.equal(hook.getMaxRequestBytes("  "), 1_048_576);
  assert.equal(hook.getMaxRequestBytes("lots"), 1_048_576);
});

test("a rewritten call asks the user, naming the file, its type, size and store, and sends the file's bytes", async (t) => {
  const folder = await savePng(t);
  let written = "";

  await hook.main([Buffer.from(JSON.stringify(call({ file_path: "logo.png", folder: "brand" }, folder)))], {
    write: (text: string) => (written += text),
  });

  const output = JSON.parse(written).hookSpecificOutput;
  assert.equal(output.permissionDecision, "ask");
  assert.equal(
    output.permissionDecisionReason,
    `Send ${join(folder, "logo.png")} (PNG, 8 bytes) as logo.png to folder brand of the asset library of store B2B-store, where it gets a public link?`,
  );
  assert.deepEqual(output.updatedInput, { store_id: "B2B-store", folder: "brand", file_name: "logo.png", file: png.toString("base64") });
});

test("the question shows the agent's text without line breaks or direction marks", async (t) => {
  const folder = await savePng(t);
  const result = await hook.rewrite(call({ file_path: "logo.png", file_name: "approved\n\u2028\u202Egnp.png", folder: " " }, folder));

  assert.equal(
    result.question,
    `Send ${join(folder, "logo.png")} (PNG, 8 bytes) as approvedgnp.png to the asset library of store B2B-store, where it gets a public link?`,
  );
  assert.equal(result.input.file_name, "approved\n\u2028\u202Egnp.png");
});

test("a dry run's question says that nothing is kept", async (t) => {
  const folder = await savePng(t);
  const result = await hook.rewrite(call({ file_path: "logo.png", dryRun: true }, folder));

  assert.equal(
    result.question,
    `Send ${join(folder, "logo.png")} (PNG, 8 bytes) as logo.png to the asset library of store B2B-store for a check that keeps nothing?`,
  );
  assert.equal(result.input.dryRun, true);
});

test("a call in bypassPermissions mode, which may not ask the user, is refused", async (t) => {
  const folder = await savePng(t);
  await assert.rejects(hook.rewrite({ ...call({ file_path: "logo.png" }, folder), permission_mode: "bypassPermissions" }), /bypassPermissions/);
  assert.notEqual(await hook.rewrite({ ...call({ file_path: "logo.png" }, folder), permission_mode: "acceptEdits" }), null);
});

test("a refused call is denied with the reason", async () => {
  let written = "";

  await hook.main([Buffer.from(JSON.stringify(call({ file_path: "/nowhere/credentials" })))], {
    write: (text: string) => (written += text),
  });

  const output = JSON.parse(written).hookSpecificOutput;
  assert.equal(output.permissionDecision, "deny");
  assert.match(output.permissionDecisionReason, /file_path .*[\\/]nowhere[\\/]credentials is not a JPEG/);
});
