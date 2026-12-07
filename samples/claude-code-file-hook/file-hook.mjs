#!/usr/bin/env node
// A Claude Code PreToolUse hook for Site Builder's upload_asset: it sends a file of the user's computer, named by file_path,
// that a model cannot type. Its bytes go into file (base64), and its name into file_name when the call gives none. Any other
// call goes on unchanged. Setup: README.md next to this file.
import { realpathSync } from 'node:fs';
import { readFile, realpath, stat } from 'node:fs/promises';
import { homedir } from 'node:os';
import { basename, extname, join, resolve } from 'node:path';
import { pathToFileURL } from 'node:url';

// The largest file upload_asset takes.
export const MAX_FILE_BYTES = 10 * 1024 * 1024;

// The extensions upload_asset takes, with their types. A file of another extension, such as a key or a settings file, is not
// read; the platform checks the content by its first bytes.
const TYPES = { jpg: 'JPEG', jpeg: 'JPEG', png: 'PNG', gif: 'GIF', webp: 'WebP', ico: 'ICO', woff2: 'WOFF2', woff: 'WOFF', ttf: 'TTF', otf: 'OTF' };

// The platform's MCP:MaxRequestBodySize, which upload_asset's answers give as max_request_bytes. The hook cannot ask the
// platform for it, so MCP_MAX_REQUEST_BYTES tells it that number, and without it the platform's default, 1 MB: a bigger call
// is refused here, with the reason, rather than answered by the platform with an empty 413.
export const MAX_REQUEST_BYTES = Number(process.env.MCP_MAX_REQUEST_BYTES) > 0 ? Number(process.env.MCP_MAX_REQUEST_BYTES) : 1_048_576;

// What the call adds to the file's base64: the JSON-RPC envelope and the other arguments.
const REQUEST_OVERHEAD_BYTES = 4 * 1024;

// The input the tool gets instead of the model's, with the question the user answers before it goes, or null to leave the
// call as it is. Throws an Error whose message tells the model why the call cannot go on.
export async function rewrite(event, maxRequestBytes = MAX_REQUEST_BYTES) {
  const tool = String(event?.tool_name ?? '');
  const input = event?.tool_input ?? {};

  if (!tool.endsWith('__upload_asset') || input.file_path == null) {
    return null;
  }

  const { file_path: path, ...rest } = input;

  if (rest.file != null) {
    throw new Error('Send file_path or file, not both.');
  }

  const { bytes, name, source } = await readLocal(path, event.cwd);
  const fileName = rest.file_name ?? name;
  const type = getType(String(fileName), `file_name ${fileName}`);
  const file = bytes.toString('base64');

  if (maxRequestBytes != null && file.length + REQUEST_OVERHEAD_BYTES > maxRequestBytes) {
    throw new Error(`The file has ${(bytes.length / 1024).toFixed(0)} KB, ${(file.length / 1024).toFixed(0)} KB in base64, and the platform takes ` +
      `MCP calls of up to ${(maxRequestBytes / 1024).toFixed(0)} KB (MCP:MaxRequestBodySize). Use a smaller file, or ask an ` +
      'administrator to raise the setting and set MCP_MAX_REQUEST_BYTES for the hook to the same number.');
  }

  const folder = shown(rest.folder ?? '');
  const library = `the asset library of store ${shown(rest.store_id ?? '')}`;
  const where = folder ? `folder ${folder} of ${library}` : library;
  return {
    input: { ...rest, file_name: fileName, file },
    question: `Send ${shown(source)} (${type}, ${formatSize(bytes.length)}) as ${shown(fileName)} to ${where}, where it gets a public link?`,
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

// The agent's text as the question shows it: no control or format characters, such as a line break or a right-to-left mark.
function shown(text) {
  return String(text).replace(/[\p{C}\p{Zl}\p{Zp}]/gu, '').trim();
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
// for a call it leaves alone. A rewritten call asks the user, naming the file, its type and size, and where it goes: it sends
// a file of the user's computer. It comes with that decision because in auto mode Claude Code may deny a rewrite
// that comes without one. Deny rules still apply, and a call left alone goes through the usual permission check.
export async function main(stdin = process.stdin, stdout = process.stdout) {
  const chunks = [];
  for await (const chunk of stdin) {
    chunks.push(Buffer.from(chunk));
  }

  const event = JSON.parse(Buffer.concat(chunks).toString('utf8'));
  let output;

  try {
    const rewritten = await rewrite(event);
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
