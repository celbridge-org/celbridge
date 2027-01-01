# Document editor contributions

A package contributes editors; a project instantiates them. A document editor edits files matching its declared file types in the documents panel. The editor runs in a WebView and talks to the host through the shared client at `/assets/celbridge-client/celbridge.js`, addressed root-relative against the page's own loopback origin. Read `packages_overview` first.

## Manifest

`packages/my-editor/package.toml`:

```toml
[package]
name = "my-editor"
title = "My Editor"

[contributes]
editors = ["my-editor.editor.toml"]
```

`packages/my-editor/my-editor.editor.toml`:

```toml
[editor]
id = "my-editor"
type = "document"
entry-point = "index.html"
display-name = "MyEditor_Editor_Name"
description = "MyEditor_Editor_Description"

[[file-types]]
extension = ".myext"
display-name = "MyEditor_FileType_MyExt"

[[templates]]
id = "empty"
display-name = "MyEditor_Template_Empty"
template-file = "templates/empty.myext"
default = true
```

`type` is `"document"` (edits matching files, shown in document tabs) or `"utility"` (a workspace fixture; see `utility_documents`). A document editor requires at least one `[[file-types]]` entry and must not declare a `[utility]` section. `display-name` names the editor for what it is (e.g. `Markdown Editor`) while the package `title` names the product — keep them distinct so the two do not read identically in Project Settings. The optional `description` is a short sentence shown as the editor's tooltip. `display-name` and `description` values are localization keys. Templates are optional. All Celbridge-owned manifest keys are kebab-case.

Each `[[file-types]]` entry names its extension with `extension`, or claims a set from the host's file type catalog with `from-catalog = "languages"` — every extension the catalog assigns a language to. The two keys are mutually exclusive, and `"languages"` is the only supported set; it exists for a general code editor that follows the catalog rather than listing two hundred extensions. The catalog (`file-types.json`, served to editors at `/assets/celbridge-client/file-types.json`) is the host's single source for established file types: the categories an extension is grouped under, the language a code editor highlights it as, and the name the type is known by. A package declares those properties in its manifest only for its own novel extensions.

A `[[file-types]]` entry may also set `icon` (an icon name), `icon-color` (a hex colour such as `#FF8800`), and `icon-scale` (a multiplier such as `1.3` for a glyph its font draws small), which replace the default icon wherever a file of that type is drawn — the resource tree, search results, and the resource picker. Every icon name is `<font>-<name>`, where the prefix selects the icon font: `bs-` is Bootstrap Icons, so `bs-journal-text` is Bootstrap's `journal-text`. The prefix is required — an unprefixed name does not resolve — and it is what keeps names unique as further fonts are bundled. `icon-color` and `icon-scale` each require `icon`; on their own they are a load error, because they would silently do nothing. The host normalises every icon colour into a legible, consistent-prominence band for the active theme, so a declared colour that is very dark or very bright is adjusted for readability rather than shown exactly. An icon naming an unknown font or glyph, or carrying a malformed colour, is dropped with a warning naming the manifest and the offending value, and the file type falls back to the default file icon; it never fails package load. The host catalog accepts the same two keys, and its entry wins for an established type, so a package's icon covers the extensions it introduces rather than repainting standard formats project-wide.

An editor page reads its document's icon from `metadata.icon`, not from the manifest. The tab draws an adjusted color, so a page that used `icon-color` would show a different color from the tab. `metadata.icon.name` is the icon name, like `bs-boxes`. The tab draws the icon in `metadata.icon.lightColor` in the light theme and in `metadata.icon.darkColor` in the dark theme. Both are CSS colors. Key the color on `html[data-theme]`, so the icon follows a theme change. `metadata.icon` is null when the tab shows the default file icon. After a rename that changes the file type, `onRenamed` brings the new icon.

## Activation and configuration

A discovered package is active by default. The editors of a bundled package, or of a package in one of the project's package folders, open matching files. There is no activation list to opt in to. A project only touches the `.celbridge` file to *deviate* from an editor's defaults: a `[[contribution]]` entry sets the editor's config keys, or flips its activation when the manifest marks the contribution `recommended` (add `disabled = true`) or `optional` (add `enabled = true`):

```toml
[[contribution]]
package      = "my-editor"
contribution = "my-editor"
grid-size    = 16              # a config key declared by the editor's [[config]] descriptors
```

To turn a whole package off, list it in `disabled` in the `[celbridge.packages]` table. A contribution is referenced as `package.contribution`. A project cannot declare several copies of one contribution, or override an editor's display name, icon, or description.

Which editor opens a file resolves in order: the per-file sidecar override, the `[celbridge].editor-associations` map (longest matching extension suffix), the first supporting contribution in discovery order, then the built-in editors in their pinned order. The sidecar override records only a deviation from that default: choosing the default in the Open With picker clears it. Celbridge's own file types (the project file `project.celbridge`, `package.toml`, `*.editor.toml`) are reserved: they resolve to their own editor ahead of any contribution claiming the same extension, and neither an association nor a sidecar can point them elsewhere. See `project_structure` for the full `.celbridge` schema.

## Config descriptors (optional)

An editor declares its per-contribution configuration surface as typed `[[config]]` descriptors:

```toml
[[config]]
key          = "grid-size"
type         = "number"
default      = 16
display-name = "MyEditor_Config_GridSize"
description  = "MyEditor_Config_GridSize_Description"
```

`display-name` is required and `description` is optional. Each value is a key in the package's `localization/en.json`, or plain text. The Packages section of Project Settings shows the display name as the setting's title, with the description under it.

Types are `bool`, `string`, `number`, `enum` (with `values`), and `string-list`. Contribution tables set these keys; the host type-checks them against the descriptors and delivers the merged config to the editor on the `celbridge.options` channel (manifest `[options]`, overlaid with descriptor defaults, overlaid with the contribution's keys). Descriptor keys must not collide with the reserved deviation-entry keys (`package`, `contribution`, `disabled`, `enabled`).

## JS handlers

```javascript
import celbridge from '/assets/celbridge-client/celbridge.js';
import { ContentLoadedReason } from '/assets/celbridge-client/api/document-api.js';

const client = celbridge;

await client.initializeDocument({
    onContent: async (content, metadata) => { /* load into editor */ },
    onRequestSave: async () => { /* await client.document.save(serialised) */ },
    onExternalChange: async () => { /* reload, then notifyContentLoaded(ExternalReload) */ },
    onRenamed: (metadata) => { /* take the new name and path */ },
    onRequestState: () => { /* return opaque snapshot string or null */ },
    onRestoreState: (stateJson) => { /* apply snapshot */ }
});

// Writability is per-view host state, not a document handler — subscribe to it separately (see below).
client.viewState.onChanged((viewState) => {
    if (viewState.writable) { applyWritableState(viewState.writable); }
});
```

- **`onContent(content, metadata)`** — initial load. `content` is string or base64; `metadata.resourceKey` is the resource key. Framework calls `notifyContentLoaded()` for you. Do not save here; suppress framework update events (see trap).
- **`onRequestSave({ reason })`** — auto-save, tab close, programmatic flush. `await client.document.save(content)`. May fire while the tab is hidden. `reason` is `SaveRequestReason.AutoSave` or `SaveRequestReason.Close`. Import `SaveRequestReason` and `SaveRequestResult` from `api/document-api.js`.
  - **Saving later.** An editor in the middle of a change, for example a drag, returns `SaveRequestResult.NotReady` to save later. The host asks again about every second until the editor saves. An editor that stays not ready for 30 seconds marks its tab as unable to save.
  - **Closing.** For `SaveRequestReason.Close`, save whatever the editor can, for example by finishing the gesture in progress. On close, the host discards any edits that remain unsaved.
  - **Any other answer.** A handler must either save or return `SaveRequestResult.NotReady`. Any other answer counts as a failed save, and the tab shows that the file could not be saved.
- **`onExternalChange(args)`** — file changed on disk. `client.document.load()`, apply with the spurious-update guard, then `client.document.notifyContentLoaded(ContentLoadedReason.ExternalReload)`. Forward `args.preserveViewState`.
- **`onRenamed(metadata)`** — the document was renamed or moved, and it stays open in the same editor. `metadata` carries the new `resourceKey`, `fileName`, `filePath` and `icon`. Update anything the editor derived from them at `onContent`, for example a URL built with `projectUrl()` or a syntax mode chosen by extension. An editor that uses only its content can leave this out.
- **`onRequestState()` / `onRestoreState(stateJson)`** — opaque string round-trip for scroll, selection, pending view state. Survives external reloads and session restore. Return `null` if nothing to preserve.

## Watching files

`onExternalChange` tells your editor when its own document changes. To follow other files, start a watch. `client.document.watchFiles(options, handler)` calls the handler with each batch of changes to the files and folders in a root that match the watch's filters. The changes include those Celbridge makes and those other programs make.

```javascript
const watchId = await client.document.watchFiles(
    { root: 'project:', include: '*.py,*.js', exclude: 'history/' },
    (changes) => {
        for (const { resource, state } of changes) {
            // state is 'file', 'folder' or 'absent'
        }
    });

// Later
await client.document.unwatchFiles(watchId);
```

`root` is `'project:'`, `'temp:'` or `'utils:'`, and defaults to `'project:'`. `include` and `exclude` take the same patterns as `file_grep`, relative to the root. The `search_filters` guide describes the patterns. Both default to empty, so `watchFiles({}, handler)` follows every file and folder in the project. The call rejects an unknown root, the `logs:` root and a refused pattern, with a message that says what is wrong.

A page can run several watches at once, on one root or on several, and each watch calls its own handler. A watch never changes. To follow other patterns, start the new watch, then end the old one. A change can then reach both watches, and none is missed. Ending a watch twice is not an error.

Start your watches once `client.initialize()` or `client.initializeDocument()` has resolved. `watchFiles` rejects when called earlier. Initializing ends every watch the page started. So a page that reloads starts with none, and starts the watches again. A watch also ends when the document closes or the project closes. A utility runs its watches for as long as the project is open, and keeps them while the utility moves between areas.

### What a change says

Each change is `{ resource, state }`. `resource` is the key with the root's prefix, like `'project:src/main.py'`, so you can pass it straight to `cel.file.read`. `state` says what is at the key when the change reaches you: `'file'`, `'folder'` or `'absent'`. A change does not say whether the item was created, modified or deleted. To know that, compare each change with your own record of the files.

- **The same change can arrive twice.** Celbridge reports each of its own changes when the operation finishes, and the file watcher reports the change again a moment later. Make the handling of a change safe to repeat.
- **Your own writes come back to you.** A watch follows every change in the watch's root, including your page's own writes. An editor that records a history inside the watched root excludes the history's folder in the watch's filter.
- **A folder can stand for everything inside it.** When another program renames or deletes a folder, the change names the folder alone. The change reaches every watch with a filter that can match a path inside the folder. An absent folder means everything inside the folder is gone. A folder that exists may contain new or changed files, so list the folder again with `cel.file.list_contents` or `cel.file.get_tree`, using the watch's filter.
- **A rename arrives as two changes**: the old key as absent and the new key as a file, usually in one batch.

Celbridge sends each batch as soon as it is ready. An editor that wants fewer, larger steps collects the changes for a moment itself. A command that touches thousands of files sends every matching change. Narrow the filter to the files you need.

### Lost changes

Now and then the file watcher loses track of changes, after a very large burst of them for example. Each watch on that root then receives one change that names the root itself, like `'project:'`, with the state `'folder'`. The folder rule above covers it: list the whole root again with the watch's filter, and compare the listing with your record.

## Styling

Link the shared stylesheet to inherit the host's fonts and colors, so a WebView editor reads as part of the native app rather than a foreign web page:

```html
<link rel="stylesheet" href="/assets/celbridge-client/celbridge.css">
```

It defines design tokens as CSS custom properties. Both it and the native app's theme dictionaries are generated from one source (`Source/Core/Celbridge.DesignTokens/DesignTokens.json`), so a token holds the same value on either side. Theme switching is automatic: the client mirrors the host theme onto `html[data-theme]` on every state snapshot, so tokens re-resolve with no editor JS — do not subscribe to `appState.theme` to swap a stylesheet or toggle a class. Build surfaces from the tokens, or key your own rules on `[data-theme="dark"]` for anything a token does not cover.

An editor that styles its own chrome by hand can link `/assets/celbridge-client/celbridge-tokens.css` instead. That sheet has the same tokens and leaves out the bare-element control rules. So the editor gets the host palette, and the generic button and input styling stays off the editor's surface. The editor can still take a shared component whole, because each component is also served alone under `/assets/celbridge-client/ui/`. The CodeEditor is the precedent. The CodeEditor links the tokens sheet, `ui/splitter.css` for the divider between its editor and preview panes, and `ui/toolbar.css` for its toolbar.

Core tokens:

| Token | Purpose |
|---|---|
| `--cel-font-ui` | UI and prose text. A system font stack, matching the host chrome per platform. |
| `--cel-font-mono` | Code and monospace text. The bundled Cascadia Mono, consistent across platforms. |
| `--cel-font-size-small`, `--cel-font-size-base`, `--cel-font-size-heading` | The type scale. Small for panel titles, field labels and supporting prose; base for input, button and body text; heading for a section heading. |
| `--cel-font-weight-regular`, `--cel-font-weight-strong` | Weight, which is what separates a label from prose at the same size. |
| `--cel-content-bg`, `--cel-chrome-bg` | The two background roles. Content is a canvas a document is edited or viewed in; chrome is the surface everything else sits on, including the channels between panels. An editor is a document surface, so its page takes `--cel-content-bg`. |
| `--cel-text-primary`, `--cel-text-secondary` | Primary and muted foreground text. |
| `--cel-divider` | Separator and control-border color, for a hairline within a surface. |
| `--cel-panel-edge` | The outline of a region carved out of the chrome surface. Stronger than a divider, so the carve reads as an object. |
| `--cel-accent` | Accent color (hardcoded per theme; the CSS `AccentColor` keyword renders transparent in WebView2). |
| `--cel-error-text`, `--cel-warning-text` | Semantic status colors. |
| `--cel-radius-control`, `--cel-radius-button`, `--cel-radius-card` | Corner radii for controls, flat icon buttons, and larger cards. The button radius keeps the host's size at every zoom level, and the control radius grows with the page. Use the control radius on an element that grows with the page. |
| `--cel-toolbar-padding`, `--cel-toolbar-gap`, `--cel-toolbar-group-gap`, `--cel-toolbar-separator-height` | A toolbar strip, matching the host's own. The `.cel-toolbar` component lays out a strip from these tokens. The padding is the strip's inset. The gap separates groups of buttons, and the group gap separates the buttons in one group. The separator height sizes a separator between two groups. |
| `--cel-page-zoom` | The scale the web engine applies on top of the host's own. On macOS it is the system's Text Size times the document zoom level. On Windows it is the accessibility text size. See below. |

Most editors can ignore `--cel-page-zoom`. The web engine folds an enlargement into the scale it renders at. On macOS the enlargement is the system's Text Size times the document zoom level. The View menu sets the level. On Windows it is the accessibility text size. A CSS pixel in a WebView is then larger than a device-independent pixel in the native chrome. A box declared at 40px lands taller than the 40px XAML panel header beside the box. Text grows with the enlargement, and so does any box sized by its content. Only a fixed pixel dimension diverges. Where one has to line up with the native chrome, divide it: `height: calc(40px / var(--cel-page-zoom, 1))`. The tokens that mirror a native dimension already do this. A toolbar strip built from `--cel-icon-button-size` and the toolbar tokens keeps the native height, while the text inside grows. When a box with a divided height contains text, set that height as the box's `min-height`. The box then grows when its text needs more room. A plain `40px` elsewhere is fine and stays consistent with everything else on the page. A page zoomed from the View menu on a Mac looks the same as the page on Windows at the same text size. An editor that caches text measurements measures again when `client.view.pageZoom` changes, as the section on sizing content off your own box describes.

The stylesheet also imports the Cascadia Mono face and applies the UI font, base text color, and content background to `body`. It gives common form controls — `<button>`, `<select>`, `<textarea>`, text `<input>`, checkboxes/radios, and range sliders — an approximate native Fluent look with no markup beyond the plain element. Add `class="cel-accent"` to a button for the filled accent (primary) variant. The stylesheet draws each checkbox and radio button itself, so the control looks like Celbridge's own checkbox or radio button in every state, on every platform. The element stays a plain checkbox or radio button, so the browser still handles the control's events, value and keyboard input. In forced colors mode, for example Windows high contrast, the browser draws both controls in the system's colors. A range slider keeps the browser's drawing, in the accent color. Text-level elements are themed too: `<a>` links take the accent color, `<code>`/`<pre>`/`<kbd>` use the mono font, and placeholders, `::selection`, and `<hr>` follow the theme. These are bare-element rules with the lowest specificity, so an editor overrides any of them by id or class. Larger components (tables, dialogs, cards) are intentionally not pre-styled — build them from the tokens. Icons are opt-in: link `/assets/bootstrap-icons/bootstrap-icons.css` and use the `bi` classes (the same icon font the native chrome uses).

Shared components sit above the bare-element rules. Each component mirrors a native control, so a WebView surface reads as a peer of the XAML panels beside the surface. The components are:

- `.cel-icon-button`, a flat icon button, covered under toolbars below.
- `.cel-toolbar`, a strip of commands and tools, covered below.
- `.cel-expander`, a collapsible card.
- `.cel-splitter`, a draggable divider, driven by `attachSplitter()` from `ui/splitter.js`.
- `.cel-info-bar`, a message with an icon that shows how severe the message is, covered below.
- `.field`, a setting with a title, a description and a control, covered below.
- `.cel-setting-checkbox`, an on/off setting, covered below.
- `.cel-radio-group`, a setting that takes one of a few options, covered below.
- The section switcher, covered below.

`celbridge.css` links all of them. Each component is also served alone as `ui/<component>.css`. That sheet imports whatever the component is built on, so one link is enough. A component's sheet cannot carry the native look of a form control inside the component, because that look comes from the bare-element rules. The Utility Demo Editor is the reference for the settings pieces. Its Notes section shows fields, setting checkboxes and a radio group, some with a description and some with only a title. The section also shows a message about a value. A project enables the editor in the Packages section of Project Settings. The console editor's settings surface is the reference for the rest. The surface is a real settings panel with real settings in it, built from these components and nothing else.

### Info bars

To show the user a message about the editor, use `.cel-info-bar`. The info bar mirrors the native `InfoBar`. The two take their colors from the same tokens, so an editor's info bar matches the native ones in the rest of Celbridge.

```html
<div class="cel-info-bar" data-severity="warning">
  <span class="cel-info-bar-title">Title</span>
  <span class="cel-info-bar-message">What happened, and what the user can do about it.</span>
  <button class="cel-info-bar-action" type="button">Action</button>
  <button class="cel-icon-button cel-info-bar-close" type="button" title="Close" aria-label="Close">
    <i class="bi bi-x-lg"></i>
  </button>
</div>
```

`data-severity` is `informational`, `success`, `warning` or `error`. A bar without `data-severity` is informational. Use `error` for something that failed, `warning` for something the editor had to ignore or cannot do, and `success` for an operation that finished. The bar draws the severity's icon itself. Only the message is required. The title, the message and the action share a row while they fit, and wrap onto more rows when they do not. The `hidden` attribute hides the bar. The editor wires the action and the close. The close's glyph needs the icon font linked.

### The settings surface

A panel whose content divides into sections uses `.cel-section-switcher`, mirroring the native `SettingsSectionSwitcher`: a nav of named section rows beside the selected section, which is carved out of the surface behind it and headed by its name and description. This is the standard across utility panels and document inspectors — do not build a section hierarchy out of stacked collapsible cards, which hides the panel's shape and makes a deep panel a scroll hunt.

```html
<div class="cel-section-switcher">
  <div class="cel-section-nav" role="tablist">
    <button class="cel-section-nav-item" type="button" role="tab" data-section="session"
            aria-selected="true" title="Session" aria-label="Session">
      <span class="cel-section-nav-icon"><i class="bi bi-terminal"></i></span>
      <span class="cel-section-nav-label">Session</span>
    </button>
    <!-- ... one row per section ... -->
  </div>
  <div class="cel-section-area">
    <!-- ... an optional close, ahead of the headers ... -->
    <button class="cel-icon-button cel-section-close" type="button" title="Close" aria-label="Close">
      <i class="bi bi-x-lg"></i>
    </button>
    <div class="cel-section-header" data-section="session"><h1>Session</h1><p>What this section covers.</p></div>
    <!-- ... one header per section, all but the selected one hidden ... -->
    <div class="cel-section-notice" hidden></div>
    <div class="cel-section-content">
      <section data-section="session"><!-- ... --></section>
      <!-- ... one section per row ... -->
    </div>
  </div>
  <div class="cel-section-footer"><!-- an action belonging to the whole surface --></div>
</div>
```

Drive it with `attachSectionSwitcher()` from `ui/section-switcher.js`, which owns the selection, which header and section are showing, `aria-selected`, the roving tabindex, the arrow keys, each section's scroll position, and which layout the surface is in:

```javascript
import { attachSectionSwitcher } from '/assets/celbridge-client/ui/section-switcher.js';

const switcher = attachSectionSwitcher(document.getElementById('switcher'));

switcher.select('environment');   // e.g. when restoring view state
switcher.selected();              // persist this in onRequestState(), with switcher.scrollTop()
switcher.setNotice(message);      // show the notice as a warning info bar. An empty message hides the notice.
switcher.setNotice(message, { label, onClick });   // the notice with a button
switcher.setReadOnly(true);       // disable every control inside the sections
```

The surface around the switcher supplies its height and its margin: `--cel-settings-inset`, which the native consumers take as `SettingsSurfaceMargin`.

**Two layouts.** The switcher picks one from its own width and writes it to `data-layout` on the root. `inline` is the native layout: a labelled nav column beside the carved section. `stacked` puts the nav above the content as an icon strip, over a section that drops its border, and pins the footer below the content instead. The markup is the same in both — a row carries a glyph and a label, and `stacked` drops the label to the tooltip the row needs either way — so a panel written once survives being docked into a document tab and undocked back into a 300px utility panel. Write `data-layout="inline"` or `data-layout="stacked"` on the root to hold one of them.

**The slots.** `.cel-section-notice` is pinned below the header and above the scrolling content. What the notice says stays visible from whichever section is showing. The switcher makes the notice a warning info bar. A surface can use the slot without the switcher. That surface marks the notice up as an info bar itself, and writes the message into a `.cel-info-bar-message` span. A notice reports a problem with the whole surface, for example a parse error in the file, or a setting the editor has to ignore. A notice can offer one button, for the action that resolves the problem. Pass `{ label, onClick }` as the second argument to `setNotice()`, and the button shows after the message. A later call without the argument hides the button. `.cel-section-footer` carries an action that belongs to the whole surface. The notice's button and the footer both sit outside the sections, and `setReadOnly()` leaves both enabled. These actions act on the surface, and leave the file alone. So the console's Reopen Console stays available on a read-only document.

Add a `<span class="cel-section-nav-pip">` inside a row's `.cel-section-nav-icon` to flag that its section needs attention. Give a section its own row, header and section element, all carrying the same `data-section` id; a panel whose section set is not known ahead of time generates all three before attaching. The rows are named sections rather than icon tabs, so name them the way a settings category is named.

### Settings form fields

A setting is a `.field`. The setting's title comes first, and the description sits directly under the title. The control comes after the description. A message about the value sits under the control.

```html
<label class="field">
  <span class="field-label">Working Directory</span>
  <span class="field-description">Relative to the project root. Blank uses the root.</span>
  <input type="text">
  <span class="field-hint">The folder does not exist yet.</span>
</label>
```

The title carries the strong weight and the description the secondary colour, so a form scans by its titles. An empty `.field-description` is hidden. Use `.field-warning` under the control for a setting the panel will not be able to honour. The native settings pages lay out each setting the same way.

### Setting checkboxes

An on/off setting is a `.cel-setting-checkbox`, which matches the native settings checkbox. The setting's title is the checkbox's label, and the description sits under the title. The whole label toggles the checkbox. An empty description is hidden, and a disabled checkbox dims its text.

```html
<label class="cel-setting-checkbox">
  <input type="checkbox">
  <span class="cel-setting-checkbox-text">
    <span class="cel-setting-checkbox-title">Compact Prompt</span>
    <span class="cel-setting-checkbox-description">Shortens the prompt to the current folder's name.</span>
  </span>
</label>
```

A setting that disables an item in a card goes at the top of the card's body, never in the card's header.

### Radio groups

A setting that takes one of a few options is a `.cel-radio-group`. The group is a field, and the field's control is a list of radio buttons. The legend is the setting's title, so a screen reader reads the title with each option. The description is optional, as in any field. The whole label of an option selects the option.

```html
<fieldset class="field cel-radio-group">
  <legend class="field-label">Text Size</legend>
  <label class="cel-radio-option">
    <input type="radio" name="text-size" value="small">
    <span class="cel-radio-option-text">Small</span>
  </label>
  <label class="cel-radio-option">
    <input type="radio" name="text-size" value="medium" checked>
    <span class="cel-radio-option-text">Medium</span>
  </label>
</fieldset>
```

Give each group's radio buttons their own `name`. Set `disabled` on the fieldset to disable every option. A disabled group dims the group's title, description and options.

### Field help

Four things can explain a setting, and each has its own job:

- **Title** (`.field-label`) — what the setting is.
- **Description** (`.field-description`) — what the setting does, or what to enter: syntax, a format constraint, or an example the user has to reproduce. A description that restates the title or the placeholder is the common failure. Delete it.
- **Placeholder** — the shape of the value: "Comma-separated file extensions", "Shown as the button tooltip".
- **Hint** (`.field-hint`) — a message about the current value, for example a count of the value's items.

A setting with a title that says enough gets no description. That is why the console's shortcut Label and Command carry none while its Icon does: `bs-play-fill` is a naming scheme nobody guesses. A tooltip says only what the title and the description leave out, for example the setting's default.

### Toolbars

A toolbar is a strip of commands and tools. `.cel-toolbar` lays out the strip from the toolbar tokens, so the strip keeps the host's size at every zoom level. Put the buttons in groups:

```html
<div class="cel-toolbar" role="toolbar" aria-label="Formatting">
  <div class="cel-toolbar-group">
    <button class="cel-icon-button" type="button" title="Bold" aria-label="Bold"><i class="bi bi-type-bold"></i></button>
    <button class="cel-icon-button" type="button" title="Italic" aria-label="Italic" aria-pressed="true">
      <i class="bi bi-type-italic"></i>
    </button>
  </div>
  <div class="cel-toolbar-separator"></div>
  <div class="cel-toolbar-group">...</div>
  <div class="cel-toolbar-spacer"></div>
  <div class="cel-toolbar-group">...</div>
</div>
```

- Give each toolbar the `toolbar` role and a label. The Tab key reaches each button in turn.
- A separator between two groups is optional. The gap alone separates the groups.
- A spacer takes the free space in its row, so the groups after the spacer in that row sit at the row's end.
- When the strip is too narrow, the groups wrap whole onto more rows. Each row keeps the host's height. A group wider than the strip clips at the strip's end. The strip never scrolls.
- A label or a select box in a toolbar has text, and the text grows with the page. The row then grows to fit.
- The `hidden` attribute hides the strip, a group, a separator, a spacer or an icon button. A group with every part hidden is hidden too, so each row of a wrapped strip shows something.

The component lays out what is inside the strip. The editor decides where the strip sits, and gives the strip a fill and edges. A strip across the top of a document matches the host's own toolbars with two rules:

```css
#toolbar {
  background: var(--cel-chrome-bg);
  border-bottom: 1px solid var(--cel-divider);
}
```

Add `aria-orientation="vertical"` for a column of tools. The groups stack, and each separator runs across the strip. A vertical strip never wraps, and a strip that is too short clips the last buttons. A column of tools over a view can take the content's color, with hairlines on the sides that face the view.

```html
<div class="cel-toolbar" role="toolbar" aria-orientation="vertical" aria-label="Tools">...</div>
```

`.cel-icon-button` is the host's flat icon button, in a toolbar or out of one. It shows the native button's hover, press, focus and disabled states. A toggle sets `aria-pressed`, and takes the accent fill while `aria-pressed` is `"true"`. The accent stays under hover and press. A command leaves `aria-pressed` out, so a screen reader can tell a command from a toggle.

The rail and the toolbar are two components. A rail's buttons choose the surface the editor shows, and the rail spans the editor's full height. A toolbar contains commands and tools, and takes the size of its content.

The component is optional. An editor can build its own toolbar from the toolbar tokens and `.cel-icon-button`, and still match the host's.

### Inspector rail

An editor that needs a side panel puts it behind `.cel-rail`, a vertical icon rail down the left edge of its content, mirroring the workspace utility rail in position as well as appearance. The settings button sits at the top, the editor's own action buttons below it, separated by a `.cel-rail-separator`; the settings button uses `bi-sliders`, the same glyph as the workspace Project Settings button, and opens the panel. Put the rail ahead of the content in the markup: an editor whose panel has section navigation of its own has two levels of it on screen at once, and leading with the rail is what makes them read in one direction and reach focus in that order.

```html
<div class="cel-rail">
  <button class="cel-rail-button" type="button" title="Settings">
    <i class="bi bi-sliders"></i><span class="cel-rail-pip"></span>
  </button>
  <div class="cel-rail-separator"></div>
  <button class="cel-rail-button" type="button" title="Run tests"><i class="bi bi-play-fill"></i></button>
</div>
```

Settings goes above the action buttons, inverting the workspace rail's ordering, because an editor's action buttons are usually configured from the panel that settings button opens — below them, its position would shift every time the user adds or removes one. Above them it is fixed, and a growing action group overflows downward into empty space instead. The separator is what carries the family resemblance to the workspace rail, not the ordering.

Rail buttons are icon-only with a tooltip, so a button whose action has no natural glyph still needs a fallback icon rather than a text label. Add `selected` to the button whose surface is showing, where that surface leaves the rail on screen; the accent fills that button for as long as it is open. This deliberately differs from the workspace utility rail, whose selected button drops to a neutral fill while its panel is unfocused — with several rails and panels on screen at once, "this panel is open" is the more useful signal, and an editor's own content usually holds focus anyway. Which edge the rail sits on is decided by where the markup puts it, not by a class; add `.cel-rail-right` to move its hairline to the other side for a rail on the right.

The console editor is the reference: its shortcut buttons render into the rail below the settings toggle, and the toggle opens a `.cel-section-switcher` surface that fills the editor.

A panel that fills the editor takes the rail off screen with it, so it has to carry its own way back: leaving belongs to the whole surface, and the chrome carrying the toggle in can be hidden. Put it in the section area ahead of the headers, as a `.cel-icon-button cel-section-close` — one for the surface rather than one per section header. The shared stylesheet pins it to the section area's top corner and reserves its width in the headers, so it lands in the same place in both of the switcher's layouts and reads as a panel close rather than another action. Wire both its click and Escape, since only the editor knows what leaving the panel means. The footer slot is the alternative, but only where the footer is otherwise free: an editor whose footer already carries an action puts a second full-width button in competition with it. The rail is then not a second navigation competing with the panel's section nav, and the panel measures the width the rail was holding. Everything the rail was signalling has to be on the surface instead, and the notice slot is one slot: the console fills it with a parse failure, falls back to a dead session's message when there is no parse failure to show, and accents its footer button for a config needing a reopen -- all three in place of the attention pip the hidden rail carried. A rail that stays on screen over a panel keeps its actions live, and a rail action then switches away from the panel — pressing a shortcut would close the settings and type into the terminal, because the action belongs to the content the settings configure.

A rail in a column costs its width at every width the document is given, which at `--cel-document-min-width` is most of what a narrow editor has. Below `--cel-rail-stack-threshold` the console lays its rail across the top of its content instead — the arrangement the section switcher moves its own nav into at its own threshold, and for the same reason: a document narrow enough to stack is a tall one, so a strip spends height the editor has to spare rather than columns it has run out of. Turning the rail's own `flex-direction` is the whole of the change, because the markup already leads with the settings button. It anchors the strip's left corner exactly as it anchors the column's top, the action group grows away from it either way, and the group's own buttons keep the order they are declared in.

Neither arrangement overlaps the content, which is worth holding to. A rail floating over an editor's content reads well until that content cannot be moved out from under it: the console's terminal scrolls, but a full-screen program on its alternate buffer has no scrollback, so whatever it draws in the corner the rail wants stays covered for as long as it runs. The editor resolves the arrangement from its own width with a `ResizeObserver` and writes it to an attribute its stylesheet keys on. `.cel-rail` itself is a column, so the horizontal arrangement is the editor's own treatment until a second one wants it.

### Editing a list of entries

A setting that is a list of records — the console's script runners, triggers and shortcuts — is edited as one `.cel-expander` card per entry, matching how the native Packages and Pages panels render their lists. The card header carries just the entry's name; its fields are one expand away, so the header stays scannable. Add belongs on the list, below it. Delete belongs in the card header but only shows while that card is open, which keeps a collapsed list free of destructive controls and means an entry cannot be deleted without its contents having been on screen first — worth having while there is no undo behind it. A newly added card opens on add, so deleting one added by mistake still costs a single click. Any other action in the header stays reachable whatever state the card is in — the rule is about destruction rather than expansion, so a button that opens what the entry names needs no expand of its own.

Lists reorder by dragging a `.cel-card-grip` handle in the header, with Alt+Up / Alt+Down on the focused header as the keyboard equivalent. A list of one entry carries no grip, since there is nothing to reorder it against. This is on by default, and worth leaving on even where the order looks cosmetic: a card list is a list the user curates, its file order is what gets persisted, and one list that reorders next to another that does not reads as a bug. Order is also load-bearing more often than it first appears — the console resolves a file's runner by taking the first one whose extensions match. Do not use move-up / move-down buttons: chevrons read as a second expander control, and clicking one while a card is expanded jumps the layout out from under the user. A drag runs only against a collapsed list. Pressing the handle while any card is open therefore collapses the list and starts no drag; the user presses again to actually drag, and the cards stay collapsed afterwards. The extra press buys an exact grab: collapsing as part of the grab would shorten everything above the grabbed row and slide it out from under the pointer, by as much as a few hundred pixels, and no amount of scroll compensation reliably gets it back — the panel is often already at the top of its scroll range. Splitting the two makes the collapse a visible, understandable step rather than a mysterious offset.

The list then reorders live under the pointer, and Escape (or the browser cancelling the pointer) restores the order it started in. The card the pointer is holding and the card the keyboard is on both take an accent ring, drawn over the card at its own corner radius rather than recolouring its border, so marking a card leaves its edge reading the same weight and the reorder keys always have a visible subject.

Collapsing is what makes the live reorder tractable: uniform rows give the list a single row pitch, so the target slot can come from how far the pointer has travelled in whole pitches rather than from hit-testing the rows themselves. That one-way dependency is the important part — a reorder driven by the rows' live positions feeds its own output back into its next input, and the list oscillates as the row you just moved lands back under the cursor. Report the change once on release, not per slot, or every pixel of drag marks the document dirty and re-renders whatever the order drives.

Displaced rows slide to their new positions with a FLIP transition (measure, reorder, invert with a transform, let the transition carry it away), gated on `prefers-reduced-motion`. The before-positions are measured live, so a row interrupted mid-slide continues from where it visually is. The dragged row is excluded from both the slide and its transition, and instead carries a transform of the pointer delta minus the pitches its slot has already absorbed — so it stays under the pointer while the rows snap around it, and is stacked above them since it spends most of a drag straddling two. Because the slot rounds to the nearest pitch, that leftover never exceeds half a row, which is all the card has to travel when it settles on release.

All of this is decoration layered on a gesture that never reads the rows, so no transform in flight can influence where the next slot lands.

`ui/card-list.js` in the shared client implements this as `createCardList()`, and `ui/card-list.css` styles it. The list element takes `.cel-card-list`; the card template supplies `.cel-card-grip`, `.cel-card-icon`, `.cel-card-title`, `.cel-card-actions` and `.cel-card-delete`, of which the grip and the delete button are the two the module drives.

```javascript
import { createCardList } from '/assets/celbridge-client/ui/card-list.js';

const list = createCardList({
    listElement, emptyElement, addButton, template,
    blankItem: () => ({ label: '', command: '' }),
    focusSelector: '.entry-label',
    reorderable: false,             // opt out of the grip handle and Alt+Up / Alt+Down
    fillCard(card, item) { },       // entry -> inputs
    readCard(card) { },             // inputs -> entry, or null to drop the card
    updateHeader(card) { },         // refresh the collapsed summary
    localize, onChanged, isWritable,
});
```

Prefer this over a delimited text field (`a | b | c` per line) for anything Celbridge-specific: it removes a syntax the user has to learn and a parser you have to maintain. The exception is a setting whose data has a canonical text form elsewhere — command-line arguments, `requirements.txt` entries, `KEY=value` environment pairs — where a plain textarea is the better control, because it lets the user paste from the file the data already lives in.

## Showing a code editor

Celbridge's code editor uses Monaco, and packages can use the same copy. `ui/monaco.js` loads Monaco and connects an editor to the host, so a package needs no copy.

```javascript
import { loadMonaco, attachMonacoEditor } from '/assets/celbridge-client/ui/monaco.js';

const monaco = await loadMonaco();
const editor = monaco.editor.create(container, {
    language: 'javascript',
    automaticLayout: true,
    fixedOverflowWidgets: true
});
const attached = attachMonacoEditor(editor);
```

`loadMonaco()` loads Monaco and its stylesheet, and returns Monaco's API. The page then follows Celbridge's light and dark setting, and opens web and mail links through the host. Monaco measures its fonts again when the page zoom changes.

`attachMonacoEditor(editor, options)` handles the messages in **Edit verbs** below for an editor. The menus, the shortcuts and the editor's context menu then all work. A page that shows only Monaco editors can skip the **Edit verbs** section.

| Option or result | Purpose |
|---|---|
| `isActive()` | Return false while the edit verbs belong to another part of your page, or while the editor is hidden. Answer from your page's own state. An open menu takes the focus from the editor, so `hasTextFocus()` gives the wrong answer. The default is always true. |
| `beginFind()` | Open your page's own find for the Find menu item, and return true. Return false to open the editor's find. |
| `attached.refresh()` | Call this when the answer from `isActive` changes. |
| `attached.insertText(text)` | Replaces each selection with the text, for a toolbar button that inserts a snippet. |

- **Monaco's version can change with any Celbridge release.** Monaco's API can change too. Test your package with each new release, and use only documented Monaco API.
- **Load Monaco only through `loadMonaco()`.** The files behind it are not part of the contract.
- **Attach every editor the user can type in.** The verbs go to the active editor that last had the text focus. In an editor that isn't attached, Cut and Paste in the context menu act on an attached editor. Disposing of an editor detaches it.
- **Your page can offer verbs for its other parts.** While `isActive` returns false for every attached editor, the module reports nothing. Your page then calls `notifyEditAvailability` with the verbs it can perform, for example `canUndo`. Add an `input/performEdit` handler that performs those verbs. The handler also receives the verbs meant for a Monaco editor, so ignore a verb that arrives while a Monaco editor is active. Leave out the clipboard flags, because the module answers the clipboard messages. When an editor becomes active again, call `attached.refresh()`.
- **Monaco's module loader defines `require` and `define` on the page.** Some scripts check for these names and register with the loader. They then define no global. Load such a script before you call `loadMonaco()`.
- **Your page still does the rest.** Set the `readOnly` option from `cel.viewState`, and handle `input/grantFocus` to take the keyboard on first open. Load and save the text with `initializeDocument`.
- **Suggestions come from Monaco's own workers.** Configure JavaScript and TypeScript through `monaco.typescript`, for example with `javascriptDefaults.addExtraLib`. The language servers of the code editor don't reach a package's page.

## Asking for a file or a folder

`client.dialog.pickResource(options)` opens the host's resource picker, which browses the project one folder at a time. The picker asks the user for a file to open, a place to save a new file, or a folder. The call returns the chosen resource key, or null when the user cancels.

```javascript
const resource = await client.dialog.pickSaveLocation('project:exports/hero-export.png', ['.png']);
if (resource) {
    await cel.file.writeBinary(resource, base64Png);
}
```

`pickSaveLocation(defaultResource, extensions)` and `pickFolder(defaultResource)` call `pickResource` with the mode set to `'save'` and `'folder'`. `pickResource` also takes a `title`, which must already be localized. In open mode, `preview: true` shows a preview of the selected image.

- **The picker writes nothing.** Save mode returns a key, and your page writes the file. The key is safe to write: the folder exists, the name is valid, the extension is allowed and the file is not read-only. If the file exists, the user has agreed to replace it.
- **The default resource sets where the picker starts.** In save mode, it is a folder and a suggested name. In open mode, it is a file to select. In folder mode, it is a folder to open. Without one, the picker starts in your document's folder. A document outside the project starts the picker in the project folder. The picker ignores a default resource that is malformed, outside the project, or in a folder that does not exist.
- **The extensions limit what the user can choose.** In save mode with one extension, the picker adds the extension to a name typed without it. With several, the name must end in one of them.
- **Keys go in and out, never paths.** The project folder's key is `project:`. The older `pickFile` and `pickImage` return a path relative to your document.

## Telling the user something

`client.dialog.showNotification(severity, message)` adds a notification to the notification centre — the list behind the badge beside the Project Switcher, where the host also records a project load that found issues and a failed batch operation. The badge lights with a count and flashes, and the user opens the list from it.

```javascript
await client.dialog.showNotification('warning', t('MyEditor_ConvertedWithWarnings', failed.length));
```

`severity` is `'info'`, `'warning'` or `'error'`. Anything else is rejected rather than downgraded, so a typo surfaces as an error instead of quietly showing your failure as information. `message` is one line you have already localized; only its first line is shown.

A third argument gives the notification a button that opens a document:

```javascript
await client.dialog.showNotification('error', t('MyEditor_ConfigSyntaxError'), {
    resource: 'project:config.json',
    label: t('MyEditor_OpenConfig'),
    line: 42
});
```

`resource` is any document, not only a report — `line` and `column` are one-based and land the reader on a spot in it, so a single problem with a known position does not need a report written just to be navigable. `label` is your own localized text. Omit it and the button uses the host's wording for opening a report. Omit the whole argument and the notification carries no button.

**It resolves when the host has taken the notification, not when the user has seen it.** Nothing interrupts the user: the badge waits to be noticed, and the notification stays in the list until the user dismisses it or the project unloads. A later notification never replaces an earlier one, but one identical to the notification before it is counted on that entry, and the list keeps only the most recent fifty. Treat the call as best effort and never as an acknowledgement.

This sits under `dialog` alongside `showAlert`, but it is the opposite kind of call: `showAlert` blocks until the user answers, `showNotification` tells them and returns. Reach for `showAlert` only when the user genuinely cannot continue without responding.

Use it for an outcome the user should know about but did not ask a question about — a conversion that finished with failures, a long operation that completed. **One operation raises one notification**, whatever it found: a loop that notifies per item fills the user's list with lines they have to dismiss one by one. When there is per-item detail worth reading, say it once here and write the detail as a report.

### Showing a status pip

A notification tells the user that something happened. A status pip shows a state that lasts, so the user sees it even while your editor is out of sight. `client.document.setPip(kind, label)` draws a small colored pip on your editor's tab, or on a utility's rail button. `client.document.clearPip()` removes the pip.

```javascript
await client.document.setPip('neutral', t('MyEditor_Status_Syncing'), { pulse: true });

// Later, when the sync finishes
await client.document.clearPip();
```

`kind` is `'neutral'`, `'success'`, `'notice'` or `'alert'`, and picks the pip's color. Use `'alert'` for a state the user must keep in mind, like a recording, and `'notice'` for something they should look at. Any other kind is rejected. `label` is one line you have already localized, and the host adds it to the tooltip of the tab or button. Only its first line is shown, and an empty label is rejected.

`{ pulse: true }` makes the pip pulse, for a state that is under way, like the sync above. A pulsing pip fades out and back in every few seconds, at the same moments as every other pulsing pip. Leave the option out for a steady pip.

An editor has one pip at a time, and a new pip replaces the one before it. The pip lasts until you clear it, your page starts again or the document closes. A page that reloads starts with no pip, so set it again from your own state once the page has loaded. The host never saves a pip.

## Reporting per-item detail

`client.document.writeReport(report)` writes a `.report` document into the project and returns the resource key it opens by. Hand that key to `dialog.notify` as its action resource and the notification gains a button that opens it.

```javascript
const resource = await client.document.writeReport({
    id: 'acme-tiles-convert',
    title: 'Convert Tilesets',
    severity: 'warning',
    summary: '9 of 40 tilesets could not be converted.',
    sections: [{
        title: 'Tilesets',
        kind: 'findings',
        severity: 'warning',
        items: failed.map(entry => ({
            severity: 'warning',
            message: 'Could not be converted.',
            resource: entry.resource,
            detail: entry.reason,
            actions: [{ kind: 'openResource', label: 'Open', resource: entry.resource }]
        }))
    }]
});

await client.dialog.showNotification('warning', '9 of 40 tilesets could not be converted', { resource });
```

**Write one when there is per-item detail worth reading beyond the notification line** — more than one item, or one item whose reason will not fit a line. A single failure fully described by its notification does not need a report, and a reports folder churning with one-row documents devalues the ones that matter.

### The id names the kind, not the run

The current report of an id sits at `{id}.report` and writing a new one moves the previous into `history/`, where it is kept for a week. So `id` is stable across runs — `acme-tiles-convert`, not `convert-2026-08-18`. That keeps re-running from opening a new tab each time, and lets the reader compare against the last few.

It must be lowercase letters, digits, hyphens and dots. **Nothing stops you colliding with another package or with the host, so qualify it with your package name.** The host's own ids are `project-load`, `copy-resources`, `move-resources`, `delete-resources`; taking one of those replaces a report that the host's own notifications open.

Set `generatedAt` yourself (an ISO 8601 UTC stamp) if one operation writes its report more than once as it progresses — the same stamp means one report being revised rather than several superseding each other. Omit it and the host stamps the write.

### Sections and items

A section declares its `kind`. `facts` sections are labelled readings — `message` is the label and `value` the reading — and their items carry no code. `findings` sections are things needing attention, and the editor groups their items by message into a table whose columns come from what the rows actually carry.

`detail` is **per-occurrence only**: the parse error, the rejected value, the reason this item failed. Anything true of every item belongs in the `message`, which is stated once as the group heading. A constant `detail` repeated on every row is the common mistake — it says nothing the message did not, and becomes the same paragraph printed a hundred times.

`openResource` is the only action kind, and a report can be shared or committed, so there is deliberately no way to name a URL or a command to run. Give an item an action naming its own `resource` and the editor turns the resource itself into the link; add `location: { line, column }` when the finding has a position.

Report text is resolved by you and written into the file, exactly as notification text is. A report is a JSON file that can be read outside Celbridge, so it holds words rather than localization keys.

## Edit verbs (optional)

A Monaco editor gets all of this from `attachMonacoEditor()`, as **Showing a code editor** describes. The menus and the macOS Command shortcuts route the standard verbs to the focused editor, acting on what it last reported with `client.input.notifyEditAvailability`. Report again whenever the selection or the focused element changes. Omitted flags are false, and an editor that reports nothing leaves every verb to the platform.

| Flag | Effect |
|---|---|
| `canSelectAll`, `canUndo`, `canRedo` | The host sends the verb to `input/performEdit` as `{ command }`. |
| `canCopy`, `canCut`, `canPaste` | The host performs the verb itself, through `editor/getSelectedText` and `editor/insertText`. Report these only with `hostMediatedClipboard`. |
| `hostMediatedClipboard` | A clipboard verb reported false is unavailable rather than left to the platform. |
| `canIndent` | Tab and Shift+Tab arrive at `input/performEdit` as `indent` and `outdent`. |
| `canHandleTab` | Tab arrives as `input/tabKey` with `{ shift }`. With neither Tab flag, Tab moves natively between the page's own fields. |
| `canFind` | The host's Find menu item sends `input/beginFind`. Without it the host offers no find for the document. |

```javascript
function reportEditAvailability() {
    client.input.notifyEditAvailability({
        canCopy: hasSelection, canCut: hasSelection && writable, canPaste: writable,
        canSelectAll: true, canUndo: writable, canRedo: writable,
        hostMediatedClipboard: true
    });
}

// Run the editor's own command, never a reimplementation. The result must match the keystroke.
client.onNotification('input/performEdit', (params) => runEditorCommand(params?.command));

// The host fetches the selection as plain text for copy and cut, and pushes text in for paste.
// Empty text is a cut's clear step, so delete what the last getSelectedText returned.
client.onRequest('editor/getSelectedText', () => getSelectedText());
client.onNotification('editor/insertText', (params) => insertText(params?.text ?? ''));
```

- **Rich text keeps the platform clipboard.** The host's clipboard is plain text, so an editor whose copy carries formatting reports none of the clipboard flags and leaves those verbs to the platform. Notes does this.
- **An editor's own menu goes through the host.** A context menu or toolbar calls `client.input.requestEdit(verb)` for a verb it cannot run itself, typically a clipboard verb, because the WebView cannot reach the clipboard on every head. The host performs it exactly as the menu bar does.
- **Claim nothing but `canFind` while one of the page's own text fields has the keyboard**, such as a find box or a settings form, so a verb edits that field rather than the document. Claim a Tab flag only while your editing surface has the keyboard.

Precedents in `Source/`: Monaco (`Core/Celbridge.WebHost/Web/celbridge-client/ui/monaco.js`), Notes (`Modules/Celbridge.DocumentEditors/Editors/Notes/js/note.js`, platform clipboard) and the spreadsheet (`Modules/Celbridge.Spreadsheet/Package/spreadsheet.js`, `canHandleTab`, and a ribbon routed through `requestEdit`).

## Keyboard focus

When the host gives your surface the keyboard, on a tab click or an open for example, it moves platform focus to the surface and sends `input/grantFocus`. Platform focus alone does not focus any element inside the page. The client answers the grant by refocusing the element its last `input/releaseFocus` blurred, if nothing else has taken focus since, and does nothing more. A page that never held the keyboard, freshly opened or restored at project load, has nothing to restore, so typing reaches nothing until the user clicks.

To take the keyboard on first open, handle the grant yourself and focus your editor when nothing else holds focus. The client's listener runs first, so an element it restores keeps precedence.

```javascript
client.onNotification('input/grantFocus', () => {
    if (editorIsHidden) return; // typing would edit content the user cannot see
    const active = document.activeElement;
    if (active && active !== document.body) return;
    editor.focus();
});
```

A grant can arrive before the page can act on it, so the host sends it again once the page reports content loaded, if the surface still holds the keyboard. Register the handler before calling `initializeDocument`, which reports content loaded as it finishes. Precedent: `EditorController.focusIfVacant` in `Source/Modules/Celbridge.DocumentEditors/Editors/CodeEditor/js/editor-controller.js`.

## Shortcut keys

WebView2 reloads a page on F5, Ctrl+R and Ctrl+Shift+R, and a reloaded editor page loses its state and its session with the host. It also keeps a key typed in the page from the application, so on Windows the close shortcuts, Ctrl+W and Ctrl+Shift+W, would never reach it. From the moment the client is created, it cancels the reload keys on your page and sends the close shortcuts to the host. On macOS the host catches Command+W before the page sees it, so the client leaves Control+W alone there. A control that cancels a key itself keeps it, the way a terminal sends F5 and Ctrl+W to its shell.

- **F5 can mean something in your editor.** Register `client.input.onReloadKey(handler)` and the client calls it when F5 reaches the page. The HTML editor presses its Reload Preview button.
- **A key pressed inside a same-origin frame never reaches your page.** Pass each document the frame loads to `client.input.watchShortcutKeys(frameDocument)`. The frame's window survives its navigations but its listeners do not, so watch the document on every `load`.

## Writability rides `cel.viewState`

Writability is not a document handler — it is per-view host state on the `cel.viewState` store, alongside any other state the host replicates per view. Subscribe with `client.viewState.onChanged(viewState => ...)` and read `viewState.writable`. The host seeds the value before the view connects, so a handler registered at startup (after your editor surface exists) receives the current value before content is applied, and again whenever it changes mid-session. `viewState.writable` is one of:

- `"Writable"` — accept edits.
- `"ReadOnlyAttribute"` — OS read-only bit set.
- `"ReadOnlyRoot"` — non-writable resource root.

Treat **anything other than `"Writable"`** as read-only. Same representation for both non-writable states.

Read-only-by-design editors simply do not subscribe to `cel.viewState` — there is no writable state to apply, so there is nothing to register. Precedent: `Source/Modules/Celbridge.DocumentEditors/Editors/FileViewer/js/file-viewer.js`.

## Sizing content off your own box

An editor that sizes something off its own geometry — a terminal's cell grid, a canvas backing store, a
virtualized row count — cannot measure whenever it likes. The host arranges a surface and gives it the
geometry its content will be read at, and until it has, a page measuring itself reads a placeholder. Work
sized against a placeholder is redone when the surface is shown, which costs whatever was already drawn at
the wrong size. Layout-only styling needs none of this. It applies to work you do once, from a number.

`client.view` answers it:

- `client.view.isSized` reports whether the host has vouched for this surface's geometry.
- `client.view.canMeasure(element)` adds the element having a non-zero box and `sizeUnavailable` being
  false, because a hidden page can still have a placeholder size after the host reports it sized. A missing
  element returns `false` rather than throwing.
- `client.view.sizeUnavailable` reports that no size is coming while the page stays off screen. The platform
  does not lay out a page it is not displaying, and on the Windows heads the host cannot give an unarranged
  surface a viewport either. Work that would otherwise wait proceeds without a size.
- `await client.view.waitForStableSize(element, { timeoutMs })` resolves once the element's box has stopped
  changing. It returns at once when no size is coming and gives up after `timeoutMs`, so it never holds a
  caller open. Read `canMeasure(element)` afterwards to learn whether what you have is worth acting on, and
  pass the budget your own host-side work allows rather than inheriting the default.
- `client.view.pageZoom` is the value of `--cel-page-zoom`: the system's Text Size times the document zoom
  level on macOS, or the accessibility text size on Windows. A page's text grows by this factor.
- `client.view.onChanged(handler)` fires whenever the host reports state for this view, and whenever
  `pageZoom` changes. Those are the moments the answers above can change. Re-measure there. An editor that
  measures once stays at the geometry it first saw. An editor that caches text measurements, for example
  character widths, measures them again when `pageZoom` differs from the value it measured at.

A view in a tab that has not been shown is the case to get right: it is laid out at the size its section
will present it at, not at zero, and on macOS it can report that size before it is ever displayed.

Precedent: `Source/Workspace/Celbridge.Console/Web/Console/console.js` (`fitTerminal`) and its session
attach in `console-session.js`.

## The spurious-update trap

Many editor frameworks emit "update" events for non-edits — TipTap's `setEditable(false)` fires `onUpdate` with a no-op transaction, SpreadJS's command manager fires through `import`, ProseMirror's `replaceWith` fires the same event as a keystroke. Wired naively, these route through `notifyChanged` → auto-save → and on a locked file, either fail loudly or strip the OS read-only attribute and clobber the user's choice.

**Gate `notifyChanged` on a `frameworkReadOnly` flag.** Single module-level boolean, checked at the top of every save-scheduling path:

```javascript
let frameworkReadOnly = false;

function applyWritableState(state) {
    frameworkReadOnly = state !== 'Writable';
    // ...apply to editor surface...
}

editor.on('update', ({ transaction }) => {
    if (frameworkReadOnly) return;
    if (!transaction?.docChanged) return;
    debounceNotifyChanged();
});
```

The `docChanged` guard is the second line of defence — catches no-op transactions on the writable side too.

**Suppress framework updates around framework-driven writes.** Initial load and external reload are not user edits:

```javascript
editor.commands.setContent(jsonContent, { emitUpdate: false });
```

Apply at every framework-driven `setContent` site.

## Read-only representations

| Editor surface | Signal |
|---|---|
| Code / Monaco | `editor.updateOptions({ readOnly: true })` plus disabled toolbar buttons |
| Rich-text / TipTap, ProseMirror | `editor.setEditable(false, false)` plus disabled toolbar buttons |
| Spreadsheet / SpreadJS | Translucent overlay absorbing pointer events (workbook surface is too multi-tiered to gate option-by-option) |
| Canvas / iframe-wrapped | `pointer-events: none` on the surface, muted filter on the wrapper |
| Presentation-only viewer | Does not subscribe to `cel.viewState` |

## Cross-references

- **Localization** — `t('MyEditor_Editor_Name')` after `await client.initialize()`; strings live in `localization/<locale>.json` next to `index.html`.
- **Secrets** — `client.secrets` maps each secret's key to the secret's value, once `ready()` or `initializeDocument()` has resolved. A package's manifest declares the secrets that the user enters (see `packages_overview`). A declared secret without a value is missing from the map. A bundled package's module can also supply secrets, for example a license key. When the user changes a value, the host sends the page a new context. The client then replaces `client.secrets` and `client.options`, and calls each handler registered with `client.onContextChanged`. The page never reloads for a changed secret. Never store a secret in `localStorage` or IndexedDB. Every package page shares one origin, so any package can read that storage.
- **`cel.*` tools** — available without declaration; the proxy is built from what the host offers. See `agent_instructions`.

## Reference contributions

| Editor | Path | Demonstrates |
|---|---|---|
| Notes | `Source/Modules/Celbridge.DocumentEditors/Editors/Notes/` | TipTap, spurious-update gating, toolbar dimming |
| Spreadsheet | `Source/Modules/Celbridge.Spreadsheet/Package/` | SpreadJS, command-manager gating, translucent overlay, secret injection |
| FileViewer | `Source/Modules/Celbridge.DocumentEditors/Editors/FileViewer/` | Explicit no-op |
| CodeEditor | `Source/Modules/Celbridge.DocumentEditors/Editors/CodeEditor/` | Monaco `readOnly`, toolbar gating |
