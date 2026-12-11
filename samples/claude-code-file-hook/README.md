# A Claude Code hook that sends files to upload_asset

`upload_asset` takes a file's bytes, in base64. A model cannot type the bytes of a logo or a font file. With this
`PreToolUse` hook, the model names the file instead, and the hook puts its bytes into the call before the call leaves the
computer:

| The model gives | The hook sends instead |
|---|---|
| `file_path`: the path of a file on the user's computer; `file_name` is optional | `file`: the file's bytes in base64; `file_name`: the file's own name when the call gives none |

The platform reads no file of the user's computer. A relative path starts at the session's working folder; `~` is the
user's home folder.

A file on the web is saved on the computer first, by a download the user approves, for example
`curl -fsSL -o brand/logo.png https://cdn.example.com/logo.png`, and then given as `file_path`. The hook downloads
nothing: a hook runs before Claude Code asks the user, so a download in it would reach an address the agent picked even
when the user then says no.

The hook refuses a call, with a reason the model sees, when the file's name or the `file_name` sent does not end in an
extension `upload_asset` takes (`jpg`, `jpeg`, `png`, `gif`, `webp`, `ico`, `woff2`, `woff`, `ttf`, `otf`: the hook
reads no other file), the file is missing, the path given is a network or device one on Windows (`\\host\share`,
`//host/share`, `\\?\UNC\…`, `\\.\pipe\…`: Windows would connect with the user's sign-in before the user is asked; on
Windows a path through a link or a junction is refused for the same reason, so give the file's own path), the
file is over 10 MB or over the platform's limit ([Request size](#request-size)), or the call names a file and its content
both. The platform checks the file's type itself: an image or a font, by its first bytes.

A call the hook rewrites asks the user first, with the file's path, its type and size, its name and where it goes, for
example `Send /home/me/brand/logo.png (PNG, 84 KB) as logo.png to folder brand of the asset library of store B2B-store,
where it gets a public link?`. The question shows the agent's text without control characters such as line breaks or
direction marks. Deny rules in the settings still apply. Other calls go on unchanged, through the usual permission check.

A dry run (`dryRun: true`) checks the file's bytes too, so the hook still reads and sends the file, and the question ends
`… to folder brand of the asset library of store B2B-store for a check that keeps nothing?`.

Whether the user sees the question depends on the session's permission mode:

| Permission mode | What happens |
|---|---|
| `default`, `acceptEdits`, `auto` | Claude Code asks the question; the file is sent only if the user agrees. |
| `dontAsk`, or a non-interactive run (`claude -p`) with nothing to answer the question | The call is refused; the file is not sent. |
| `bypassPermissions` | The hook refuses the call: that mode skips permission prompts, so it may send the file without asking. |

Without the hook, a call that names `file_path` reaches the server, which refuses it and says to install the hook or send
the bytes themselves. Hooks are a Claude Code feature: an assistant without them sends the bytes in the call.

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
to the same number; `0` turns the check off, as it turns the platform's limit off (`max_request_bytes` is then `null`).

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
