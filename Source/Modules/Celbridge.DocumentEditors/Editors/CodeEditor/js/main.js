// Entry point for the Celbridge code-editor contribution package.
// Creates the Monaco editor, wires up the optional snippet toolbar, and —
// when the document's options opt in — constructs a PreviewPipeline that
// owns the preview pane, view-mode switcher, and source-to-preview sync.
// The same bundle serves the code, markdown and HTML document contributions,
// and the options decide which parts to activate at runtime.

import celbridge from '/assets/celbridge-client/celbridge.js';
import { loadMonaco } from '/assets/celbridge-client/ui/monaco.js';
import { EditorController } from './editor-controller.js';
import { ViewMode } from './view-mode-controller.js';
import { PreviewPipeline } from './preview-pipeline.js';
import { initializeToolbar, pressToolbarReloadButton, setToolbarReadOnly } from './toolbar.js';
import { initializeLanguageMap, getLanguageForFile } from './language-mapper.js';
import { LanguageFeatures } from './language-features.js';
import { log } from './logger.js';

let editorController = null;
let previewPipeline = null;
const languageFeatures = new LanguageFeatures();

// TypeScript diagnostics about files the worker cannot see. Each one reports a module, a referenced file or a
// global's type package as missing.
const unseenProjectFileDiagnostics = [
    2307, 2732, 2792,
    2688, 6053,
    2580, 2581, 2582, 2591, 2592, 2593, 2867, 2868
];

// Monaco's TypeScript worker sees only the open document, never the rest of the project or its tsconfig.json.
// Imports would all show as errors, so the worker ignores the diagnostics that depend on those files.
// Monaco's default module and JSX options reject import() and JSX, so modern values replace them.
function configureTypeScriptChecking() {
    const typescript = monaco.typescript;
    for (const defaults of [typescript.typescriptDefaults, typescript.javascriptDefaults]) {
        defaults.setCompilerOptions({
            ...defaults.getCompilerOptions(),
            module: typescript.ModuleKind.ESNext,
            jsx: typescript.JsxEmit.Preserve
        });
        defaults.setDiagnosticsOptions({
            ...defaults.getDiagnosticsOptions(),
            diagnosticCodesToIgnore: unseenProjectFileDiagnostics
        });
    }
}

function parseOptions() {
    // celbridge.options is populated from the host capability context. Callers must await
    // celbridge.ready() first so the context is resolved (from the injected global on the
    // packaged WinUI head, or over the bridge via host/getContext on the Skia head).
    const raw = celbridge.options || {};
    return {
        previewRendererUrl: resolveRendererUrl(raw.preview_renderer_url),
        initialViewMode: raw.initial_view_mode || ViewMode.Source,
        enableSnippetToolbar: raw.enable_snippet_toolbar === 'true',
        snippetSet: raw.snippet_set || null
    };
}

// The preview renderer ships inside the package and is addressed in the document options as a
// package-root-relative path. Resolve it against the page's own URL so the absolute URL handed to
// import() is correct on every head (the loopback origin or the in-process virtual host), without
// the option needing to name a host. An option that already supplies an absolute URL is preserved.
function resolveRendererUrl(rawUrl) {
    if (!rawUrl) {
        return null;
    }

    return new URL(rawUrl, document.baseURI).href;
}

async function initialize() {
    await loadMonaco();
    configureTypeScriptChecking();

    // Resolve the host capability context before reading celbridge.options. On the Skia head
    // this fetches the context over the bridge (host/getContext). On the packaged WinUI head
    // it resolves immediately from the pre-injected global.
    await celbridge.ready();
    const options = parseOptions();

    log('initialize: start', options);

    const container = document.getElementById('container');

    editorController = new EditorController();
    editorController.create(container, {
        beginFind: () => previewPipeline?.beginFind() ?? false
    });

    if (options.previewRendererUrl) {
        previewPipeline = new PreviewPipeline({
            editorController,
            initialViewMode: options.initialViewMode,
            panes: {
                splitRoot: document.getElementById('split-root'),
                editorPane: document.getElementById('editor-pane'),
                previewPane: document.getElementById('preview-pane'),
                dividerElement: document.getElementById('divider'),
                previewIframe: document.getElementById('preview-iframe')
            },
            onLinkClicked: (href) => {
                if (celbridge.isHosted) {
                    celbridge.input.notifyLinkClicked(href);
                }
            }
        });
    }

    initializeToolbar({
        showViewMode: previewPipeline !== null,
        showSnippets: options.enableSnippetToolbar,
        snippetSet: options.snippetSet,
        viewModeController: previewPipeline?.viewModeController ?? null,
        onReloadPreview: () => previewPipeline?.reload(),
        onInsertSnippet: (text) => editorController.insertText(text)
    });

    await initializeLanguageMap();

    if (!celbridge.isHosted) {
        return;
    }

    // Host-to-editor notification for navigate-to-location. A dedicated
    // `editor/*` namespace keeps it distinct from the generic `document/*`
    // lifecycle (initialize, load, save, state).
    celbridge.onNotification('editor/navigateToLocation', (params) => {
        const p = params ?? {};
        editorController.navigateToLocation(
            p.lineNumber ?? 1,
            p.column ?? 1,
            p.endLineNumber ?? 0,
            p.endColumn ?? 0);
    });

    // Sent when the host gives this document the keyboard. The client handles it first, refocusing whatever
    // had focus when the document last lost the keyboard. The editor takes focus only when that leaves
    // nothing focused, as when the document first opens.
    celbridge.onNotification('input/grantFocus', () => {
        editorController.focusIfVacant();
    });

    // F5 does what the preview's Reload button does, and nothing where the button is hidden or disabled.
    celbridge.input.onReloadKey(() => {
        pressToolbarReloadButton();
    });

    // The host edits an open document through its editor, so the edit joins the document's undo history.
    celbridge.onRequest('editor/applyEdits', (params) => editorController.applyEdits(params?.edits ?? []));

    if (previewPipeline) {
        previewPipeline.attachRenderer(options.previewRendererUrl);
    }

    try {
        await editorController.initializeHost({
            onInitialContent: async (content, metadata) => {
                openLanguage(metadata);

                const previewReady = previewPipeline?.handleInitialContent(content, metadata?.resourceKey);

                // Reveal the editor now that Monaco has the first buffer. Until this point
                // #split-root is opacity:0 so the user never sees the empty pre-content view.
                document.getElementById('split-root').classList.add('is-loaded');

                // The editor reports its content loaded once the preview has the content too.
                await previewReady;
            },
            onExternalReloadContent: (content, metadata) => {
                setLanguageForFile(metadata?.fileName);
                previewPipeline?.handleExternalReload(content, metadata?.resourceKey);
            },
            onRenamed: (metadata) => {
                if (metadata?.fileName) {
                    openLanguage(metadata);
                }
                previewPipeline?.handleRenamed(metadata?.resourceKey);
            },
            onSaved: () => {
                previewPipeline?.handleSaved();
            },
            onRequestState: () => captureState(),
            onRestoreState: (stateJson) => restoreState(stateJson),
            onWritableStateChanged: ({ readOnly }) => {
                // Monaco's readOnly option blocks keyboard input, but the
                // toolbar's mutating affordances (snippet insertion) wrap it
                // and would otherwise sneak edits past the option.
                setToolbarReadOnly(readOnly);
            }
        });
    } catch (ex) {
        console.error('Failed to initialize host connection:', ex);
    }
}

// Gives the document the language of the file's extension, and connects the document to the language server named
// in the host's metadata. A rename or a move can change the extension, the server or both while the document
// stays open.
function openLanguage(metadata) {
    const language = getLanguageForFile(metadata?.fileName || '');

    languageFeatures.open(
        editorController.getModel(),
        language,
        metadata,
        (modelLanguage) => editorController.setLanguage(modelLanguage));
}

// Highlights the source as the language of the file's extension, when the file has a name.
function setLanguageForFile(fileName) {
    if (!fileName) {
        return;
    }

    editorController.setLanguage(getLanguageForFile(fileName));
}

function captureState() {
    if (!editorController) {
        return null;
    }

    const state = {
        editorScrollPercentage: editorController.getScrollPercentage()
    };

    if (previewPipeline) {
        Object.assign(state, previewPipeline.captureState());
    }

    return JSON.stringify(state);
}

function restoreState(stateJson) {
    if (!stateJson || !editorController) {
        return;
    }

    try {
        const state = JSON.parse(stateJson);

        // Restore preview layout (flex share, view mode, preview scroll) first
        // so the editor's scroll percentage is applied against the final layout.
        if (previewPipeline) {
            previewPipeline.restoreState(state);
        }

        if (typeof state.editorScrollPercentage === 'number') {
            editorController.scrollToPercentage(state.editorScrollPercentage);
        }
    } catch (ex) {
        log('restoreState: ignoring corrupt state', ex);
    }
}

initialize();
