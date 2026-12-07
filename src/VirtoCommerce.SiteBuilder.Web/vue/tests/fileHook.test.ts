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

function recordingFetch(...responses: Response[]) {
  const urls: string[] = [];
  const fetchFile = async (url: URL) => {
    urls.push(url.href);
    return responses.shift() ?? new Response(null, { status: 500 });
  };

  return { urls, fetchFile };
}

function resolveTo(...addresses: string[]) {
  return async () => addresses;
}

async function savePng(t: TestContext) {
  // macOS gives the temporary folder through a link, which the question would name
  const folder = await realpath(await mkdtemp(join(tmpdir(), "file-hook-")));
  t.after(() => rm(folder, { recursive: true, force: true }));
  await writeFile(join(folder, "logo.png"), png);
  return folder;
}

test("a call that names neither file_path nor file_url, or another tool, goes on unchanged", async () => {
  assert.equal(await hook.rewrite(call({ file: png.toString("base64"), file_name: "logo.png" })), null);
  assert.equal(await hook.rewrite({ tool_name: "mcp__virto__search_assets", tool_input: { file_path: "logo.png" } }), null);
});

test("a call that names file_path and file_url both, or one of them with file, is refused", async () => {
  await assert.rejects(hook.rewrite(call({ file_path: "logo.png", file_url: "https://cdn.example.com/logo.png" })), {
    message: "Send file_path or file_url, not both.",
  });
  await assert.rejects(hook.rewrite(call({ file_path: "logo.png", file: "AAAA" })), { message: "Send file_path or file, not both." });
});

test("a file whose extension upload_asset does not take is refused before it is read", async (t) => {
  // neither file exists: a refusal for the extension shows that nothing looked for them
  await assert.rejects(hook.rewrite(call({ file_path: "/nowhere/.ssh/id_rsa" })), /file_path \/nowhere\/\.ssh\/id_rsa is not a JPEG/);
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

test("a file_url of this computer, a local network or a cloud's metadata address is refused before it is downloaded", async () => {
  const cases: [string, string[]][] = [
    ["http://127.0.0.1/logo.png", []],
    ["http://[::1]/logo.png", []],
    ["http://[::ffff:7f00:1]/logo.png", []],
    ["https://cdn.example.com/logo.png", ["10.0.0.5"]],
    ["https://cdn.example.com/logo.png", ["93.184.216.34", "192.168.1.20"]],
    ["https://cdn.example.com/logo.png", ["::ffff:169.254.169.254"]],
    ["https://cdn.example.com/logo.png", ["::ffff:7f00:1"]],
    ["https://cdn.example.com/logo.png", ["64:ff9b::a00:5"]],
    ["https://cdn.example.com/logo.png", ["2002:a9fe:a9fe::1"]],
  ];

  for (const [address, addresses] of cases) {
    const { urls, fetchFile } = recordingFetch();
    await assert.rejects(hook.rewrite(call({ file_url: address }), fetchFile, null, resolveTo(...addresses)), /is not a public address/);
    assert.deepEqual(urls, [], `${address} ${addresses.join(" ")}`);
  }
});

test("a NAT64 address of a public one is downloaded", async () => {
  const { fetchFile } = recordingFetch(new Response(png));
  const result = await hook.rewrite(call({ file_url: "https://cdn.example.com/logo.png" }), fetchFile, null, resolveTo("64:ff9b::808:808"));

  assert.equal(result.input.file, png.toString("base64"));
  assert.equal(result.input.file_name, "logo.png");
});

test("a name that does not decode is kept as the address has it", async () => {
  const { fetchFile } = recordingFetch(new Response(png));
  const result = await hook.rewrite(call({ file_url: "https://cdn.example.com/logo%.png" }), fetchFile, null, resolveTo("93.184.216.34"));

  assert.equal(result.input.file_name, "logo%.png");
});

test("a redirect to a local address is refused, and that address is not downloaded", async () => {
  const { urls, fetchFile } = recordingFetch(
    new Response(null, { status: 302, headers: { location: "http://169.254.169.254/latest/meta-data/logo.png" } }),
  );

  await assert.rejects(
    hook.rewrite(call({ file_url: "https://cdn.example.com/logo.png" }), fetchFile, null, resolveTo("93.184.216.34")),
    /redirects to http:\/\/169\.254\.169\.254\/latest\/meta-data\/logo\.png, which is not a public address/,
  );
  assert.deepEqual(urls, ["https://cdn.example.com/logo.png"]);
});

test("a download is counted as it arrives and stopped past 10 MB, whatever length it gives", async () => {
  const chunk = new Uint8Array(1024 * 1024);
  let pulled = 0;
  let cancelled = false;
  const body = new ReadableStream<Uint8Array>({
    pull(controller) {
      pulled++;
      controller.enqueue(chunk);
    },
    cancel() {
      cancelled = true;
    },
  });
  const { fetchFile } = recordingFetch(new Response(body));

  await assert.rejects(
    hook.rewrite(call({ file_url: "https://cdn.example.com/hero.png" }), fetchFile, null, resolveTo("93.184.216.34")),
    /has more than 10 MB/,
  );
  assert.equal(cancelled, true);
  assert.ok(pulled <= 12, `pulled ${pulled} MB`);
});

test("a file over the platform's request limit is refused before the call", async () => {
  const { fetchFile } = recordingFetch(new Response(new Uint8Array(800 * 1024)));

  await assert.rejects(
    hook.rewrite(call({ file_url: "https://cdn.example.com/hero.png" }), fetchFile, 1_048_576, resolveTo("93.184.216.34")),
    /MCP calls of up to 1024 KB/,
  );
});

test("a rewritten call asks the user, naming the file, its type and size, and sends the file's bytes", async (t) => {
  const folder = await savePng(t);
  let written = "";

  await hook.main([Buffer.from(JSON.stringify(call({ file_path: "logo.png", folder: "brand" }, folder)))], {
    write: (text: string) => (written += text),
  });

  const output = JSON.parse(written).hookSpecificOutput;
  assert.equal(output.permissionDecision, "ask");
  assert.equal(output.permissionDecisionReason, `Send ${join(folder, "logo.png")} (PNG, 8 bytes) as logo.png to ${tool}?`);
  assert.deepEqual(output.updatedInput, { store_id: "B2B-store", folder: "brand", file_name: "logo.png", file: png.toString("base64") });
});

test("a refused call is denied with the reason", async () => {
  let written = "";

  await hook.main([Buffer.from(JSON.stringify(call({ file_path: "/nowhere/credentials" })))], {
    write: (text: string) => (written += text),
  });

  const output = JSON.parse(written).hookSpecificOutput;
  assert.equal(output.permissionDecision, "deny");
  assert.match(output.permissionDecisionReason, /file_path \/nowhere\/credentials is not a JPEG/);
});
