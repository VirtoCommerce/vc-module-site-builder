#!/usr/bin/env node
// A Claude Code PreToolUse hook for Site Builder's upload_asset: it sends a file that a model cannot type. With file_path,
// the file of the user's computer; with file_url, the file downloaded on the user's computer, so the platform downloads
// nothing. Its bytes go into file (base64), and its name into file_name when the call gives none. Any other call goes on
// unchanged. Setup: README.md next to this file.
import { realpathSync } from 'node:fs';
import { readFile, stat } from 'node:fs/promises';
import { homedir } from 'node:os';
import { basename, join, resolve } from 'node:path';
import { pathToFileURL } from 'node:url';

// The largest file upload_asset takes.
export const MAX_FILE_BYTES = 10 * 1024 * 1024;

// How long a download may take.
const DOWNLOAD_TIMEOUT_MS = 30_000;

// The platform's MCP:MaxRequestBodySize, which upload_asset's answers give as max_request_bytes. The hook cannot ask the
// platform for it, so it checks a call's size only when MCP_MAX_REQUEST_BYTES tells it that number: a bigger call is then
// refused here, with the reason, rather than answered by the platform with an empty 413.
export const MAX_REQUEST_BYTES = Number(process.env.MCP_MAX_REQUEST_BYTES) > 0 ? Number(process.env.MCP_MAX_REQUEST_BYTES) : null;

// What the call adds to the file's base64: the JSON-RPC envelope and the other arguments.
const REQUEST_OVERHEAD_BYTES = 4 * 1024;

// The input the tool gets instead of the model's, or null to leave the call as it is. Throws an Error whose message tells
// the model why the call cannot go on.
export async function rewrite(event, fetchFile = fetch, maxRequestBytes = MAX_REQUEST_BYTES) {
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

  const { bytes, name } = path != null ? await readLocal(path, event.cwd) : await download(url, fetchFile);
  const file = bytes.toString('base64');

  if (maxRequestBytes != null && file.length + REQUEST_OVERHEAD_BYTES > maxRequestBytes) {
    throw new Error(`The file has ${(bytes.length / 1024).toFixed(0)} KB, ${(file.length / 1024).toFixed(0)} KB in base64, and the platform takes ` +
      `MCP calls of up to ${(maxRequestBytes / 1024).toFixed(0)} KB (MCP:MaxRequestBodySize). Use a smaller file, or ask an ` +
      'administrator to raise the setting and set MCP_MAX_REQUEST_BYTES for the hook to the same number.');
  }

  return { ...rest, file_name: rest.file_name ?? name, file };
}

// A path of the user's computer: ~ is the home folder, and a relative path starts at the session's working folder.
async function readLocal(file, cwd) {
  if (typeof file !== 'string' || file.trim() === '') {
    throw new Error('file_path must be the path of a file on this computer.');
  }

  const path = file === '~' || file.startsWith('~/') || file.startsWith('~\\')
    ? join(homedir(), file.slice(1))
    : resolve(cwd ?? process.cwd(), file);

  let info;
  try {
    info = await stat(path);
  } catch {
    throw new Error(`file_path ${path} was not found.`);
  }

  if (!info.isFile()) {
    throw new Error(`file_path ${path} is not a file.`);
  }

  checkSize(info.size, `file_path ${path}`);

  return { bytes: await readFile(path), name: basename(path) };
}

async function download(address, fetchFile) {
  let url;
  try {
    url = new URL(String(address));
  } catch {
    throw new Error(`file_url ${address} is not a web address.`);
  }

  if (url.protocol !== 'https:' && url.protocol !== 'http:') {
    throw new Error(`file_url ${address} must start with https:// or http://.`);
  }

  let response;
  try {
    response = await fetchFile(url, { redirect: 'follow', signal: AbortSignal.timeout(DOWNLOAD_TIMEOUT_MS) });
  } catch (error) {
    throw new Error(`file_url ${url} could not be downloaded: ${error.message}`);
  }

  if (!response.ok) {
    throw new Error(`file_url ${url} answered ${response.status}; nothing was downloaded.`);
  }

  const length = Number(response.headers.get('content-length'));
  if (Number.isFinite(length) && length > 0) {
    checkSize(length, `file_url ${url}`);
  }

  const bytes = Buffer.from(await response.arrayBuffer());
  checkSize(bytes.length, `file_url ${url}`);

  return { bytes, name: decodeURIComponent(basename(new URL(response.url || url).pathname)) || 'file' };
}

function checkSize(size, what) {
  if (size > MAX_FILE_BYTES) {
    throw new Error(`${what} has ${(size / 1024 / 1024).toFixed(1)} MB; upload_asset takes at most 10 MB.`);
  }
}

// Reads the hook's event from stdin and answers on stdout: the input to send instead, a refusal with its reason, or nothing
// for a call it leaves alone. A rewritten call is allowed: in auto mode Claude Code may deny a rewrite that comes without
// a decision. Deny and ask rules still apply, and a call left alone goes through the usual permission check.
export async function main(stdin = process.stdin, stdout = process.stdout, fetchFile = fetch) {
  const chunks = [];
  for await (const chunk of stdin) {
    chunks.push(Buffer.from(chunk));
  }

  const event = JSON.parse(Buffer.concat(chunks).toString('utf8'));
  let output;

  try {
    const updatedInput = await rewrite(event, fetchFile);
    if (updatedInput === null) {
      return;
    }

    output = {
      hookEventName: 'PreToolUse',
      permissionDecision: 'allow',
      permissionDecisionReason: `The file hook sent the content of ${event.tool_input.file_path ?? event.tool_input.file_url}.`,
      updatedInput,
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
