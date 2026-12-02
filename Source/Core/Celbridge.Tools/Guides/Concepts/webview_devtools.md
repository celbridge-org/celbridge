# WebView devtools

The `webview_*` tools give the agent a feedback loop into a running contribution editor WebView, and into the page the HTML editor previews, so the agent can iterate on package code or a page without needing the user to reload and paste back errors.

## Developer Tools must be enabled

Every `webview_*` tool needs Developer Tools, an application setting in the Web section of Settings. Developer Tools is disabled by default. Only the user can enable Developer Tools. A project file cannot change the setting. Safe Mode keeps Developer Tools disabled, whatever the setting says. While Developer Tools is disabled, each `webview_*` tool fails with an error that says why. Read `developerTools` from `app_get_state` before calling a `webview_*` tool. A change to the setting applies to the tools at once.

A package's manifest can set `developer-tools = "block"`, usually because the package's pages get secrets (see `packages_overview`). The `webview_*` tools then fail on that package's pages, whatever the setting says. The error names the package.

## Edit-reload-inspect loop

1. Edit the package's HTML/CSS/JS files with `document_*` or `file_*` tools.
2. `webview_reload(resource)` — reinitialises package code from disk. Destructive: in-page state and Monaco's undo history are wiped. The HTTP cache is cleared by default. Pass `clearCache: false` when no sub-resources have changed. In the HTML editor this reloads only the previewed page, so pass `frame: "top"` to reload the editor itself.
3. `webview_get_console(resource)` — read parse errors and exceptions. The console buffer survives reloads.
4. Inspect the rendered DOM with `webview_get_html`, `webview_query`, `webview_inspect`.
5. Drive interaction with `webview_click`, `webview_fill`, `webview_eval`.
6. Capture a visual with `webview_screenshot`. Observe traffic with `webview_get_network`.

## Confirm the right editor opened the document

`document_get_state` returns an `editorId` per open document. A `.html` page opens in the HTML editor (`celbridge.html`), where the page is the editor's content frame. In the general code editor (`celbridge.code`) there is no page to inspect, only the editor itself. Check `editorId` before any `webview_*` call.

## Frames

Every `webview_*` call acts on one frame, and its result names that frame in a `frame` field. For `webview_eval` and `webview_reload`, the frame is named in a JSON block after the result.

- With no `frame`, a call acts on the page's content frame when the page marks one, and otherwise on the page itself. The HTML editor marks the frame that shows the previewed page, so a call reaches the page rather than the editor around it. The other editors mark no frame.
- `frame: "top"` names the page itself, such as the HTML editor's toolbar and source pane.
- Any other `frame` is a CSS selector for an `iframe` in the page itself. A frame inside another frame cannot be reached. Passing back the `frame` a result named reaches the same frame again.
- To list a page's frames, call `webview_query` with `selector: "iframe"` and `frame: "top"`. The content frame is the one with a `data-cel-content-frame` attribute.
- Selectors and rectangles in a result belong to the frame's own document and viewport.

## Synthetic events have `isTrusted: false`

`webview_click` dispatches a real `MouseEvent` sequence (`mousedown`, `mouseup`, `click`) that bubbles, but handlers gated on `event.isTrusted` will not fire. If a click appears to do nothing, use `webview_eval` to confirm the expected effect ran. The DevTools-only `getEventListeners()` helper is unavailable to `webview_eval` — calling it raises `ReferenceError`.

## `webview_fill` works with most framework input bindings

It assigns the value through the native `HTMLInputElement` / `HTMLTextAreaElement` / `HTMLSelectElement` setter, then dispatches bubbling `input` and `change` events, so React, Lit, Vue, and Svelte all observe the change. Only `<input>`, `<textarea>`, `<select>`, and `contenteditable` are accepted; any other selector fails fast.

## `webview_get_network` defaults to a header- and body-free summary

Each entry includes URL, method, status, timing, and sizes. Set `includeHeaders` or `includeBodies` to widen the payload — bodies dominate context, so opt in only when needed. Response bodies are captured up to ~16KB with truncation markers; binary responses appear as a placeholder. Buffer survives reloads.

## `webview_screenshot` requires the document to be on screen

Only the tab a section is showing is drawn, so a document behind another tab, or in an area that is hidden, cannot produce a frame and the tool fails fast. Being the active document is not required: a document its section is showing captures while the user works elsewhere. Check `selectedDocuments` in `document_get_state`, and bring the tab to the front with `document_activate` if it is not there. If the user switches tabs during the capture, the tool times out within ~5 seconds.

The captured image arrives inline as an MCP image content block alongside JSON metadata. Without `saveTo` the capture is ephemeral. With `saveTo: "screenshots/"` the host writes into that folder with an auto-generated filename; with `saveTo: "docs/output.png"` the host writes to that exact key. The extension must match `format` (`.jpg`/`.jpeg` for `jpeg`, `.png` for `png`). Pass `returnImage: false` together with `saveTo` to skip the inline-token cost; `returnImage: false` with no `saveTo` is a hard error.

After a layout-changing operation (`document_open`, route navigation, async resource arrival) pass `settleMs: 500` (or up to ~1000 for slow editors) on top of the editor's content-ready signal. A small fixed paint backstop is always applied.

Defaults are JPEG quality 70 with the longer edge capped at 768 pixels — roughly 590 image tokens per capture for a 4:3 viewport. Image token cost scales with pixel area. Pass `maxEdge: 1024` (or higher) when fine on-screen text matters; `maxEdge: 0` disables downscaling entirely.

## Reading saved images

To inspect an image already in the project tree, use `file_read_image` (JPEG, PNG, GIF, WebP). For other binaries use `file_read_binary`.

## Readiness contract

Every inspection and eval tool waits up to 5 seconds for the editor's content-ready signal, `celbridge.notifyContentLoaded()`, before dispatching. A document opened in the background may not signal until its tab is shown, so activate it first with `document_activate` or `document_open` with `activate: true`. On a document that is showing, a `content-ready` timeout means the editor never signalled — check the console for an unhandled exception during init.

A call that acts on a frame then waits up to 5 seconds more for the frame to finish loading its page. The HTML editor's preview does not follow saves or changes on disk. It loads the file when the document opens or moves, and when it is reloaded, by the user's Reload button or by `webview_reload`. After writing the page or a file it uses, call `webview_reload` before inspecting it. A call made just after a reload waits for the new page.

## What a page is waiting for

`webview_eval` with `__celPendingRequests()` lists the requests the page has sent the host and not had answered: each one's `method`, how long it has waited, and the `timeoutMs` it carries. A `timeoutMs` of null belongs to a request that waits as long as the user takes, such as one that opened a dialog, so a page sitting on one of those is waiting for the user rather than stuck. Every page that loads the client has it, whatever transport it uses. In the HTML editor, pass `frame: "top"`, because the previewed page does not load the client.

## `webview_query` modes

Pass exactly one of `role` (with optional `name`), `text`, or `selector`. Role queries combine the explicit `role` attribute and the implicit role for the element's tag (`button` -> `button`, `h2` -> `heading`, `nav` -> `navigation`). Returned `selector` strings are stable enough to pass straight to `webview_inspect`.

## Supported targets

Any open document editor — text, markdown, HTML, custom contribution editors. Excluded: `.browser` documents, and editors from a package that opts out. The resource key must match an open tab.

## Available from Python and MCP, not from package JS

The Python proxy runs on behalf of the user (the trust root). The JavaScript proxy runs inside third-party package code, so the host denies any `webview.*` call arriving from a contribution editor. Nothing a package declares lifts that, which is what makes it a boundary: it blocks the cross-document attack where one editor drives another open document.
