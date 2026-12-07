# A Claude Code hook that sends files to upload_asset

`upload_asset` takes a file's bytes, in base64. A model cannot type the bytes of a logo or a font file. With this
`PreToolUse` hook, the model names the file instead, and the hook puts its bytes into the call before the call leaves the
computer:

| The model gives | The hook sends instead |
|---|---|
| `file_path`: the path of a file on the user's computer; `file_name` is optional | `file`: the file's bytes in base64; `file_name`: the file's own name when the call gives none |
| `file_url`: a public `https://` or `http://` address; `file_name` is optional | `file`: the bytes downloaded on the user's computer; `file_name`: the last part of the address when the call gives none |

The platform reads no file of the user's computer and downloads nothing: a download runs on the user's computer, with
the user's own network, as a browser would. A relative path starts at the session's working folder; `~` is the user's
home folder.

The hook refuses a call, with a reason the model sees, when the file's name or the `file_name` sent does not end in an
extension `upload_asset` takes (`jpg`, `jpeg`, `png`, `gif`, `webp`, `ico`, `woff2`, `woff`, `ttf`, `otf`: the hook
reads no other file), the file is missing, the path is a network or device one on Windows (`\\host\share`,
`//host/share`, `\\?\UNC\…`, `\\.\pipe\…`: Windows would connect with the user's sign-in before the user is asked), the
address is not `http` or `https`, the address or one it redirects to is not public (this computer, a local network, a
cloud's metadata address such as `169.254.169.254`; a host name is checked by every address it resolves to), the
address answers with an error, the file is over 10 MB or over the platform's limit ([Request size](#request-size)), or
the call names a file and its content both. The platform checks the file's type itself: an image or a font, by its first
bytes.

A call the hook rewrites asks the user first, with the file's path or address, its type and its size, for example
`Send /home/me/brand/logo.png (PNG, 84 KB) as logo.png to mcp__virto__upload_asset?`: it sends a file of the user's
computer, or one downloaded on it. Deny rules in the settings still apply. Other calls go on unchanged, through the usual
permission check.

A host name is resolved once for the check and again for the download, so a host that answers a public address and then
a local one (DNS rebinding) can still have a file of the local network downloaded. The download runs before the user is
asked, and the question shows the host name, not the address it resolved to; the platform keeps only images and fonts.

Without the hook, a call that names `file_path` or `file_url` reaches the server, which refuses it and says to install
the hook or send the bytes themselves. Hooks are a Claude Code feature: an assistant without them sends the bytes in the
call.

## Request size

The platform takes MCP calls up to its `MCP:MaxRequestBodySize`, and answers a bigger one with an empty `413` before the
call reaches `upload_asset`. A file goes in base64, a third bigger than the file. Every answer of `upload_asset` gives the
limit as `max_request_bytes` and the largest file a call carries as `max_file_bytes`; a call without a file says them in
its error.

With the platform's default `MCP:MaxRequestBodySize` of 1 MB (1,048,576 bytes), a call carries a file of up to about
765 KB, not the 10 MB `upload_asset` takes at most.

The hook cannot ask the platform for the limit. It takes the environment variable `MCP_MAX_REQUEST_BYTES`, the
`max_request_bytes` of an answer, and without it the platform's default, 1,048,576; it refuses a bigger file before the
call, with the reason. To send bigger pictures, an administrator raises `MCP:MaxRequestBodySize`, and the variable is set
to the same number.

## Install

1. Install Node.js 18 or later.
2. Save `file-hook.mjs` on the computer, for example in `~/.claude/hooks/site-builder-file-hook.mjs`.
3. Add the hook to `~/.claude/settings.json` (every project) or to a project's `.claude/settings.json`, with the absolute
   path of the file, and the name `/mcp` shows for the platform's MCP server in the matcher, here `virto`:

   ```json
   {
     "hooks": {
       "PreToolUse": [
         {
           "matcher": "^mcp__virto__upload_asset$",
           "hooks": [{ "type": "command", "command": "node \"/home/me/.claude/hooks/site-builder-file-hook.mjs\"" }]
         }
       ]
     }
   }
   ```

   The matcher names one server: another MCP server may have a tool named `upload_asset` too, and the hook would send it
   the user's files. The script itself only checks that the tool's name ends in `__upload_asset`.

4. In Claude Code, `/hooks` lists the hook.

The hook's tests are in `src/VirtoCommerce.SiteBuilder.Web/vue/tests/fileHook.test.ts`.
