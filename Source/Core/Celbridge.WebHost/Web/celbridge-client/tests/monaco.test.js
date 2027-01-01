// @vitest-environment jsdom

import { describe, it, expect, beforeEach, afterEach, vi } from 'vitest';

const notificationHandlers = {};
const requestHandlers = {};
const reports = [];
const editors = [];

const client = vi.hoisted(() => ({}));
vi.mock('../celbridge.js', () => ({ default: client }));

let loadMonaco;
let attachMonacoEditor;

beforeEach(async () => {
    for (const handlers of [notificationHandlers, requestHandlers]) {
        for (const key of Object.keys(handlers)) {
            delete handlers[key];
        }
    }
    reports.length = 0;

    Object.assign(client, {
        isHosted: true,
        ready: vi.fn(async () => {}),
        appState: { current: { theme: 'Light' }, onChanged: vi.fn() },
        view: { pageZoom: 1, onChanged: vi.fn() },
        input: {
            notifyLinkClicked: vi.fn(),
            notifyEditAvailability: vi.fn((report) => reports.push(report)),
            requestEdit: vi.fn(async () => {})
        },
        onNotification: (method, handler) => { notificationHandlers[method] = handler; },
        onRequest: (method, handler) => { requestHandlers[method] = handler; }
    });

    globalThis.monaco = createMonaco();

    // Each test gets a page that has loaded nothing.
    vi.resetModules();
    ({ loadMonaco, attachMonacoEditor } = await import('../ui/monaco.js'));
});

afterEach(() => {
    // The page outlives each test, so an editor left attached would report in the next one.
    for (const editor of editors.splice(0)) {
        editor.listeners.dispose?.();
    }
    vi.restoreAllMocks();
    document.head.replaceChildren();
    document.body.replaceChildren();
    delete globalThis.monaco;
    delete window.require;
});

function createMonaco() {
    return {
        KeyCode: { KeyX: 1, KeyC: 2, KeyV: 3 },
        KeyMod: { CtrlCmd: 2048 },
        Selection: {
            fromPositions: (position) => ({
                startLineNumber: position.lineNumber,
                startColumn: position.column,
                endLineNumber: position.lineNumber,
                endColumn: position.column
            })
        },
        editor: {
            EditorOption: { emptySelectionClipboard: 'emptySelectionClipboard', readOnly: 'readOnly' },
            addKeybindingRules: vi.fn(),
            defineTheme: vi.fn(),
            setTheme: vi.fn(),
            registerCommand: vi.fn(),
            registerLinkOpener: vi.fn(),
            remeasureFonts: vi.fn()
        }
    };
}

function createModel() {
    return {
        getFullModelRange: vi.fn(() => 'the full range')
    };
}

function createEditor(model = createModel()) {
    const container = document.createElement('div');
    const listeners = {};
    const listen = (name) => (listener) => { listeners[name] = listener; };

    const editor = {
        options: { emptySelectionClipboard: true, readOnly: false },
        container,
        listeners,
        getContainerDomNode: () => container,
        getModel: () => model,
        getOption: (option) => editor.options[option],
        getSelection: vi.fn(() => ({ isEmpty: () => true })),
        getSelections: vi.fn(() => []),
        setSelection: vi.fn(),
        hasTextFocus: vi.fn(() => true),
        executeEdits: vi.fn(),
        trigger: vi.fn(),
        focus: vi.fn(),
        onDidChangeCursorSelection: listen('selection'),
        onDidFocusEditorText: listen('focus'),
        onDidBlurEditorText: listen('blur'),
        onDidChangeConfiguration: listen('configuration'),
        onDidDispose: listen('dispose')
    };

    editors.push(editor);

    return editor;
}

// jsdom loads no scripts or stylesheets, so each one the page adds reports the outcome given for it.
function answerPageLoads(outcomeOf = () => 'load') {
    const urls = [];
    vi.spyOn(document.head, 'append').mockImplementation((element) => {
        const url = element.src || element.href;
        urls.push(url);
        queueMicrotask(() => element.dispatchEvent(new Event(outcomeOf(url))));
    });

    window.require = vi.fn((modules, resolve) => resolve());
    window.require.config = vi.fn();

    return urls;
}

describe('loadMonaco', () => {
    it('loads Monaco from the shared assets once, however often it is called', async () => {
        const urls = answerPageLoads();

        const [first, second] = await Promise.all([loadMonaco(), loadMonaco()]);

        expect(first).toBe(globalThis.monaco);
        expect(second).toBe(first);
        expect(urls).toHaveLength(3);
        expect(urls.some((url) => url.endsWith('/monaco/vs/loader.js'))).toBe(true);
        expect(urls.some((url) => url.endsWith('/monaco/vs/editor/editor.main.css'))).toBe(true);
        expect(urls.some((url) => url.endsWith('/celbridge-client/ui/monaco.css'))).toBe(true);
        expect(window.require.config.mock.calls[0][0].paths.vs).toMatch(/\/monaco\/vs$/);
    });

    it('rejects when a file fails to load, and tries again on the next call', async () => {
        answerPageLoads(() => 'error');
        await expect(loadMonaco()).rejects.toThrow('Failed to load');

        document.head.append.mockRestore();
        answerPageLoads();
        await expect(loadMonaco()).resolves.toBe(globalThis.monaco);
    });

    it('follows the application\'s theme', async () => {
        answerPageLoads();
        client.appState.current.theme = 'Dark';
        await loadMonaco();
        expect(monaco.editor.setTheme).toHaveBeenLastCalledWith('celbridge-dark');

        const [listener] = client.appState.onChanged.mock.calls[0];
        listener({ theme: 'Light' });
        expect(monaco.editor.setTheme).toHaveBeenLastCalledWith('celbridge-light');
    });

    it('defines a light and a dark theme on Monaco\'s own, with a color for each semantic token type', async () => {
        answerPageLoads();
        await loadMonaco();

        const themes = Object.fromEntries(monaco.editor.defineTheme.mock.calls);
        expect(themes['celbridge-light'].base).toBe('vs');
        expect(themes['celbridge-dark'].base).toBe('vs-dark');
        expect(themes['celbridge-dark'].inherit).toBe(true);
        expect(themes['celbridge-dark'].rules.map((rule) => rule.token)).toEqual([
            'semantic-type',
            'semantic-function',
            'semantic-variable',
            'semantic-constant'
        ]);
    });

    it('measures the fonts again when the page zoom changes, and only then', async () => {
        answerPageLoads();
        await loadMonaco();
        const [listener] = client.view.onChanged.mock.calls[0];

        listener();
        expect(monaco.editor.remeasureFonts).not.toHaveBeenCalled();

        client.view.pageZoom = 1.5;
        listener();
        listener();
        expect(monaco.editor.remeasureFonts).toHaveBeenCalledTimes(1);
    });

    it('leaves Monaco\'s own Cut and Paste in place until an editor is attached', async () => {
        answerPageLoads();
        await loadMonaco();
        expect(monaco.editor.registerCommand).not.toHaveBeenCalled();
    });
});

describe('loadMonaco links', () => {
    let opener;

    // A fake of Monaco's URI. Monaco's own encoding of the text would change a mail address's @ to %40.
    function linkUri(scheme, text) {
        return {
            scheme,
            toString: (skipEncoding) => (skipEncoding ? text : text.replace('@', '%40'))
        };
    }

    beforeEach(async () => {
        answerPageLoads();
        await loadMonaco();
        [opener] = monaco.editor.registerLinkOpener.mock.calls[0];
    });

    it('sends a web link and a mail link to the host, as they are written', () => {
        expect(opener.open(linkUri('HTTPS', 'HTTPS://example.com/docs?page=2'))).toBe(true);
        expect(opener.open(linkUri('mailto', 'mailto:someone@example.com'))).toBe(true);

        expect(client.input.notifyLinkClicked.mock.calls).toEqual([
            ['HTTPS://example.com/docs?page=2'],
            ['mailto:someone@example.com']
        ]);
    });

    it('leaves a link to a file to Monaco', () => {
        expect(opener.open(linkUri('file', 'file:///d%3A/Projects/notes.txt'))).toBe(false);
        expect(client.input.notifyLinkClicked).not.toHaveBeenCalled();
    });

    it('leaves every link to Monaco in a page outside the host', () => {
        client.isHosted = false;

        expect(opener.open(linkUri('https', 'https://example.com/'))).toBe(false);
        expect(client.input.notifyLinkClicked).not.toHaveBeenCalled();
    });
});

describe('attachMonacoEditor', () => {
    it('gives the container the theme colors, so the context menu Monaco hosts there has its background', () => {
        const editor = createEditor();
        attachMonacoEditor(editor);

        expect(editor.container.classList.contains('monaco-component')).toBe(true);
    });

    it('sends the menu\'s Cut and Paste to the host', () => {
        attachMonacoEditor(createEditor());

        const commands = Object.fromEntries(monaco.editor.registerCommand.mock.calls);
        commands['editor.action.clipboardCutAction']();
        commands['editor.action.clipboardPasteAction']();

        expect(client.input.requestEdit.mock.calls).toEqual([['cut'], ['paste']]);
    });

    describe('with two editors', () => {
        let first;
        let second;

        beforeEach(() => {
            first = createEditor();
            second = createEditor();
            for (const [editor, text] of [[first, 'first'], [second, 'second']]) {
                editor.hasTextFocus.mockReturnValue(false);
                editor.getModel = () => ({ getEOL: () => '\n', getValueInRange: () => text });
                editor.getSelections.mockReturnValue([{ isEmpty: () => false, startLineNumber: 1, startColumn: 1 }]);
            }
        });

        it('sends the verbs to the editor that last had the text focus', () => {
            attachMonacoEditor(first);
            attachMonacoEditor(second);

            second.listeners.focus();
            notificationHandlers['input/performEdit']({ command: 'undo' });
            expect(requestHandlers['editor/getSelectedText']()).toBe('second');
            expect(second.trigger).toHaveBeenCalledWith('celbridge', 'undo', null);
            expect(first.trigger).not.toHaveBeenCalled();

            first.listeners.focus();
            expect(requestHandlers['editor/getSelectedText']()).toBe('first');
        });

        it('keeps the verbs with the focused editor when another is attached', () => {
            attachMonacoEditor(first);
            first.listeners.focus();
            attachMonacoEditor(second);

            expect(requestHandlers['editor/getSelectedText']()).toBe('first');
        });

        it('passes over an editor that is not active', () => {
            attachMonacoEditor(first, { isActive: () => false });
            attachMonacoEditor(second);
            first.listeners.focus();

            expect(requestHandlers['editor/getSelectedText']()).toBe('second');
        });

        it('clears a cut from the editor it was read from, though the focus has moved', () => {
            attachMonacoEditor(first);
            attachMonacoEditor(second);
            first.listeners.focus();
            requestHandlers['editor/getSelectedText']();

            second.listeners.focus();
            notificationHandlers['editor/insertText']({ text: '' });

            expect(first.executeEdits).toHaveBeenCalledTimes(1);
            expect(second.executeEdits).not.toHaveBeenCalled();
        });

        it('hands the verbs to the other editor when one is disposed, and withdraws them after the last', () => {
            attachMonacoEditor(first);
            attachMonacoEditor(second);
            second.listeners.focus();

            second.listeners.dispose();
            expect(requestHandlers['editor/getSelectedText']()).toBe('first');
            expect(reports.at(-1)).toMatchObject({ canPaste: true });

            first.listeners.dispose();
            expect(reports.at(-1)).toEqual({});
            expect(requestHandlers['editor/getSelectedText']()).toBe('');
        });
    });

    it('selects the full model range for selectAll', () => {
        const editor = createEditor();
        attachMonacoEditor(editor);

        notificationHandlers['input/performEdit']({ command: 'selectAll' });

        expect(editor.setSelection).toHaveBeenCalledWith('the full range');
        expect(editor.trigger).not.toHaveBeenCalled();
    });

    it('ignores an unknown verb', () => {
        const editor = createEditor();
        attachMonacoEditor(editor);

        notificationHandlers['input/performEdit']({ command: 'frobnicate' });

        expect(editor.trigger).not.toHaveBeenCalled();
    });

    it('opens the editor\'s find only when the page opens none', () => {
        const editor = createEditor();
        const beginFind = vi.fn(() => true);
        attachMonacoEditor(editor, { beginFind });

        notificationHandlers['input/beginFind']();
        expect(editor.trigger).not.toHaveBeenCalled();

        beginFind.mockReturnValue(false);
        notificationHandlers['input/beginFind']();
        expect(editor.trigger).toHaveBeenCalledWith('celbridge', 'actions.find', null);
    });

    it('leaves the page\'s own report in place while the editor is not active', () => {
        const editor = createEditor();
        let isActive = true;
        const attached = attachMonacoEditor(editor, { isActive: () => isActive });

        isActive = false;
        const count = reports.length;
        attached.refresh();
        document.dispatchEvent(new Event('focusin'));
        window.dispatchEvent(new Event('focus'));
        editor.listeners.selection();
        editor.listeners.dispose();
        expect(reports).toHaveLength(count);
    });

    it('performs no verb while the editor is not active, and reports again once it is', () => {
        const editor = createEditor();
        let isActive = false;
        const attached = attachMonacoEditor(editor, { isActive: () => isActive });

        notificationHandlers['input/performEdit']({ command: 'paste' });
        notificationHandlers['input/beginFind']();
        expect(editor.trigger).not.toHaveBeenCalled();

        isActive = true;
        attached.refresh();
        expect(reports.at(-1)).toMatchObject({ canPaste: true, canFind: true });
    });

    it('opens the page\'s own find while the editor is not active', () => {
        const beginFind = vi.fn(() => true);
        attachMonacoEditor(createEditor(), { isActive: () => false, beginFind });

        notificationHandlers['input/beginFind']();
        expect(beginFind).toHaveBeenCalledOnce();
    });
});

describe('attachMonacoEditor edit availability', () => {
    let editor;

    beforeEach(() => {
        editor = createEditor();
        attachMonacoEditor(editor);
    });

    function addFocused(tagName) {
        const element = document.createElement(tagName);
        document.body.appendChild(element);
        element.focus();

        return element;
    }

    it('withholds only the mutating verbs while the editor is read-only', () => {
        editor.options.readOnly = true;
        editor.listeners.configuration({ hasChanged: (option) => option === 'readOnly' });

        expect(reports.at(-1)).toMatchObject({
            canCopy: true,
            canSelectAll: true,
            canCut: false,
            canPaste: false,
            canUndo: false,
            canRedo: false,
            canIndent: false
        });

        editor.options.readOnly = false;
        editor.listeners.configuration({ hasChanged: (option) => option === 'readOnly' });

        expect(reports.at(-1)).toMatchObject({ canCut: true, canPaste: true, canIndent: true });
    });

    it('offers cut with nothing selected, because it takes the cursor line', () => {
        expect(reports.at(-1)).toMatchObject({ canCopy: true, canCut: true });
    });

    it('claims no edit verb while one of the page\'s own text controls holds the keyboard', () => {
        editor.hasTextFocus.mockReturnValue(false);

        addFocused('input');

        // Find is not a verb the platform can route to a text control, and the editor still offers one.
        expect(reports.at(-1)).toEqual({ canFind: true });
    });

    it('keeps its claim once the page has lost the keyboard, so a click on the chrome still copies', () => {
        // The keyboard moves to the application's chrome. The page still names the text control it last
        // focused, and the editor's selection is still there to copy.
        editor.hasTextFocus.mockReturnValue(false);
        editor.getSelection.mockReturnValue({ isEmpty: () => false });
        addFocused('input');

        const hasFocus = vi.spyOn(document, 'hasFocus').mockReturnValue(false);
        document.dispatchEvent(new Event('focusin'));
        expect(reports.at(-1)).toMatchObject({ canCopy: true, hostMediatedClipboard: true });

        // The field has the keyboard again once the window comes back to the page.
        hasFocus.mockReturnValue(true);
        window.dispatchEvent(new Event('focus'));
        expect(reports.at(-1)).toEqual({ canFind: true });
    });

    it('keeps its claim while a button holds the keyboard, so the menu still copies a selection', () => {
        editor.hasTextFocus.mockReturnValue(false);
        editor.getSelection.mockReturnValue({ isEmpty: () => false });

        addFocused('button');

        expect(reports.at(-1)).toMatchObject({ canCopy: true, hostMediatedClipboard: true });
    });
});

describe('attachMonacoEditor clipboard text', () => {
    const EOL = '\n';

    function createDocumentModel(lines) {
        const model = createModel();

        model.getEOL = vi.fn(() => EOL);
        model.getLineCount = vi.fn(() => lines.length);
        model.getLineMaxColumn = vi.fn((lineNumber) => lines[lineNumber - 1].length + 1);
        model.getValueInRange = vi.fn((range) => {
            const parts = [];
            for (let lineNumber = range.startLineNumber; lineNumber <= range.endLineNumber; lineNumber++) {
                const line = lines[lineNumber - 1];
                const start = lineNumber === range.startLineNumber ? range.startColumn - 1 : 0;
                const end = lineNumber === range.endLineNumber ? range.endColumn - 1 : line.length;
                parts.push(line.slice(start, end));
            }

            return parts.join(EOL);
        });

        return model;
    }

    function at(startLineNumber, startColumn, endLineNumber = startLineNumber, endColumn = startColumn) {
        return {
            startLineNumber,
            startColumn,
            endLineNumber,
            endColumn,
            isEmpty: () => startLineNumber === endLineNumber && startColumn === endColumn
        };
    }

    let model;
    let editor;
    let attached;

    beforeEach(() => {
        model = createDocumentModel(['alpha', 'beta', 'gamma']);
        editor = createEditor(model);
        attached = attachMonacoEditor(editor);
    });

    function getSelectedText() {
        return requestHandlers['editor/getSelectedText']();
    }

    it('takes the cursor line and its terminator when nothing is selected', () => {
        editor.getSelections.mockReturnValue([at(2, 3)]);

        expect(getSelectedText()).toBe('beta\n');
    });

    it('terminates the last line, which carries no terminator of its own', () => {
        editor.getSelections.mockReturnValue([at(3, 1)]);

        expect(getSelectedText()).toBe('gamma\n');
    });

    it('takes a line once however many cursors sit on it, in document order', () => {
        editor.getSelections.mockReturnValue([at(3, 2), at(1, 1), at(3, 4)]);

        expect(getSelectedText()).toBe('alpha\ngamma\n');
    });

    it('takes the selection, not the line, once anything is selected', () => {
        editor.getSelections.mockReturnValue([at(1, 2, 1, 4)]);

        expect(getSelectedText()).toBe('lp');
    });

    it('removes the whole line when the host clears an empty selection', () => {
        editor.getSelections.mockReturnValue([at(2, 3)]);

        // The host reads the selection before clearing it, which is what fixes the range to clear.
        getSelectedText();
        attached.insertText('');

        expect(editor.executeEdits).toHaveBeenCalledWith('insert', [{
            range: { startLineNumber: 2, startColumn: 1, endLineNumber: 3, endColumn: 1 },
            text: ''
        }], expect.any(Function));
    });

    it('clears what the copy read, not where the caret has since moved', () => {
        editor.getSelections.mockReturnValue([at(2, 3)]);
        getSelectedText();

        // The caret moves while the host's read is in flight.
        editor.getSelections.mockReturnValue([at(3, 1)]);
        attached.insertText('');

        expect(editor.executeEdits).toHaveBeenCalledWith('insert', [{
            range: { startLineNumber: 2, startColumn: 1, endLineNumber: 3, endColumn: 1 },
            text: ''
        }], expect.any(Function));
    });

    it('leaves the line alone when Monaco does not take it either', () => {
        editor.options.emptySelectionClipboard = false;
        editor.getSelections.mockReturnValue([at(2, 3)]);

        expect(getSelectedText()).toBe('');
    });

    it('gives each cursor its own clipboard line when the counts match', () => {
        editor.getSelections.mockReturnValue([at(1, 1), at(2, 1)]);

        attached.insertText('one\ntwo');

        expect(editor.executeEdits).toHaveBeenCalledWith('insert', [
            { range: { startLineNumber: 1, startColumn: 1, endLineNumber: 1, endColumn: 1 }, text: 'one' },
            { range: { startLineNumber: 2, startColumn: 1, endLineNumber: 2, endColumn: 1 }, text: 'two' }
        ], expect.any(Function));
    });

    it('gives every cursor the whole text when the counts differ', () => {
        editor.getSelections.mockReturnValue([at(1, 1), at(2, 1)]);

        attached.insertText('one\ntwo\nthree');

        expect(editor.executeEdits.mock.calls[0][1].map(edit => edit.text))
            .toEqual(['one\ntwo\nthree', 'one\ntwo\nthree']);
    });

    it('inserts at the cursor rather than replacing its line', () => {
        editor.getSelections.mockReturnValue([at(2, 3)]);

        attached.insertText('x');

        expect(editor.executeEdits).toHaveBeenCalledWith('insert', [{
            range: { startLineNumber: 2, startColumn: 3, endLineNumber: 2, endColumn: 3 },
            text: 'x'
        }], expect.any(Function));
    });

    it('leaves a caret after the inserted text rather than selecting it', () => {
        editor.getSelections.mockReturnValue([at(1, 1, 1, 5)]);

        attached.insertText('hello');

        const endCursorState = editor.executeEdits.mock.calls[0][2];
        const inserted = { range: { getEndPosition: () => ({ lineNumber: 1, column: 6 }) } };

        expect(endCursorState([inserted])).toEqual([
            { startLineNumber: 1, startColumn: 6, endLineNumber: 1, endColumn: 6 }
        ]);
    });

    it('leaves a caret after every insertion when several cursors are writing', () => {
        editor.getSelections.mockReturnValue([at(1, 1), at(2, 1)]);

        attached.insertText('one\ntwo');

        const endCursorState = editor.executeEdits.mock.calls[0][2];
        const inserted = [
            { range: { getEndPosition: () => ({ lineNumber: 1, column: 4 }) } },
            { range: { getEndPosition: () => ({ lineNumber: 2, column: 4 }) } }
        ];

        expect(endCursorState(inserted)).toEqual([
            { startLineNumber: 1, startColumn: 4, endLineNumber: 1, endColumn: 4 },
            { startLineNumber: 2, startColumn: 4, endLineNumber: 2, endColumn: 4 }
        ]);
    });
});
