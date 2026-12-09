import { describe, it, expect, afterEach, beforeEach, vi } from 'vitest';
import celbridge, { __capturedHandlers, __capturedEditAvailability } from './fixtures/celbridge-stub.js';

import { EditorController } from '../js/editor-controller.js';

function createMockModel() {
    return {
        getFullModelRange: vi.fn(() => ({
            startLineNumber: 1,
            startColumn: 1,
            endLineNumber: 1,
            endColumn: 1
        })),
        applyEdits: vi.fn(),
        validatePosition: vi.fn((position) => position),
        getLineCount: vi.fn(() => 1),
        setEOL: vi.fn(),
        onDidChangeContent: vi.fn(),
        getAlternativeVersionId: vi.fn(() => 1)
    };
}

function createMockEditor(model) {
    return {
        getModel: vi.fn(() => model),
        setValue: vi.fn(),
        getValue: vi.fn(() => ''),
        getScrollTop: vi.fn(() => 0),
        getPosition: vi.fn(() => ({ lineNumber: 1, column: 1 })),
        getSelections: vi.fn(() => []),
        setSelections: vi.fn(),
        setPosition: vi.fn(),
        setScrollTop: vi.fn(),
        onDidScrollChange: vi.fn(),
        onDidLayoutChange: vi.fn(),
        getLayoutInfo: vi.fn(() => ({ width: 600, height: 400 })),
        getContentHeight: vi.fn(() => 2400),
        getTopForLineNumber: vi.fn(() => 0),
        onDidChangeCursorSelection: vi.fn(),
        onDidFocusEditorText: vi.fn(),
        onDidBlurEditorText: vi.fn(),
        executeEdits: vi.fn(() => true),
        pushUndoStop: vi.fn(),
        hasTextFocus: vi.fn(() => true),
        getOption: vi.fn(() => true),
        getSelection: vi.fn(() => ({ isEmpty: () => true })),
        setSelection: vi.fn(),
        trigger: vi.fn(),
        updateOptions: vi.fn(),
        focus: vi.fn(),
        layout: vi.fn(),
        dispose: vi.fn()
    };
}

function installMonacoStub(editor) {
    globalThis.monaco = {
        editor: {
            create: vi.fn(() => editor),
            EndOfLineSequence: { CRLF: 1, LF: 0 },
            EditorOption: { emptySelectionClipboard: 38 },
            setModelLanguage: vi.fn(),
            defineTheme: vi.fn(),
            setTheme: vi.fn(),
            onDidCreateEditor: vi.fn(),
            registerLinkOpener: vi.fn()
        },
        EditorOption: { lineHeight: 0 },
        Selection: {
            fromPositions: (position) => ({
                startLineNumber: position.lineNumber,
                startColumn: position.column,
                endLineNumber: position.lineNumber,
                endColumn: position.column
            })
        }
    };
}

async function flushMicrotasks() {
    await Promise.resolve();
    await Promise.resolve();
}

describe('EditorController.create', () => {
    it('gives the container the theme colors, so the context menu Monaco hosts there has its background', () => {
        installMonacoStub(createMockEditor(createMockModel()));
        const container = document.createElement('div');

        new EditorController().create(container);

        expect(container.classList.contains('monaco-component')).toBe(true);
    });

    it('sets the editor theme that matches the app theme, and follows it when it changes', () => {
        installMonacoStub(createMockEditor(createMockModel()));
        celbridge.appState.current.theme = 'Light';

        new EditorController().create(document.createElement('div'));
        expect(monaco.editor.setTheme).toHaveBeenLastCalledWith('celbridge-light');

        __capturedHandlers.onAppStateChanged({ theme: 'Dark' });
        expect(monaco.editor.setTheme).toHaveBeenLastCalledWith('celbridge-dark');

        __capturedHandlers.onAppStateChanged({ theme: 'Light' });
        expect(monaco.editor.setTheme).toHaveBeenLastCalledWith('celbridge-light');
    });

    it('defines a light and a dark theme on Monaco\'s own, with a color for each semantic token type', () => {
        installMonacoStub(createMockEditor(createMockModel()));

        new EditorController().create(document.createElement('div'));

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
        expect(monaco.editor.create.mock.calls[0][1]['semanticHighlighting.enabled']).toBe(true);
    });
});

describe('EditorController editors inside the editor', () => {
    it('makes each editor that Monaco creates later read-only, once the editor is ready', async () => {
        installMonacoStub(createMockEditor(createMockModel()));
        new EditorController().create(document.createElement('div'));

        const peekEditor = { updateOptions: vi.fn() };
        const [listener] = monaco.editor.onDidCreateEditor.mock.calls[0];
        listener(peekEditor);

        expect(peekEditor.updateOptions).not.toHaveBeenCalled();
        await flushMicrotasks();
        expect(peekEditor.updateOptions).toHaveBeenCalledWith({ readOnly: true });
    });
});

describe('EditorController links', () => {
    let opener;

    // A fake of Monaco's URI. Monaco's own encoding of the text would change a mail address's @ to %40.
    function linkUri(scheme, text) {
        return {
            scheme,
            toString: (skipEncoding) => (skipEncoding ? text : text.replace('@', '%40'))
        };
    }

    beforeEach(() => {
        installMonacoStub(createMockEditor(createMockModel()));
        new EditorController().create(document.createElement('div'));
        [opener] = monaco.editor.registerLinkOpener.mock.calls[0];
    });

    afterEach(() => {
        celbridge.isHosted = false;
        vi.restoreAllMocks();
    });

    it('sends a web link and a mail link to the host, as they are written', () => {
        celbridge.isHosted = true;
        const notifyLinkClicked = vi.spyOn(celbridge.input, 'notifyLinkClicked');

        expect(opener.open(linkUri('https', 'https://example.com/docs?page=2'))).toBe(true);
        expect(opener.open(linkUri('mailto', 'mailto:someone@example.com'))).toBe(true);

        expect(notifyLinkClicked.mock.calls).toEqual([
            ['https://example.com/docs?page=2'],
            ['mailto:someone@example.com']
        ]);
    });

    it('sends a web link with an upper case scheme to the host', () => {
        celbridge.isHosted = true;
        const notifyLinkClicked = vi.spyOn(celbridge.input, 'notifyLinkClicked');

        expect(opener.open(linkUri('HTTPS', 'HTTPS://example.com/'))).toBe(true);
        expect(notifyLinkClicked).toHaveBeenCalledWith('HTTPS://example.com/');
    });

    it('leaves a link to a file to Monaco', () => {
        celbridge.isHosted = true;
        const notifyLinkClicked = vi.spyOn(celbridge.input, 'notifyLinkClicked');

        expect(opener.open(linkUri('file', 'file:///d%3A/Projects/notes.txt'))).toBe(false);
        expect(notifyLinkClicked).not.toHaveBeenCalled();
    });

    it('leaves every link to Monaco in a page outside the host', () => {
        const notifyLinkClicked = vi.spyOn(celbridge.input, 'notifyLinkClicked');

        expect(opener.open(linkUri('https', 'https://example.com/'))).toBe(false);
        expect(notifyLinkClicked).not.toHaveBeenCalled();
    });
});

describe('EditorController.applyEdits', () => {
    it('applies the host\'s edits as one step in the undo history', () => {
        const editor = createMockEditor(createMockModel());
        installMonacoStub(editor);
        const controller = new EditorController();
        controller.create(document.createElement('div'));
        const edits = [{
            range: { startLineNumber: 4, startColumn: 5, endLineNumber: 4, endColumn: 11 },
            text: 'size'
        }];

        const applied = controller.applyEdits(edits);

        expect(applied).toBe(true);
        expect(editor.executeEdits).toHaveBeenCalledWith('celbridge-host', edits);
        const undoStops = editor.pushUndoStop.mock.invocationCallOrder;
        const editOrder = editor.executeEdits.mock.invocationCallOrder[0];
        expect(undoStops).toHaveLength(2);
        expect(undoStops[0]).toBeLessThan(editOrder);
        expect(undoStops[1]).toBeGreaterThan(editOrder);
    });

    it('reports a refusal when the editor is read-only', () => {
        const editor = createMockEditor(createMockModel());
        editor.executeEdits = vi.fn(() => false);
        installMonacoStub(editor);
        const controller = new EditorController();
        controller.create(document.createElement('div'));

        expect(controller.applyEdits([])).toBe(false);
    });
});

describe('EditorController.handleExternalChange', () => {
    let model;
    let editor;
    let controller;

    beforeEach(() => {
        for (const key of Object.keys(__capturedHandlers)) {
            delete __capturedHandlers[key];
        }
        model = createMockModel();
        editor = createMockEditor(model);
        installMonacoStub(editor);

        // matchMedia is required by the theme listener wired up in create().
        if (!window.matchMedia) {
            window.matchMedia = () => ({
                matches: false,
                addEventListener: () => {},
                removeEventListener: () => {}
            });
        }

        controller = new EditorController();
        controller.create(document.createElement('div'));
    });

    it('calls setValue on external change to wipe the undo stack', async () => {
        // External reloads must route through editor.setValue (which clears
        // Monaco's undo history) rather than model.applyEdits (which bypasses
        // the undo stack and leaves stale entries pointing at a baseline that
        // no longer exists).
        celbridge.document.load = vi.fn().mockResolvedValue({ content: 'reloaded content' });

        await controller.initializeHost({});
        expect(__capturedHandlers.onExternalChange).toBeTypeOf('function');

        await __capturedHandlers.onExternalChange();
        await flushMicrotasks();

        expect(editor.setValue).toHaveBeenCalledTimes(1);
        expect(editor.setValue).toHaveBeenCalledWith('reloaded content');
        expect(model.applyEdits).not.toHaveBeenCalled();
    });

    it('calls setValue on each external reload', async () => {
        celbridge.document.load = vi.fn()
            .mockResolvedValueOnce({ content: 'first reload' })
            .mockResolvedValueOnce({ content: 'second reload' });

        await controller.initializeHost({});
        expect(__capturedHandlers.onExternalChange).toBeTypeOf('function');

        await __capturedHandlers.onExternalChange();
        await __capturedHandlers.onExternalChange();
        await flushMicrotasks();

        expect(editor.setValue).toHaveBeenCalledTimes(2);
        expect(editor.setValue).toHaveBeenNthCalledWith(1, 'first reload');
        expect(editor.setValue).toHaveBeenNthCalledWith(2, 'second reload');
        expect(model.applyEdits).not.toHaveBeenCalled();
    });

    it('applies Monaco readOnly and forwards the writable state to the caller', async () => {
        const onWritableStateChanged = vi.fn();

        await controller.initializeHost({ onWritableStateChanged });
        expect(__capturedHandlers.onViewStateChanged).toBeTypeOf('function');

        __capturedHandlers.onViewStateChanged({ writable: 'ReadOnlyAttribute' });

        expect(editor.updateOptions).toHaveBeenCalledWith({ readOnly: true });
        expect(onWritableStateChanged).toHaveBeenCalledWith({ state: 'ReadOnlyAttribute', readOnly: true });

        __capturedHandlers.onViewStateChanged({ writable: 'Writable' });

        expect(editor.updateOptions).toHaveBeenCalledWith({ readOnly: false });
        expect(onWritableStateChanged).toHaveBeenLastCalledWith({ state: 'Writable', readOnly: false });
    });
});

describe('EditorController page zoom', () => {
    beforeEach(() => {
        for (const key of Object.keys(__capturedHandlers)) {
            delete __capturedHandlers[key];
        }
        installMonacoStub(createMockEditor(createMockModel()));
        monaco.editor.remeasureFonts = vi.fn();
        celbridge.view.pageZoom = 1;
    });

    afterEach(() => {
        celbridge.view.pageZoom = 1;
    });

    it('measures the fonts again when the page zoom changes, and only then', async () => {
        const controller = new EditorController();
        controller.create(document.createElement('div'));
        await controller.initializeHost({});

        __capturedHandlers.onViewChanged();
        expect(monaco.editor.remeasureFonts).not.toHaveBeenCalled();

        celbridge.view.pageZoom = 1.5;
        __capturedHandlers.onViewChanged();
        __capturedHandlers.onViewChanged();

        expect(monaco.editor.remeasureFonts).toHaveBeenCalledTimes(1);
    });

    it('measures the fonts again for a page zoom change while the page is still loading', async () => {
        const controller = new EditorController();
        controller.create(document.createElement('div'));

        celbridge.view.pageZoom = 1.5;
        await controller.initializeHost({});
        __capturedHandlers.onViewChanged();

        expect(monaco.editor.remeasureFonts).toHaveBeenCalledTimes(1);
    });
});

describe('EditorController saves', () => {
    let controller;

    beforeEach(() => {
        for (const key of Object.keys(__capturedHandlers)) {
            delete __capturedHandlers[key];
        }
        installMonacoStub(createMockEditor(createMockModel()));

        controller = new EditorController();
        controller.create(document.createElement('div'));
    });

    it('reports a save once the host has written it', async () => {
        celbridge.document.save = vi.fn().mockResolvedValue({ success: true });
        const onSaved = vi.fn();

        await controller.initializeHost({ onSaved });
        await __capturedHandlers.onRequestSave();

        expect(celbridge.document.save).toHaveBeenCalledOnce();
        expect(onSaved).toHaveBeenCalledOnce();
    });

    it('does not report a save the host failed to write', async () => {
        celbridge.document.save = vi.fn().mockResolvedValue({ success: false, error: 'Access denied' });
        const onSaved = vi.fn();

        await controller.initializeHost({ onSaved });
        await __capturedHandlers.onRequestSave();

        expect(onSaved).not.toHaveBeenCalled();
    });
});

describe('EditorController unsaved edits', () => {
    let controller;
    let model;

    beforeEach(async () => {
        for (const key of Object.keys(__capturedHandlers)) {
            delete __capturedHandlers[key];
        }
        model = createMockModel();
        installMonacoStub(createMockEditor(model));

        controller = new EditorController();
        controller.create(document.createElement('div'));
        await controller.initializeHost({});
        await __capturedHandlers.onContent('<p>Page</p>', { fileName: 'page.html' });
    });

    it('has none once the initial content is in', () => {
        expect(controller.hasUnsavedEdits()).toBe(false);
    });

    it('has one after an edit, until the host saves it', async () => {
        celbridge.document.save = vi.fn().mockResolvedValue({ success: true });
        model.getAlternativeVersionId.mockReturnValue(2);
        expect(controller.hasUnsavedEdits()).toBe(true);

        await __capturedHandlers.onRequestSave();

        expect(controller.hasUnsavedEdits()).toBe(false);
    });

    it('reports the version of the text the file holds', async () => {
        celbridge.document.save = vi.fn().mockResolvedValue({ success: true });
        expect(controller.getSavedVersionId()).toBe(1);

        model.getAlternativeVersionId.mockReturnValue(2);
        await __capturedHandlers.onRequestSave();

        expect(controller.getSavedVersionId()).toBe(2);
        expect(controller.getVersionId()).toBe(2);
    });

    it('keeps an edit unsaved when the host fails to write it', async () => {
        celbridge.document.save = vi.fn().mockResolvedValue({ success: false, error: 'Access denied' });
        model.getAlternativeVersionId.mockReturnValue(2);

        await __capturedHandlers.onRequestSave();

        expect(controller.hasUnsavedEdits()).toBe(true);
    });

    it('keeps an edit made during the save unsaved', async () => {
        let finishSave;
        celbridge.document.save = vi.fn(() => new Promise((resolve) => { finishSave = resolve; }));
        model.getAlternativeVersionId.mockReturnValue(2);

        const saving = __capturedHandlers.onRequestSave();
        model.getAlternativeVersionId.mockReturnValue(3);
        finishSave({ success: true });
        await saving;

        expect(controller.hasUnsavedEdits()).toBe(true);
    });

    it('has none once a change on disk replaces the buffer', async () => {
        celbridge.document.load = vi.fn().mockResolvedValue({ content: 'reloaded content' });
        model.getAlternativeVersionId.mockReturnValue(2);

        await __capturedHandlers.onExternalChange();

        expect(controller.hasUnsavedEdits()).toBe(false);
    });
});

describe('EditorController initial content', () => {
    let controller;

    beforeEach(() => {
        for (const key of Object.keys(__capturedHandlers)) {
            delete __capturedHandlers[key];
        }
        installMonacoStub(createMockEditor(createMockModel()));

        controller = new EditorController();
        controller.create(document.createElement('div'));
    });

    it('finishes taking the initial content only once the caller has handled it', async () => {
        let finishHandling;
        const handled = new Promise((resolve) => { finishHandling = resolve; });
        await controller.initializeHost({ onInitialContent: () => handled });

        let isContentTaken = false;
        const taking = __capturedHandlers.onContent('<p>Page</p>', { fileName: 'page.html' })
            .then(() => { isContentTaken = true; });

        await flushMicrotasks();
        expect(isContentTaken).toBe(false);

        finishHandling();
        await taking;
        expect(isContentTaken).toBe(true);
    });
});

describe('EditorController model name', () => {
    let controller;
    let editor;
    let unnamedModel;
    let namedModel;
    let steps;

    beforeEach(() => {
        for (const key of Object.keys(__capturedHandlers)) {
            delete __capturedHandlers[key];
        }

        steps = [];
        unnamedModel = createMockModel();
        unnamedModel.dispose = vi.fn();
        namedModel = createMockModel();

        editor = createMockEditor(unnamedModel);
        editor.setModel = vi.fn((model) => {
            steps.push('setModel');
            editor.getModel = vi.fn(() => model);
        });
        editor.setValue = vi.fn(() => steps.push('setValue'));

        installMonacoStub(editor);
        monaco.Uri = { file: vi.fn((path) => `uri of ${path}`) };
        monaco.editor.createModel = vi.fn(() => namedModel);

        controller = new EditorController();
        controller.create(document.createElement('div'));
    });

    it('names the model by the file\'s URI before the first content arrives', async () => {
        await controller.initializeHost();

        await __capturedHandlers.onContent('let a = 1;', { fileName: 'main.ts', filePath: 'D:\\Projects\\Acme\\main.ts' });

        expect(monaco.Uri.file).toHaveBeenCalledWith('D:\\Projects\\Acme\\main.ts');
        expect(monaco.editor.createModel).toHaveBeenCalledWith('', 'plaintext', 'uri of D:\\Projects\\Acme\\main.ts');
        expect(steps).toEqual(['setModel', 'setValue']);
        expect(unnamedModel.dispose).toHaveBeenCalledTimes(1);
        expect(controller.getModel()).toBe(namedModel);
    });

    it('follows the named model\'s changes and sets its line endings', async () => {
        await controller.initializeHost();

        await __capturedHandlers.onContent('let a = 1;', { fileName: 'main.ts', filePath: '/Projects/Acme/main.ts' });

        expect(namedModel.setEOL).toHaveBeenCalledTimes(1);
        expect(namedModel.onDidChangeContent).toHaveBeenCalledTimes(1);
    });

    it('keeps the editor\'s own model for a document with no file path', async () => {
        await controller.initializeHost();

        await __capturedHandlers.onContent('<p>Page</p>', { fileName: 'page.html' });

        expect(monaco.editor.createModel).not.toHaveBeenCalled();
        expect(controller.getModel()).toBe(unnamedModel);
    });
});

describe('EditorController document name', () => {
    let controller;

    beforeEach(() => {
        for (const key of Object.keys(__capturedHandlers)) {
            delete __capturedHandlers[key];
        }
        installMonacoStub(createMockEditor(createMockModel()));

        controller = new EditorController();
        controller.create(document.createElement('div'));
    });

    it('hands the caller the new metadata when the document is renamed', async () => {
        const onRenamed = vi.fn();
        await controller.initializeHost({ onRenamed });

        const metadata = { resourceKey: 'project:src/app.py', fileName: 'app.py' };
        __capturedHandlers.onRenamed(metadata);

        expect(onRenamed).toHaveBeenCalledWith(metadata);
    });

    it('passes the metadata of an external reload on with the content', async () => {
        const metadata = { resourceKey: 'project:src/app.py', fileName: 'app.py' };
        celbridge.document.load = vi.fn().mockResolvedValue({ content: 'print(1)', metadata });
        const onExternalReloadContent = vi.fn();
        await controller.initializeHost({ onExternalReloadContent });

        await __capturedHandlers.onExternalChange();

        expect(onExternalReloadContent).toHaveBeenCalledWith(expect.any(String), metadata);
    });
});

describe('EditorController.performEdit', () => {
    let model;
    let editor;
    let controller;

    beforeEach(() => {
        model = createMockModel();
        editor = createMockEditor(model);
        installMonacoStub(editor);

        if (!window.matchMedia) {
            window.matchMedia = () => ({
                matches: false,
                addEventListener: () => {},
                removeEventListener: () => {}
            });
        }

        controller = new EditorController();
        controller.create(document.createElement('div'));
    });

    it('runs the matching Monaco clipboard action for copy', () => {
        controller.performEdit('copy');

        expect(editor.focus).toHaveBeenCalled();
        expect(editor.trigger).toHaveBeenCalledWith('celbridge', 'editor.action.clipboardCopyAction', null);
    });

    it('selects the full model range for selectAll', () => {
        controller.performEdit('selectAll');

        expect(editor.setSelection).toHaveBeenCalledWith(model.getFullModelRange());
        expect(editor.trigger).not.toHaveBeenCalled();
    });

    it('ignores an unknown intent', () => {
        controller.performEdit('frobnicate');

        expect(editor.trigger).not.toHaveBeenCalled();
        expect(editor.setSelection).not.toHaveBeenCalled();
    });

    it('leaves the source alone while the preview hides it', () => {
        controller.setHidden(true);

        controller.performEdit('paste');

        expect(editor.trigger).not.toHaveBeenCalled();
    });
});

// Edit verbs go where the keyboard is. When the keyboard is anywhere in the preview, they belong to the
// preview. A key typed in the page reaches the focused control directly, so it is not tested here. Each row
// checks two things. First, whether the editor offers the verbs to the host, which decides the Edit menu and
// macOS Command shortcuts. Second, whether a verb the host sends to this page edits the source.
describe('EditorController edit routing by keyboard location', () => {
    let editor;
    let controller;

    beforeEach(async () => {
        for (const key of Object.keys(__capturedHandlers)) {
            delete __capturedHandlers[key];
        }
        __capturedEditAvailability.length = 0;
        celbridge.isHosted = true;

        editor = createMockEditor(createMockModel());
        installMonacoStub(editor);

        controller = new EditorController();
        controller.create(document.createElement('div'));

        await controller.initializeHost({});
    });

    afterEach(() => {
        celbridge.isHosted = false;
        vi.restoreAllMocks();
    });

    // Stands in for the preview frame as the page's focused element. The argument is the frame's own focused element.
    function previewFrame(frameActiveElement) {
        return {
            tagName: 'IFRAME',
            contentDocument: { activeElement: frameActiveElement }
        };
    }

    const rows = [
        {
            keyboard: 'the source',
            editorHasTextFocus: true,
            pageHasFocus: true,
            activeElement: () => document.createElement('textarea'),
            claimsVerbs: true,
            editsSource: true
        },
        {
            keyboard: 'a field in the preview',
            editorHasTextFocus: false,
            pageHasFocus: true,
            activeElement: () => previewFrame(document.createElement('input')),
            claimsVerbs: false,
            editsSource: false
        },
        {
            keyboard: 'the preview, with nothing in it focused, such as after selecting its text',
            editorHasTextFocus: false,
            pageHasFocus: true,
            activeElement: () => previewFrame(document.createElement('body')),
            claimsVerbs: false,
            editsSource: false
        },
        {
            keyboard: 'the application\'s chrome, after editing the source',
            editorHasTextFocus: false,
            pageHasFocus: false,
            activeElement: () => document.body,
            claimsVerbs: true,
            editsSource: true
        },
        {
            // Only the outcome is checked here. The editor still offers the verbs, as in the row above.
            keyboard: 'the application\'s chrome, after the preview had the keyboard',
            editorHasTextFocus: false,
            pageHasFocus: false,
            activeElement: () => previewFrame(document.createElement('input')),
            claimsVerbs: undefined,
            editsSource: false
        }
    ];

    function placeKeyboard(row) {
        editor.hasTextFocus.mockReturnValue(row.editorHasTextFocus);
        editor.getSelection.mockReturnValue({ isEmpty: () => false });
        vi.spyOn(document, 'hasFocus').mockReturnValue(row.pageHasFocus);
        vi.spyOn(document, 'activeElement', 'get').mockReturnValue(row.activeElement());
    }

    for (const row of rows) {
        if (row.claimsVerbs !== undefined) {
            it(`${row.claimsVerbs ? 'offers' : 'does not offer'} the verbs to the source with the keyboard in ${row.keyboard}`, () => {
                placeKeyboard(row);

                document.dispatchEvent(new Event('focusin'));

                const report = __capturedEditAvailability.at(-1);
                if (row.claimsVerbs) {
                    expect(report).toMatchObject({ canPaste: true, hostMediatedClipboard: true });
                } else {
                    expect(report).toEqual({ canFind: true });
                }
            });
        }

        it(`${row.editsSource ? 'edits' : 'leaves alone'} the source for a routed verb with the keyboard in ${row.keyboard}`, () => {
            placeKeyboard(row);

            controller.performEdit('paste');

            if (row.editsSource) {
                expect(editor.trigger).toHaveBeenCalledWith('celbridge', 'editor.action.clipboardPasteAction', null);
            } else {
                expect(editor.trigger).not.toHaveBeenCalled();
                expect(editor.focus).not.toHaveBeenCalled();
            }
        });
    }
});

describe('EditorController.scrollToPercentage', () => {
    let editor;
    let controller;

    beforeEach(() => {
        editor = createMockEditor(createMockModel());
        installMonacoStub(editor);

        controller = new EditorController();
        controller.create(document.createElement('div'));
    });

    function raiseLayoutChange() {
        for (const [listener] of editor.onDidLayoutChange.mock.calls) {
            listener();
        }
    }

    it('measures the editor before working out the scroll', () => {
        controller.scrollToPercentage(0.5);

        expect(editor.layout).toHaveBeenCalled();
        expect(editor.layout.mock.invocationCallOrder[0])
            .toBeLessThan(editor.getLayoutInfo.mock.invocationCallOrder[0]);
        // The content is 2400 pixels and the editor 400, so the scroll range is 2000. Half of that is 1000.
        expect(editor.setScrollTop).toHaveBeenCalledWith(1000);
    });

    it('waits for a real layout while the editor is collapsed', () => {
        // A collapsed editor is a few pixels wide, so word wrap makes the content far too tall.
        editor.getLayoutInfo.mockReturnValue({ width: 5, height: 5 });
        editor.getContentHeight.mockReturnValue(180000);

        controller.scrollToPercentage(0.5);

        expect(editor.setScrollTop).not.toHaveBeenCalled();

        editor.getLayoutInfo.mockReturnValue({ width: 600, height: 400 });
        editor.getContentHeight.mockReturnValue(2400);
        raiseLayoutChange();

        expect(editor.setScrollTop).toHaveBeenCalledTimes(1);
        expect(editor.setScrollTop).toHaveBeenCalledWith(1000);
    });

    it('applies a waiting scroll once only', () => {
        editor.getLayoutInfo.mockReturnValue({ width: 5, height: 5 });
        controller.scrollToPercentage(0.5);

        editor.getLayoutInfo.mockReturnValue({ width: 600, height: 400 });
        raiseLayoutChange();
        raiseLayoutChange();

        expect(editor.setScrollTop).toHaveBeenCalledTimes(1);
    });

    it('drops a waiting scroll when the editor is scrolled to a line first', () => {
        editor.getLayoutInfo.mockReturnValue({ width: 5, height: 5 });
        controller.scrollToPercentage(0.5);

        controller.scrollToSourceLine(1);
        editor.setScrollTop.mockClear();

        editor.getLayoutInfo.mockReturnValue({ width: 600, height: 400 });
        raiseLayoutChange();

        expect(editor.setScrollTop).not.toHaveBeenCalled();
    });
});

describe('EditorController.focusIfVacant', () => {
    let editor;
    let controller;

    beforeEach(() => {
        editor = createMockEditor(createMockModel());
        installMonacoStub(editor);

        if (!window.matchMedia) {
            window.matchMedia = () => ({
                matches: false,
                addEventListener: () => {},
                removeEventListener: () => {}
            });
        }

        controller = new EditorController();
        controller.create(document.createElement('div'));
    });

    it('puts the keyboard in the editor text when nothing in the page holds it', () => {
        controller.focusIfVacant();

        expect(editor.focus).toHaveBeenCalledTimes(1);
    });

    it('leaves the keyboard with an element the page has focused', () => {
        const findInput = document.createElement('input');
        document.body.appendChild(findInput);
        findInput.focus();

        controller.focusIfVacant();

        expect(editor.focus).not.toHaveBeenCalled();

        findInput.remove();
    });

    it('leaves the keyboard alone while the preview hides the editor', () => {
        controller.setHidden(true);

        controller.focusIfVacant();

        expect(editor.focus).not.toHaveBeenCalled();
    });
});

describe('EditorController edit availability', () => {
    let model;
    let editor;
    let controller;

    beforeEach(async () => {
        for (const key of Object.keys(__capturedHandlers)) {
            delete __capturedHandlers[key];
        }
        __capturedEditAvailability.length = 0;
        celbridge.isHosted = true;

        model = createMockModel();
        editor = createMockEditor(model);
        installMonacoStub(editor);

        controller = new EditorController();
        controller.create(document.createElement('div'));

        await controller.initializeHost({});
    });

    afterEach(() => {
        celbridge.isHosted = false;
    });

    function reportedAvailability() {
        return __capturedEditAvailability.at(-1);
    }

    it('withholds the mutating verbs while the document is read-only', () => {
        __capturedHandlers.onViewStateChanged({ writable: 'ReadOnlyAttribute' });

        expect(reportedAvailability()).toMatchObject({
            canCut: false,
            canPaste: false,
            canUndo: false,
            canRedo: false,
            canIndent: false
        });
    });

    it('still offers copy and select all while the document is read-only', () => {
        __capturedHandlers.onViewStateChanged({ writable: 'ReadOnlyAttribute' });

        expect(reportedAvailability()).toMatchObject({
            canCopy: true,
            canSelectAll: true
        });
    });

    it('restores the mutating verbs when the document becomes writable', () => {
        __capturedHandlers.onViewStateChanged({ writable: 'ReadOnlyAttribute' });
        __capturedHandlers.onViewStateChanged({ writable: 'Writable' });

        expect(reportedAvailability()).toMatchObject({
            canCut: true,
            canPaste: true,
            canUndo: true,
            canRedo: true,
            canIndent: true
        });
    });

    it('reports on a writable state change, not only on a selection change', () => {
        const reportCount = __capturedEditAvailability.length;

        __capturedHandlers.onViewStateChanged({ writable: 'ReadOnlyAttribute' });

        expect(__capturedEditAvailability).toHaveLength(reportCount + 1);
    });

    it('reports once initialized, so a document nobody has clicked into still offers its verbs', () => {
        expect(__capturedEditAvailability).toHaveLength(1);
        expect(reportedAvailability()).toMatchObject({ canFind: true });
    });

    it('offers cut with nothing selected, because it takes the cursor line', () => {
        editor.getSelection.mockReturnValue({ isEmpty: () => true });

        __capturedHandlers.onViewStateChanged({ writable: 'Writable' });

        expect(reportedAvailability()).toMatchObject({ canCopy: true, canCut: true });
    });

    it('claims no edit verb while one of the page\'s own text controls holds the keyboard', () => {
        editor.hasTextFocus.mockReturnValue(false);
        const findInput = document.createElement('input');
        document.body.appendChild(findInput);

        findInput.focus();

        // Find is not a verb the platform can route to a text control, and the document still offers one.
        expect(reportedAvailability()).toEqual({ canFind: true });

        findInput.remove();
    });

    it('keeps its claim once the page has lost the keyboard, so a click on the chrome still copies', () => {
        // The page goes on naming the text control it last focused after the keyboard moves to the
        // application's chrome, and the selection the user made is still there to copy.
        editor.hasTextFocus.mockReturnValue(false);
        editor.getSelection.mockReturnValue({ isEmpty: () => false });
        const findInput = document.createElement('input');
        document.body.appendChild(findInput);
        findInput.focus();

        // The keyboard leaves the page for the application's chrome, which the page hears as a focus
        // change with its own last-focused element still named.
        const hasFocus = vi.spyOn(document, 'hasFocus').mockReturnValue(false);
        document.dispatchEvent(new Event('focusin'));

        expect(reportedAvailability()).toMatchObject({
            canCopy: true,
            hostMediatedClipboard: true
        });

        hasFocus.mockRestore();
        findInput.remove();
    });

    it('reports again when the window comes back to the page, so a field it holds keeps the verbs', () => {
        editor.hasTextFocus.mockReturnValue(false);
        const findInput = document.createElement('input');
        document.body.appendChild(findInput);

        // The field takes focus before the page has window focus. The editor claims the verbs.
        const hasFocus = vi.spyOn(document, 'hasFocus').mockReturnValue(false);
        findInput.focus();
        expect(reportedAvailability()).toMatchObject({ hostMediatedClipboard: true });

        hasFocus.mockReturnValue(true);
        window.dispatchEvent(new Event('focus'));

        expect(reportedAvailability()).toEqual({ canFind: true });

        hasFocus.mockRestore();
        findInput.remove();
    });

    it('keeps its claim while a button holds the keyboard, so the menu still copies a selection', () => {
        editor.hasTextFocus.mockReturnValue(false);
        editor.getSelection.mockReturnValue({ isEmpty: () => false });
        const toolbarButton = document.createElement('button');
        document.body.appendChild(toolbarButton);

        toolbarButton.focus();

        expect(reportedAvailability()).toMatchObject({
            canCopy: true,
            hostMediatedClipboard: true
        });

        toolbarButton.remove();
    });

    it('claims no edit verb once the preview has taken the editor off screen', () => {
        editor.hasTextFocus.mockReturnValue(false);

        controller.setHidden(true);

        // The preview runs a find bar of its own, so the host's Find stays on offer.
        expect(reportedAvailability()).toEqual({ canFind: true });
    });

    it('claims the verbs again when the editor comes back on screen', () => {
        editor.hasTextFocus.mockReturnValue(false);
        editor.getSelection.mockReturnValue({ isEmpty: () => false });

        controller.setHidden(true);
        controller.setHidden(false);

        expect(reportedAvailability()).toMatchObject({
            canPaste: true,
            hostMediatedClipboard: true
        });
    });
});

describe('EditorController clipboard text', () => {
    const EOL = '\n';

    function createDocumentModel(lines) {
        const model = createMockModel();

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
    let controller;

    beforeEach(() => {
        model = createDocumentModel(['alpha', 'beta', 'gamma']);
        editor = createMockEditor(model);
        installMonacoStub(editor);

        controller = new EditorController();
        controller.create(document.createElement('div'));
    });

    it('takes the cursor line and its terminator when nothing is selected', () => {
        editor.getSelections.mockReturnValue([at(2, 3)]);

        expect(controller.getSelectedText()).toBe('beta\n');
    });

    it('terminates the last line, which carries no terminator of its own', () => {
        editor.getSelections.mockReturnValue([at(3, 1)]);

        expect(controller.getSelectedText()).toBe('gamma\n');
    });

    it('takes a line once however many cursors sit on it, in document order', () => {
        editor.getSelections.mockReturnValue([at(3, 2), at(1, 1), at(3, 4)]);

        expect(controller.getSelectedText()).toBe('alpha\ngamma\n');
    });

    it('takes the selection, not the line, once anything is selected', () => {
        editor.getSelections.mockReturnValue([at(1, 2, 1, 4)]);

        expect(controller.getSelectedText()).toBe('lp');
    });

    it('removes the whole line when the host clears an empty selection', () => {
        editor.getSelections.mockReturnValue([at(2, 3)]);

        // The host reads the selection before clearing it, which is what fixes the range to clear.
        controller.getSelectedText();
        controller.insertText('');

        expect(editor.executeEdits).toHaveBeenCalledWith('insert', [{
            range: { startLineNumber: 2, startColumn: 1, endLineNumber: 3, endColumn: 1 },
            text: ''
        }], expect.any(Function));
    });

    it('clears what the copy read, not where the caret has since moved', () => {
        editor.getSelections.mockReturnValue([at(2, 3)]);
        controller.getSelectedText();

        // The caret moves while the host's read is in flight.
        editor.getSelections.mockReturnValue([at(3, 1)]);
        controller.insertText('');

        expect(editor.executeEdits).toHaveBeenCalledWith('insert', [{
            range: { startLineNumber: 2, startColumn: 1, endLineNumber: 3, endColumn: 1 },
            text: ''
        }], expect.any(Function));
    });

    it('leaves the line alone when Monaco does not take it either', () => {
        editor.getOption.mockReturnValue(false);
        editor.getSelections.mockReturnValue([at(2, 3)]);

        expect(controller.getSelectedText()).toBe('');
    });

    it('gives each cursor its own clipboard line when the counts match', () => {
        editor.getSelections.mockReturnValue([at(1, 1), at(2, 1)]);

        controller.insertText('one\ntwo');

        expect(editor.executeEdits).toHaveBeenCalledWith('insert', [
            { range: { startLineNumber: 1, startColumn: 1, endLineNumber: 1, endColumn: 1 }, text: 'one' },
            { range: { startLineNumber: 2, startColumn: 1, endLineNumber: 2, endColumn: 1 }, text: 'two' }
        ], expect.any(Function));
    });

    it('gives every cursor the whole text when the counts differ', () => {
        editor.getSelections.mockReturnValue([at(1, 1), at(2, 1)]);

        controller.insertText('one\ntwo\nthree');

        expect(editor.executeEdits.mock.calls[0][1].map(edit => edit.text))
            .toEqual(['one\ntwo\nthree', 'one\ntwo\nthree']);
    });

    it('inserts at the cursor rather than replacing its line', () => {
        editor.getSelections.mockReturnValue([at(2, 3)]);

        controller.insertText('x');

        expect(editor.executeEdits).toHaveBeenCalledWith('insert', [{
            range: { startLineNumber: 2, startColumn: 3, endLineNumber: 2, endColumn: 3 },
            text: 'x'
        }], expect.any(Function));
    });

    it('leaves a caret after the inserted text rather than selecting it', () => {
        editor.getSelections.mockReturnValue([at(1, 1, 1, 5)]);

        controller.insertText('hello');

        const endCursorState = editor.executeEdits.mock.calls[0][2];
        const inserted = { range: { getEndPosition: () => ({ lineNumber: 1, column: 6 }) } };

        expect(endCursorState([inserted])).toEqual([
            { startLineNumber: 1, startColumn: 6, endLineNumber: 1, endColumn: 6 }
        ]);
    });

    it('leaves a caret after every insertion when several cursors are writing', () => {
        editor.getSelections.mockReturnValue([at(1, 1), at(2, 1)]);

        controller.insertText('one\ntwo');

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
