# webview_eval

Runs an arbitrary JavaScript expression in the WebView's main world and returns the JSON-encoded value. Useful for reading state that no other `webview_*` tool exposes, confirming side effects after `webview_click`, or invoking a function the editor exports on `window`.

## Developer Tools

`webview_eval` needs Developer Tools, like every `webview_*` tool. Developer Tools is an application setting in the Web section of Settings, and it is disabled by default. While Developer Tools is disabled, the call fails with an error that says why. Tell the user that they can enable Developer Tools in the Web section of Settings. In Safe Mode, Developer Tools stays disabled whatever the setting says. Read `developerTools` from `app_get_state` before calling.

## Parameters

- `resource` — resource key of an open document tab.
- `expression` — a single JavaScript expression. Multi-statement code returns `null`. Wrap multi-statement logic in an IIFE that returns explicitly: `(() => { const x = 1; return x + 1; })()`.

## Returns

The JSON-serialised result of the expression, followed by a JSON block naming the `frame` it ran in. `null` is returned when the expression evaluates to `undefined` or `null`.

## Gotchas

- The DevTools-only `getEventListeners()` helper does not exist in this context. Calling it raises a `ReferenceError`.
- In a frame, the expression runs in the frame's own global scope, where the frame page's Content-Security-Policy applies. A page that forbids evaluation refuses the call with an error. The page itself (`frame: "top"`) is not subject to its policy.
- The expression body may contain sensitive output (cookies, storage values). The host logs only the resource and the expression length at info level. Treat the contents as you would any other arbitrary code execution path.
- Only available from Python and from the MCP transport. The host refuses `webview.*` calls from package code, and nothing a package declares lifts that.
