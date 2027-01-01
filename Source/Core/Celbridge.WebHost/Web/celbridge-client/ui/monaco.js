// Loads the Monaco text editor that ships with Celbridge, and connects an editor to the host.
//
//   const monaco = await loadMonaco();
//   const editor = monaco.editor.create(container, { language: 'javascript', automaticLayout: true });
//   attachMonacoEditor(editor);
//
// loadMonaco() sets up the themes, the links and the fonts of the page. attachMonacoEditor() connects an editor to the
// host's edit verbs, for example Cut, Paste and Undo. The verbs go to the attached editor that last had the text focus.

import celbridge from '../celbridge.js';
import { defineEditorThemes, getEditorThemeName } from './monaco-themes.js';

const monacoFolderUrl = new URL('/assets/monaco/vs', import.meta.url).href;
const sharedStylesUrl = new URL('/assets/celbridge-client/ui/monaco.css', import.meta.url).href;

// The schemes of the links the host opens. The host opens a web address in the system's browser, and a mail
// address in the system's mail app.
const hostLinkSchemes = ['http', 'https', 'mailto'];

// This context key is always undefined. A keybinding that requires the key only labels the menu.
const displayOnlyShortcut = 'celbridgeShortcutHint';

let monacoPromise = null;

// The attached editors. The editor that last had the text focus comes first.
const attachments = [];

// The editor that last gave the host its selected text, or null. The host clears a cut from this editor.
let copiedFrom = null;
let areVerbsRouted = false;

/**
 * Loads Monaco into the page. A later call returns the same Monaco, and a call after a failed load tries again.
 * Monaco's module loader defines `require` and `define` on the page.
 * @returns {Promise<Object>} Monaco's API, also available as the global `monaco`.
 */
export function loadMonaco() {
    if (!monacoPromise) {
        monacoPromise = load().catch((error) => {
            monacoPromise = null;
            throw error;
        });
    }

    return monacoPromise;
}

/**
 * Sends the host's edit verbs to an editor, and reports which verbs the editor can perform. Cut and Paste in the
 * editor's context menu go through the host. A page can attach several editors. The verbs go to the active editor that
 * last had the text focus. Disposing of an editor detaches it.
 * @param {Object} editor - The editor, from `monaco.editor.create`.
 * @param {Object} [options]
 * @param {Function} [options.isActive] - Returns false while the page keeps the verbs from the editor, for example
 *   while the page hides the editor. Call `refresh` when the answer changes. While every editor is inactive,
 *   the page reports its own verbs with `input.notifyEditAvailability`.
 * @param {Function} [options.beginFind] - Called for the host's Find menu item. Return true when the page opened
 *   its own find, or false to open the editor's find.
 * @returns {{ insertText: Function, refresh: Function }} `insertText` replaces each selection with a text, and
 *   `refresh` reports the available verbs again.
 */
export function attachMonacoEditor(editor, options = {}) {
    routeVerbsToAttachedEditors();

    const attached = new AttachedEditor(editor, options);
    attachments.push(attached);
    if (editor.hasTextFocus()) {
        moveToFront(attached);
    }

    editor.onDidFocusEditorText(() => {
        moveToFront(attached);
        reportAvailability();
    });
    editor.onDidDispose(() => detach(attached));

    reportAvailability();

    return {
        insertText: (text) => attached.insertText(text),
        refresh: () => reportAvailability()
    };
}

async function load() {
    // The theme comes from the host, so the host connection has to be ready first.
    await Promise.all([
        celbridge.ready(),
        addStylesheet(`${monacoFolderUrl}/editor/editor.main.css`),
        addStylesheet(sharedStylesUrl),
        requireMonaco()
    ]);

    declareClipboardShortcuts();
    followTheme();
    openLinksThroughHost();
    followPageZoom();

    // WKWebView lazy-decodes Monaco's inlined codicon @font-face and paints tofu (e.g. in the find widget)
    // until the font is forced. Loading it explicitly makes the glyphs render.
    if (document.fonts?.load) {
        document.fonts.load('16px "codicon"').catch(() => {});
    }

    return monaco;
}

async function requireMonaco() {
    await addScript(`${monacoFolderUrl}/loader.js`);

    window.require.config({ paths: { vs: monacoFolderUrl } });
    await new Promise((resolve, reject) => {
        window.require(['vs/editor/editor.main'], resolve, reject);
    });
}

function addScript(url) {
    const script = document.createElement('script');
    script.src = url;

    return addToHead(script, url);
}

// Resolves once the stylesheet has loaded, so the first editor is styled as soon as it is created.
function addStylesheet(url) {
    const link = document.createElement('link');
    link.rel = 'stylesheet';
    link.href = url;

    return addToHead(link, url);
}

function addToHead(element, url) {
    return new Promise((resolve, reject) => {
        element.addEventListener('load', () => resolve());
        element.addEventListener('error', () => {
            element.remove();
            reject(new Error(`Failed to load ${url}`));
        });
        document.head.append(element);
    });
}

// In a browser build of Monaco, the clipboard commands have no keybinding. The context menu shows a shortcut only
// for a command with a keybinding. These rules add the shortcuts to the menu, and leave the keys to the browser.
function declareClipboardShortcuts() {
    const chords = {
        'editor.action.clipboardCutAction': monaco.KeyCode.KeyX,
        'editor.action.clipboardCopyAction': monaco.KeyCode.KeyC,
        'editor.action.clipboardPasteAction': monaco.KeyCode.KeyV
    };

    monaco.editor.addKeybindingRules(
        Object.entries(chords).map(([command, keyCode]) => ({
            command,
            keybinding: monaco.KeyMod.CtrlCmd | keyCode,
            when: displayOnlyShortcut
        })));
}

// Uses the client's effective theme: a host override, or the OS theme for the System setting. The OS's
// prefers-color-scheme ignores an in-app override, so the page never reads it.
function followTheme() {
    defineEditorThemes();

    const applyTheme = (theme) => {
        monaco.editor.setTheme(getEditorThemeName(theme));
    };

    applyTheme(celbridge.appState.current.theme);
    celbridge.appState.onChanged((appState) => applyTheme(appState.theme));
}

// Monaco opens a link with window.open, and the page's WebView declines every new window. So a web or mail link
// goes to the host. Monaco handles every other link, and every link in a page outside the host. The scheme is
// compared in lower case, since Monaco keeps a scheme's case as written. The URI keeps the link's own spelling,
// since Monaco's encoding would change a mail address's @ to %40.
function openLinksThroughHost() {
    monaco.editor.registerLinkOpener({
        open: (uri) => {
            if (!celbridge.isHosted
                || !hostLinkSchemes.includes(uri.scheme.toLowerCase())) {
                return false;
            }

            celbridge.input.notifyLinkClicked(uri.toString(true));

            return true;
        }
    });
}

// Monaco maps a click to a column with character widths it measured earlier. A change of the page zoom can make
// those widths wrong, so they are measured again each time the page zoom changes.
function followPageZoom() {
    let pageZoom = celbridge.view.pageZoom;
    celbridge.view.onChanged(() => {
        if (celbridge.view.pageZoom !== pageZoom) {
            pageZoom = celbridge.view.pageZoom;
            monaco.editor.remeasureFonts();
        }
    });
}

function routeVerbsToAttachedEditors() {
    if (areVerbsRouted) {
        return;
    }
    areVerbsRouted = true;

    routeClipboardCommandsThroughHost();

    // The host fetches the selection for copy and cut, and pushes text for paste. Empty text clears a cut.
    celbridge.onRequest('editor/getSelectedText', () => {
        copiedFrom = findActive();

        return copiedFrom?.getSelectedText() ?? '';
    });
    celbridge.onNotification('editor/insertText', (params) => {
        const text = params?.text ?? '';
        const target = text.length === 0 ? copiedFrom : findActive();
        target?.insertText(text);
    });

    // The host sends the other verbs here, from a menu or a keyboard shortcut.
    celbridge.onNotification('input/performEdit', (params) => findActive()?.performEdit(params?.command));

    // The page's own find can open while every editor is inactive, for example over a preview that hides the editor.
    celbridge.onNotification('input/beginFind', () => (findActive() ?? attachments[0])?.beginFind());

    // Monaco reports only the focus of the editor. The page's focus events report the keyboard moving to another
    // control.
    document.addEventListener('focusin', () => reportAvailability());

    // A report made while the page has no window focus gives the verbs to the editor. Report again when
    // focus comes back, so the verbs go to whatever the page has focused.
    window.addEventListener('focus', () => reportAvailability());
}

// Sends Cut and Paste to the host, because the macOS WebView refuses Monaco's own clipboard access. Monaco runs the
// handler registered last for a command. Copy stays with Monaco. Monaco's copy includes the highlighting and the
// cursors, and the host's clipboard is plain text.
function routeClipboardCommandsThroughHost() {
    const hostCommands = {
        'editor.action.clipboardCutAction': 'cut',
        'editor.action.clipboardPasteAction': 'paste'
    };

    for (const [commandId, verb] of Object.entries(hostCommands)) {
        monaco.editor.registerCommand(commandId, () => {
            celbridge.input.requestEdit(verb).catch((error) => {
                console.warn(`[monaco] ${verb} request failed`, error);
            });
        });
    }
}

// Returns the active editor that last had the text focus, or null.
function findActive() {
    return attachments.find((attached) => attached.isActive()) ?? null;
}

function moveToFront(attached) {
    attachments.splice(attachments.indexOf(attached), 1);
    attachments.unshift(attached);
}

function detach(attached) {
    if (!attachments.includes(attached)) {
        return;
    }

    const hadVerbs = findActive() === attached;

    attachments.splice(attachments.indexOf(attached), 1);
    if (copiedFrom === attached) {
        copiedFrom = null;
    }

    if (findActive() !== null) {
        reportAvailability();
    } else if (hadVerbs && celbridge.isHosted) {
        celbridge.input.notifyEditAvailability({});
    }
}

// Reports the active editor's verbs. While every editor is inactive, the page reports its own verbs.
function reportAvailability() {
    const active = findActive();
    if (active !== null && celbridge.isHosted) {
        celbridge.input.notifyEditAvailability(active.getAvailability());
    }
}

class AttachedEditor {
    #editor;
    isActive;
    // The page's own find, or null.
    #beginFind;
    // The ranges the last getSelectedText read, so the cut that follows clears exactly those.
    #copiedRanges = null;

    constructor(editor, { isActive, beginFind }) {
        this.#editor = editor;
        this.isActive = isActive ?? (() => true);
        this.#beginFind = beginFind ?? null;

        // With fixedOverflowWidgets on, Monaco hosts its context menu in this container, outside the
        // .monaco-editor element. Monaco sets the theme's color variables on .monaco-editor and on every
        // .monaco-component element, and ui/monaco.css sets its sizes and shadows on the same elements. So this
        // class gives the menu its background, border and shadow.
        editor.getContainerDomNode().classList.add('monaco-component');

        editor.onDidChangeCursorSelection(() => reportAvailability());
        editor.onDidBlurEditorText(() => reportAvailability());
        editor.onDidChangeConfiguration((event) => {
            if (event.hasChanged(monaco.editor.EditorOption.readOnly)) {
                reportAvailability();
            }
        });
    }

    // Offers Paste, Undo and Redo whenever the editor is writable, even with an empty clipboard or undo history.
    getAvailability() {
        // Claiming nothing leaves the verb to the platform, which edits the focused field itself. Find is
        // the exception, because the platform has no find to route to.
        if (this.#platformOwnsEditing()) {
            return { canFind: true };
        }

        const selection = this.#editor.getSelection();
        const hasSelection = selection !== null && !selection.isEmpty();
        const hasTextFocus = this.#editor.hasTextFocus();

        // With nothing selected the clipboard verbs take the cursor's line, so they stay available.
        const canUseClipboard = hasSelection || hasTextFocus;
        const canMutate = !this.#editor.getOption(monaco.editor.EditorOption.readOnly);

        return {
            canCopy: canUseClipboard,
            canCut: canUseClipboard && canMutate,
            canPaste: canMutate,
            canSelectAll: true,
            canUndo: canMutate,
            canRedo: canMutate,
            // Claim Tab only while the editor text has focus. Tab then still moves between the fields of the
            // find widget.
            canIndent: hasTextFocus && canMutate,
            hostMediatedClipboard: true,
            canFind: true
        };
    }

    // Returns true when the edit verbs belong to the platform. They do while one of the page's own text controls or
    // frames has the keyboard, for example the find widget.
    #platformOwnsEditing() {
        if (this.#editor.hasTextFocus()) {
            return false;
        }

        // The user can click the application's chrome while the page has text selected. The page still names the
        // element it last focused, although the keyboard has left the page. The verbs then act on the editor's
        // selection.
        if (!document.hasFocus()) {
            return false;
        }

        const activeElement = document.activeElement;
        if (activeElement === null) {
            return false;
        }

        return activeElement.tagName === 'IFRAME'
            || activeElement.tagName === 'INPUT'
            || activeElement.tagName === 'TEXTAREA'
            || activeElement.isContentEditable === true;
    }

    insertText(text) {
        // The host clears a cut by inserting empty text, which removes what getSelectedText recorded.
        const clearing = text.length === 0;
        const targets = (clearing ? this.#copiedRanges : null)
            ?? this.#editor.getSelections()
            ?? [];

        this.#copiedRanges = null;

        // One clipboard line per cursor when the counts match, matching Monaco's own multi-cursor paste.
        // Every cursor receives the whole text otherwise.
        const lines = clearing ? null : text.split(/\r\n|\r|\n/);
        const perCursor = lines !== null && lines.length === targets.length && targets.length > 1;

        const edits = targets.map((range, index) => ({
            range: {
                startLineNumber: range.startLineNumber,
                startColumn: range.startColumn,
                endLineNumber: range.endLineNumber,
                endColumn: range.endColumn
            },
            text: perCursor ? lines[index] : text
        }));

        if (edits.length === 0) {
            return;
        }

        // Leave a caret after each insertion, so a second paste adds to the first. By default Monaco selects the
        // inserted text. The inverse operations give the position of each inserted text after all of the edits.
        this.#editor.executeEdits('insert', edits, (inverseEditOperations) =>
            inverseEditOperations.map(
                (operation) => monaco.Selection.fromPositions(operation.range.getEndPosition())));
        this.#editor.focus();
    }

    // Returns the text of every selection, for the host's copy and cut.
    getSelectedText() {
        const model = this.#editor.getModel();
        const selections = this.#editor.getSelections();
        if (!model || !selections) {
            return '';
        }

        const eol = model.getEOL();

        // The host clears a cut with a second message. Record the ranges now, so the clear removes the copied text even
        // if the caret has moved.
        const lineRanges = this.#cursorLineRanges(model, selections);
        this.#copiedRanges = lineRanges ?? [...selections];

        if (lineRanges) {
            return lineRanges
                .map(range => model.getValueInRange(range))
                .map(lineText => lineText.endsWith(eol) ? lineText : lineText + eol)
                .join('');
        }

        return [...selections]
            .sort((a, b) => a.startLineNumber - b.startLineNumber || a.startColumn - b.startColumn)
            .map(selection => model.getValueInRange(selection))
            .filter(text => text.length > 0)
            .join(eol);
    }

    // Returns the whole line of each cursor when nothing is selected, as Monaco's emptySelectionClipboard option does.
    // Returns null when any selection contains text.
    #cursorLineRanges(model, selections) {
        if (selections.length === 0
            || selections.some(selection => !selection.isEmpty())) {
            return null;
        }

        // Monaco's own Copy follows this option, so the host's verbs follow the option too.
        if (!this.#editor.getOption(monaco.editor.EditorOption.emptySelectionClipboard)) {
            return null;
        }

        const lastLine = model.getLineCount();

        return [...new Set(selections.map(selection => selection.startLineNumber))]
            .sort((a, b) => a - b)
            .map(lineNumber => lineNumber < lastLine
                // Include the line ending, so a cut removes the whole line.
                ? { startLineNumber: lineNumber, startColumn: 1, endLineNumber: lineNumber + 1, endColumn: 1 }
                : {
                    startLineNumber: lineNumber,
                    startColumn: 1,
                    endLineNumber: lineNumber,
                    endColumn: model.getLineMaxColumn(lineNumber)
                });
    }

    // Runs Monaco's own command for a verb from the host. The result matches Monaco handling the keystroke itself.
    performEdit(intent) {
        // Ignore the verb while a frame has the keyboard.
        if (document.activeElement?.tagName === 'IFRAME') {
            return;
        }

        this.#editor.focus();

        if (intent === 'selectAll') {
            const model = this.#editor.getModel();
            if (model) {
                this.#editor.setSelection(model.getFullModelRange());
            }
            return;
        }

        const actionId = {
            copy: 'editor.action.clipboardCopyAction',
            cut: 'editor.action.clipboardCutAction',
            paste: 'editor.action.clipboardPasteAction',
            undo: 'undo',
            redo: 'redo',
            indent: 'tab',
            outdent: 'outdent'
        }[intent];

        if (actionId) {
            this.#editor.trigger('celbridge', actionId, null);
        }
    }

    // Opens Monaco's find widget for the host's Find menu item, unless the page opens a find.
    beginFind() {
        if (this.#beginFind?.()
            || !this.isActive()) {
            return;
        }

        this.#editor.focus();
        this.#editor.trigger('celbridge', 'actions.find', null);
    }
}
