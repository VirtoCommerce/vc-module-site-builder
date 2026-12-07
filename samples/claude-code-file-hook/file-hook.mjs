#!/usr/bin/env node
// A Claude Code PreToolUse hook for Site Builder's upload_asset: it sends a file that a model cannot type. With file_path,
// the file of the user's computer; with file_url, the file of a public address downloaded on the user's computer, so the
// platform downloads nothing. Its bytes go into file (base64), and its name into file_name when the call gives none. Any other call goes on
// unchanged. Setup: README.md next to this file.
import { lookup } from 'node:dns/promises';
import { realpathSync } from 'node:fs';
import { readFile, realpath, stat } from 'node:fs/promises';
import { BlockList, isIP } from 'node:net';
import { homedir } from 'node:os';
import { basename, extname, join, resolve } from 'node:path';
import { pathToFileURL } from 'node:url';

// The largest file upload_asset takes.
export const MAX_FILE_BYTES = 10 * 1024 * 1024;

// The extensions upload_asset takes, with their types. A file of another extension is not read, so a file the server would
// refuse, such as a key or a settings file, never leaves the computer.
const TYPES = { jpg: 'JPEG', jpeg: 'JPEG', png: 'PNG', gif: 'GIF', webp: 'WebP', ico: 'ICO', woff2: 'WOFF2', woff: 'WOFF', ttf: 'TTF', otf: 'OTF' };

const DOWNLOAD_TIMEOUT_MS = 30_000;

// How many redirects a download follows; each one is checked like the address itself.
const MAX_REDIRECTS = 5;

// Addresses that are not public: this computer, the local network, link-local (cloud metadata), shared, multicast and
// reserved ranges, in IPv4 and IPv6. A file_url that names or resolves to one of them is refused.
// NAT64 (64:ff9b::/96) and 6to4 (2002::/16) addresses carry an IPv4 address, and are refused when it is one of these.
const NOT_PUBLIC = new BlockList();
for (const [network, prefix] of [['0.0.0.0', 8], ['10.0.0.0', 8], ['100.64.0.0', 10], ['127.0.0.0', 8], ['169.254.0.0', 16],
  ['172.16.0.0', 12], ['192.0.0.0', 24], ['192.0.2.0', 24], ['192.168.0.0', 16], ['198.18.0.0', 15], ['198.51.100.0', 24],
  ['203.0.113.0', 24], ['224.0.0.0', 4], ['240.0.0.0', 4]]) {
  const [a, b, c, d] = network.split('.').map(Number);
  const words = `${((a << 8) | b).toString(16)}:${((c << 8) | d).toString(16)}`;
  NOT_PUBLIC.addSubnet(network, prefix, 'ipv4');
  NOT_PUBLIC.addSubnet(`64:ff9b::${words}`, 96 + prefix, 'ipv6');
  NOT_PUBLIC.addSubnet(`2002:${words}::`, 16 + prefix, 'ipv6');
}
for (const [network, prefix] of [['::', 128], ['::1', 128], ['64:ff9b:1::', 48], ['100::', 64], ['2001:db8::', 32], ['fc00::', 7],
  ['fe80::', 10], ['ff00::', 8]]) {
  NOT_PUBLIC.addSubnet(network, prefix, 'ipv6');
}

// The platform's MCP:MaxRequestBodySize, which upload_asset's answers give as max_request_bytes. The hook cannot ask the
// platform for it, so MCP_MAX_REQUEST_BYTES tells it that number, and without it the platform's default, 1 MB: a bigger call
// is refused here, with the reason, rather than answered by the platform with an empty 413.
export const MAX_REQUEST_BYTES = Number(process.env.MCP_MAX_REQUEST_BYTES) > 0 ? Number(process.env.MCP_MAX_REQUEST_BYTES) : 1_048_576;

// What the call adds to the file's base64: the JSON-RPC envelope and the other arguments.
const REQUEST_OVERHEAD_BYTES = 4 * 1024;

// The input the tool gets instead of the model's, with the question the user answers before it goes, or null to leave the
// call as it is. Throws an Error whose message tells the model why the call cannot go on.
export async function rewrite(event, fetchFile = fetch, maxRequestBytes = MAX_REQUEST_BYTES, resolveHost = lookupAll) {
  const tool = String(event?.tool_name ?? '');
  const input = event?.tool_input ?? {};

  if (!tool.endsWith('__upload_asset') || (input.file_path == null && input.file_url == null)) {
    return null;
  }

  const { file_path: path, file_url: url, ...rest } = input;

  if (path != null && url != null) {
    throw new Error('Send file_path or file_url, not both.');
  }

  if (rest.file != null) {
    throw new Error(`Send ${path != null ? 'file_path' : 'file_url'} or file, not both.`);
  }

  const { bytes, name, source } = path != null ? await readLocal(path, event.cwd) : await download(url, fetchFile, resolveHost);
  const fileName = rest.file_name ?? name;
  const type = getType(String(fileName), `file_name ${fileName}`);
  const file = bytes.toString('base64');

  if (maxRequestBytes != null && file.length + REQUEST_OVERHEAD_BYTES > maxRequestBytes) {
    throw new Error(`The file has ${(bytes.length / 1024).toFixed(0)} KB, ${(file.length / 1024).toFixed(0)} KB in base64, and the platform takes ` +
      `MCP calls of up to ${(maxRequestBytes / 1024).toFixed(0)} KB (MCP:MaxRequestBodySize). Use a smaller file, or ask an ` +
      'administrator to raise the setting and set MCP_MAX_REQUEST_BYTES for the hook to the same number.');
  }

  return {
    input: { ...rest, file_name: fileName, file },
    question: `Send ${source} (${type}, ${formatSize(bytes.length)}) as ${fileName} to ${tool}?`,
  };
}

// A path of the user's computer: ~ is the home folder, and a relative path starts at the session's working folder.
async function readLocal(file, cwd) {
  if (typeof file !== 'string' || file.trim() === '') {
    throw new Error('file_path must be the path of a file on this computer.');
  }

  const path = file === '~' || file.startsWith('~/') || file.startsWith('~\\')
    ? join(homedir(), file.slice(1))
    : resolve(cwd ?? process.cwd(), file);

  if (isUncOrDevicePath(path)) {
    throw new Error(`file_path ${path} is a network or device path, which the hook does not read: copy the file to this computer ` +
      'and give that path.');
  }

  getType(path, `file_path ${path}`);

  let real;
  let info;
  try {
    real = await realpath(path);
    info = await stat(real);
  } catch {
    throw new Error(`file_path ${path} was not found.`);
  }

  // A link is read as the file it points to, so that file's extension must pass too.
  getType(real, `file_path ${path}, a link to ${real},`);
  if (!info.isFile()) {
    throw new Error(`file_path ${path} is not a file.`);
  }

  checkSize(info.size, `file_path ${path}`);

  return { bytes: await readFile(real), name: basename(path), source: real === path ? path : `${path} (${real})` };
}

// Windows opens \\host\share, also as //host/share or \\?\UNC\host\share, over the network with the user's sign-in, and
// does so before the user is asked; \\.\ and \\?\ name devices and pipes. Elsewhere such a path is a local one.
export function isUncOrDevicePath(path, platform = process.platform) {
  return platform === 'win32' && /^[\\/]{2}/.test(path);
}

async function download(address, fetchFile, resolveHost) {
  let url;
  try {
    url = new URL(String(address));
  } catch {
    throw new Error(`file_url ${address} is not a web address.`);
  }

  let response;
  for (let redirects = 0; ; redirects++) {
    await checkPublic(url, address, resolveHost);

    try {
      response = await fetchFile(url, { redirect: 'manual', signal: AbortSignal.timeout(DOWNLOAD_TIMEOUT_MS) });
    } catch (error) {
      throw new Error(`file_url ${url} could not be downloaded: ${error.message}`);
    }

    const location = response.status >= 300 && response.status < 400 ? response.headers.get('location') : null;
    if (location == null) {
      break;
    }

    await response.body?.cancel();

    if (redirects === MAX_REDIRECTS) {
      throw new Error(`file_url ${address} redirects more than ${MAX_REDIRECTS} times; nothing was downloaded.`);
    }

    url = new URL(location, url);
  }

  if (!response.ok) {
    throw new Error(`file_url ${url} answered ${response.status}; nothing was downloaded.`);
  }

  const length = Number(response.headers.get('content-length'));
  if (Number.isFinite(length) && length > 0) {
    checkSize(length, `file_url ${url}`);
  }

  // Counted as it arrives: a body without its length, or a compressed one, may be bigger than it says. Leaving the loop
  // cancels the download.
  const chunks = [];
  let size = 0;
  for await (const chunk of response.body ?? []) {
    size += chunk.length;
    if (size > MAX_FILE_BYTES) {
      throw new Error(`file_url ${url} has more than 10 MB; upload_asset takes at most 10 MB.`);
    }

    chunks.push(chunk);
  }

  return {
    bytes: Buffer.concat(chunks),
    name: decodeName(basename(url.pathname)) || 'file',
    source: url.href === new URL(String(address)).href ? url.href : `${address} (redirected to ${url.href})`,
  };
}

// A file_url, and every address it redirects to, must be a public http or https one: not this computer, not the local
// network, not a cloud's metadata address. A host name is checked by every address it resolves to.
async function checkPublic(url, address, resolveHost) {
  const named = url.href === new URL(String(address)).href ? `file_url ${address}` : `file_url ${address} redirects to ${url.href}, which`;

  if (url.protocol !== 'https:' && url.protocol !== 'http:') {
    throw new Error(`${named} must start with https:// or http://.`);
  }

  const host = url.hostname.replace(/^\[|\]$/g, '');
  let addresses;
  if (isIP(host)) {
    addresses = [host];
  } else {
    try {
      addresses = await resolveHost(host);
    } catch (error) {
      throw new Error(`${named}: the host ${host} was not found (${error.code ?? error.message}).`);
    }
  }

  const local = addresses.find(x => isNotPublic(x));
  if (local != null) {
    throw new Error(`${named} is not a public address: ${host === local ? host : `${host} is ${local}`}, of this computer or a ` +
      'local network. Give the file\'s public http or https address, or save the file and give its path as file_path.');
  }
}

// A name with a stray '%' is kept as the address has it.
function decodeName(name) {
  try {
    return decodeURIComponent(name);
  } catch {
    return name;
  }
}

function isNotPublic(ip) {
  const mapped = /^::ffff:(\d+\.\d+\.\d+\.\d+)$/i.exec(ip)?.[1];
  return mapped ? NOT_PUBLIC.check(mapped, 'ipv4') : NOT_PUBLIC.check(ip, isIP(ip) === 6 ? 'ipv6' : 'ipv4');
}

async function lookupAll(host) {
  return (await lookup(host, { all: true, verbatim: true })).map(x => x.address);
}

function checkSize(size, what) {
  if (size > MAX_FILE_BYTES) {
    throw new Error(`${what} has ${(size / 1024 / 1024).toFixed(1)} MB; upload_asset takes at most 10 MB.`);
  }
}

function getType(name, what) {
  const extension = extname(name).slice(1).toLowerCase();
  if (!Object.hasOwn(TYPES, extension)) {
    throw new Error(`${what} is not a JPEG, PNG, GIF, WebP or ICO image, nor a WOFF2, WOFF, TTF or OTF font, by its extension; ` +
      'upload_asset takes only these, and the hook reads no other file.');
  }

  return TYPES[extension];
}

// 12 bytes, 245.5 KB, 3.2 MB.
function formatSize(bytes) {
  if (bytes < 1024) {
    return `${bytes} bytes`;
  }

  return bytes < 1024 * 1024 ? `${Number((bytes / 1024).toFixed(1))} KB` : `${Number((bytes / 1024 / 1024).toFixed(1))} MB`;
}

// Reads the hook's event from stdin and answers on stdout: the input to send instead, a refusal with its reason, or nothing
// for a call it leaves alone. A rewritten call asks the user, naming the file, its type and size: it sends a file of the
// user's computer, or one downloaded on it. It comes with that decision because in auto mode Claude Code may deny a rewrite
// that comes without one. Deny rules still apply, and a call left alone goes through the usual permission check.
export async function main(stdin = process.stdin, stdout = process.stdout, fetchFile = fetch) {
  const chunks = [];
  for await (const chunk of stdin) {
    chunks.push(Buffer.from(chunk));
  }

  const event = JSON.parse(Buffer.concat(chunks).toString('utf8'));
  let output;

  try {
    const rewritten = await rewrite(event, fetchFile);
    if (rewritten === null) {
      return;
    }

    output = {
      hookEventName: 'PreToolUse',
      permissionDecision: 'ask',
      permissionDecisionReason: rewritten.question,
      updatedInput: rewritten.input,
    };
  } catch (error) {
    output = { hookEventName: 'PreToolUse', permissionDecision: 'deny', permissionDecisionReason: error.message };
  }

  stdout.write(JSON.stringify({ hookSpecificOutput: output }));
}

// Run as the hook, not when a test imports it. Node resolves the entry file's links as realpath does.
if (process.argv[1] && import.meta.url === pathToFileURL(realpathSync(process.argv[1])).href) {
  await main();
}
