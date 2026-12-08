// Owns the Monaco editor instance and its direct behaviour: lifecycle,
// theming, line-endings, content/scroll change listeners, navigation buffering,
// host-driven editor operations (insertText, navigate, scroll), and the
// external-reload state capture/restore flow.
//
// The module expects the global `monaco` AMD namespace to be loaded before
// create() is called.

import celbridge from '/assets/celbridge-client/celbridge.js';
import { ContentLoadedReason } from '/assets/celbridge-client/api/document-api.js';
import { isWindows } from '/assets/celbridge-client/platform.js';
import { defineEditorThemes, getEditorThemeName } from './editor-themes.js';
import { log } from './logger.js';

// The smallest width and height, in pixels, at which the editor counts as laid out. Monaco lays out a
// collapsed editor at 5 by 5.
const minimumScrollableSize = 20;

// The schemes of the links the host opens. The host opens a web address in the system's browser, and a mail
// address in the system's mail app.
const hostLinkSchemes = ['http', 'https', 'mailto'];

export class EditorController {
    #editor = null;
    #containerElement = null;
    #isInitialized = false;
    #isReloadingExternally = false;
    #readOnly = false;
    // The view mode has hidden the editor behind the preview, so nothing here is the user's edit target.
    #isHidden = false;
    // The ranges the last getSelectedText read, so the cut that follows clears exactly those.
    #copiedRanges = null;
    #pendingNavigation = null;
    // The model's alternative version id when the buffer last matched the file. Undo back to that text
    // returns to the same id, so the buffer counts as saved again.
    #savedVersionId = null;
    #onContentChanged = () => {};
    #onScrollChanged = () => {};
    #suppressScrollNotify = false;
    // A restored scroll percentage waiting for the editor's first real layout, or null.
    #pendingScrollPercentage = null;

    create(containerElement) {
        this.#containerElement = containerElement;

        // With fixedOverflowWidgets on, Monaco hosts its context menu in this container, outside the
        // .monaco-editor element. Monaco sets the theme's color variables on .monaco-editor and on every
        // .monaco-component element. So this class gives the menu its background, border and shadow.
        containerElement.classList.add('monaco-component');

        this.#editor = monaco.editor.create(containerElement, {
            language: 'plaintext',
            automaticLayout: true,
            minimap: { autohide: true },
            wordWrap: 'on',
            // Render hovers, suggestions, and the find widget's toggle tooltips on a fixed layer attached to
            // the body rather than inside the editor, so they are not clipped by the container's overflow:hidden
            // when the find widget sits at the top edge.
            fixedOverflowWidgets: true,
            // Colors the semantic tokens from a language server. Monaco's own themes leave them uncolored.
            'semanticHighlighting.enabled': true
        });

        // Monaco creates every later editor inside this one. A peek's editor is one, and it shows a copy of another
        // file's text. Typing there would change only the copy, so these editors are read-only. Monaco reports an
        // editor before the editor's constructor ends, and the option is set once the editor is ready.
        monaco.editor.onDidCreateEditor((editor) => {
            queueMicrotask(() => editor.updateOptions({ readOnly: true }));
        });

        // Monaco opens a link with window.open, and the page's WebView declines every new window.
        monaco.editor.registerLinkOpener({
            open: (uri) => this.#openLink(uri)
        });

        this.#attachModel();
        this.#setupScrollListener();
        this.#setupPendingScrollListener();
        this.#setupThemeListener();
        this.#setupPageZoomListener();
        this.#setupSelectionListener();
    }

    getValue() {
        return this.#editor ? this.#editor.getValue() : '';
    }

    /**
     * The editor's Monaco model, or null before the editor exists.
     */
    getModel() {
        return this.#editor ? this.#editor.getModel() : null;
    }

    layout() {
        if (this.#editor) {
            this.#editor.layout();
        }
    }

    /**
     * Records whether the view mode has taken the editor off screen, and reports edit availability again.
     * A hidden editor claims no edit verb, so one performed while the preview fills the pane acts on the
     * focused control there instead of on source the user cannot see.
     * @param {boolean} hidden
     */
    setHidden(hidden) {
        this.#isHidden = hidden === true;
        this.#notifyEditAvailability();
    }

    /**
     * Puts the keyboard in the editor text when no element in the page holds it. Nothing changes while the
     * view mode has hidden the editor, where typing would edit source the user cannot see.
     */
    focusIfVacant() {
        if (!this.#editor || this.#isHidden) {
            return;
        }

        const activeElement = document.activeElement;
        if (activeElement && activeElement !== document.body) {
            return;
        }

        this.#editor.focus();
    }

    /**
     * Reports edit availability again, for a focus change this page cannot observe itself. Focus moving
     * into the preview iframe raises no event in this document, so the preview reports it.
     */
    refreshEditAvailability() {
        this.#notifyEditAvailability();
    }

    setLanguage(language) {
        if (this.#editor && language) {
            monaco.editor.setModelLanguage(this.#editor.getModel(), language);
        }
    }

    insertText(text) {
        if (!this.#editor) {
            return;
        }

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

        // Leave a caret after each insertion rather than Monaco's default of selecting what was written,
        // so a second paste inserts again instead of replacing what the first one put there. The inverse
        // operations carry where the text actually landed, which the edits themselves cannot say once an
        // earlier one has shifted the document.
        this.#editor.executeEdits('insert', edits, (inverseEditOperations) =>
            inverseEditOperations.map(
                (operation) => monaco.Selection.fromPositions(operation.range.getEndPosition())));
        this.#editor.focus();
    }

    /**
     * Applies edits from the host to the document, as one step in the undo history. Each range refers to the text
     * before any of the edits. Returns false when the editor is read-only.
     * @param {Array<{range: Object, text: string}>} edits - Monaco ranges with their new text.
     * @returns {boolean}
     */
    applyEdits(edits) {
        if (!this.#editor) {
            return false;
        }

        this.#editor.pushUndoStop();
        const applied = this.#editor.executeEdits('celbridge-host', edits);
        this.#editor.pushUndoStop();

        return applied;
    }

    // The selection as text, which the host fetches for copy and cut. Every selection contributes, because
    // the host's cut is get-then-clear and insertText writes to all of them.
    getSelectedText() {
        if (!this.#editor) {
            return '';
        }

        const model = this.#editor.getModel();
        const selections = this.#editor.getSelections();
        if (!model || !selections) {
            return '';
        }

        const eol = model.getEOL();

        // The cut's clear step removes exactly these, so a caret moved during the round trip cannot make
        // the cut delete a line it never copied.
        const lineRanges = this.#cursorLineRanges();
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

    // Cut and copy with nothing selected act on the cursor's whole line, matching Monaco's
    // emptySelectionClipboard behaviour. Null means some selection has content, so it is the target instead.
    #cursorLineRanges() {
        const model = this.#editor.getModel();
        const selections = this.#editor.getSelections();
        if (!model || !selections || selections.length === 0) {
            return null;
        }

        if (selections.some(selection => !selection.isEmpty())) {
            return null;
        }

        // Monaco's Copy still runs its own empty-selection rule, so read the option it obeys rather than
        // assuming it, and the two stay in step.
        if (!this.#editor.getOption(monaco.editor.EditorOption.emptySelectionClipboard)) {
            return null;
        }

        const lastLine = model.getLineCount();

        return [...new Set(selections.map(selection => selection.startLineNumber))]
            .sort((a, b) => a - b)
            .map(lineNumber => lineNumber < lastLine
                // Take the line terminator too, so a cut removes the line rather than emptying it.
                ? { startLineNumber: lineNumber, startColumn: 1, endLineNumber: lineNumber + 1, endColumn: 1 }
                : {
                    startLineNumber: lineNumber,
                    startColumn: 1,
                    endLineNumber: lineNumber,
                    endColumn: model.getLineMaxColumn(lineNumber)
                });
    }

    // Runs one of Monaco's own edit commands in response to a host edit intent (e.g. a host menu or
    // shortcut). The outcome equals Monaco handling the keystroke itself. We never reimplement the command.
    performEdit(intent) {
        if (!this.#editor) {
            return;
        }

        // When the preview has the keyboard, edit verbs belong to the preview. The same applies when the
        // preview hides the editor. The verb does nothing here rather than change the source.
        if (this.#isHidden ||
            document.activeElement?.tagName === 'IFRAME') {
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

    // Opens Monaco's own find widget, the same one Command+F opens, so the host's Find menu item and the
    // shortcut reach one find.
    beginFind() {
        if (!this.#editor) {
            return false;
        }

        this.#editor.focus();
        this.#editor.trigger('celbridge', 'actions.find', null);

        return true;
    }

    scrollToPercentage(percentage) {
        if (!this.#editor) {
            return;
        }

        // A view mode change can resize the pane before Monaco notices. Word wrap makes the content height
        // depend on the width. Measuring first gives the size the user will see.
        this.#editor.layout();

        // A collapsed editor is a few pixels wide, and word wrap makes its content far too tall. The scroll
        // waits for the first real layout.
        if (!this.#hasUsableLayout()) {
            this.#pendingScrollPercentage = percentage;
            return;
        }

        this.#pendingScrollPercentage = null;
        this.#applyScrollPercentage(percentage);
    }

    #hasUsableLayout() {
        const layoutInfo = this.#editor.getLayoutInfo();

        return layoutInfo.width >= minimumScrollableSize
            && layoutInfo.height >= minimumScrollableSize;
    }

    #applyScrollPercentage(percentage) {
        const clientHeight = this.#editor.getLayoutInfo().height;
        const contentHeight = this.#editor.getContentHeight();
        const maxScroll = contentHeight - clientHeight;
        const scrollTop = maxScroll * Math.max(0, Math.min(1, percentage));

        this.#suppressScrollNotify = true;
        this.#editor.setScrollTop(scrollTop);
        requestAnimationFrame(() => {
            requestAnimationFrame(() => {
                this.#suppressScrollNotify = false;
            });
        });
    }

    /**
     * Scrolls the editor so the given 1-based model line is at the top of the
     * viewport. `fraction` (0-1) nudges the scroll further into the line.
     *
     * Word-wrap-aware: a model line that wraps to N view lines occupies
     * N * lineHeight of scroll range. `getTopForLineNumber(n+1) - getTopForLineNumber(n)`
     * gives that rendered height, so `fraction * renderedHeight` positions
     * accurately inside the wrapped block.
     */
    scrollToSourceLine(line, fraction = 0) {
        if (!this.#editor) {
            return;
        }

        const model = this.#editor.getModel();
        if (!model) {
            return;
        }

        // This scroll replaces any restored scroll that is still waiting.
        this.#pendingScrollPercentage = null;

        const lineCount = model.getLineCount();
        const clampedLine = Math.max(1, Math.min(line | 0, lineCount));
        const lineTop = this.#editor.getTopForLineNumber(clampedLine);
        const renderedHeight = this.#modelLineRenderedHeight(clampedLine, lineCount);
        const offset = Math.max(0, Math.min(1, fraction)) * renderedHeight;

        this.#suppressScrollNotify = true;
        this.#editor.setScrollTop(lineTop + offset);
        requestAnimationFrame(() => {
            requestAnimationFrame(() => {
                this.#suppressScrollNotify = false;
            });
        });
    }

    /**
     * Returns {line, fraction} for the topmost visible *model* line, or null
     * if the editor isn't laid out yet.
     *
     * Word-wrap-aware: locates the model line whose rendered extent brackets
     * the current scrollTop via binary search over `getTopForLineNumber`. A
     * plain `floor(scrollTop / lineHeight)` would return a *view* line index,
     * which treated as a model line overshoots in documents with long wrapped
     * paragraphs.
     */
    getTopSourceLine() {
        if (!this.#editor) {
            return null;
        }

        const model = this.#editor.getModel();
        if (!model) {
            return null;
        }

        const clientHeight = this.#editor.getLayoutInfo().height;
        if (clientHeight === 0) {
            return null;
        }

        const scrollTop = this.#editor.getScrollTop();
        const lineCount = model.getLineCount();

        // Binary search for the greatest line whose top <= scrollTop.
        let lo = 1;
        let hi = lineCount;
        while (lo < hi) {
            const mid = (lo + hi + 1) >>> 1;
            const midTop = this.#editor.getTopForLineNumber(mid);
            if (midTop <= scrollTop) {
                lo = mid;
            } else {
                hi = mid - 1;
            }
        }
        const topLine = lo;

        const lineTop = this.#editor.getTopForLineNumber(topLine);
        const renderedHeight = this.#modelLineRenderedHeight(topLine, lineCount);
        const fraction = Math.max(0, Math.min(1, (scrollTop - lineTop) / renderedHeight));

        return { line: topLine, fraction };
    }

    /**
     * Rendered height of a model line, accounting for word wrap. The last
     * model line has no next line to subtract against, so fall back to the
     * editor's configured lineHeight (unwrapped last lines are the common
     * case).
     */
    #modelLineRenderedHeight(lineNumber, lineCount) {
        const lineHeight = this.#editor.getOption(monaco.editor.EditorOption.lineHeight);
        if (lineNumber >= lineCount) {
            return Math.max(1, lineHeight);
        }
        const top = this.#editor.getTopForLineNumber(lineNumber);
        const nextTop = this.#editor.getTopForLineNumber(lineNumber + 1);
        return Math.max(1, nextTop - top);
    }

    getScrollPercentage() {
        if (!this.#editor) {
            return 0;
        }

        const clientHeight = this.#editor.getLayoutInfo().height;
        const contentHeight = this.#editor.getContentHeight();
        const maxScroll = contentHeight - clientHeight;
        if (maxScroll <= 0) {
            return 0;
        }

        return Math.max(0, Math.min(1, this.#editor.getScrollTop() / maxScroll));
    }

    navigateToLocation(lineNumber, column, endLineNumber, endColumn) {
        if (!this.#editor) {
            return;
        }

        // Ensure valid values (Monaco uses 1-based line and column numbers)
        const clampedLine = Math.max(1, lineNumber || 1);
        const clampedColumn = Math.max(1, column || 1);

        if (!this.#isInitialized) {
            // Content has not been loaded yet - buffer this request and replay it after setValue
            this.#pendingNavigation = {
                lineNumber: clampedLine,
                column: clampedColumn,
                endLineNumber,
                endColumn
            };
            return;
        }

        this.#applyNavigation(clampedLine, clampedColumn, endLineNumber, endColumn);
    }

    async applyCustomization(scriptUrl) {
        if (!this.#editor || !scriptUrl) {
            return;
        }

        try {
            // The customize script should export an activate(monaco, editor, container, celbridge) function.
            const module = await import(scriptUrl);
            if (typeof module.activate === 'function') {
                module.activate(monaco, this.#editor, this.#containerElement, celbridge);
            } else {
                console.warn('Customization script does not export an activate function:', scriptUrl);
            }
        } catch (ex) {
            console.error('Customization script does not export an activate function:', scriptUrl, ex);
        }
    }

    /**
     * Initialize the host connection, load content, and register handlers.
     * notifyContentLoaded() is called automatically after this completes.
     * The `onInitialContent` callback may return a promise, and the content is reported loaded once it settles.
     * The `onExternalReloadContent` callback receives the reloaded content and the document's metadata.
     * The `onRenamed` callback receives the document's new metadata after a rename or a move.
     * The `onWritableStateChanged` callback receives `{state, readOnly}`.
     * The `onSaved` callback fires after each successful save.
     */
    async initializeHost({
        onInitialContent,
        onExternalReloadContent,
        onRenamed,
        onSaved,
        onRequestState,
        onRestoreState,
        onWritableStateChanged
    } = {}) {
        log('editor: initializeHost starting');

        // Forwards {state, readOnly} to the caller, not the raw snapshot, so Code Editor consumers can
        // destructure either.
        celbridge.viewState.onChanged((viewState) => {
            const state = viewState.writable;
            if (!state) {
                return;
            }
            const readOnly = state !== 'Writable';
            // Logged so a user-reported "stuck read-only" can be diagnosed from the WebView2 console
            // without re-running with extra instrumentation.
            log('editor: writable state', { state, readOnly });
            this.#readOnly = readOnly;
            this.#editor.updateOptions({ readOnly });
            this.#notifyEditAvailability();
            if (onWritableStateChanged) {
                onWritableStateChanged({ state, readOnly });
            }
        });

        await celbridge.initializeDocument({
            onContent: async (content, metadata) => {
                log('editor: initial content received', { length: content ? content.length : 0 });
                if (metadata?.filePath) {
                    this.#nameModel(metadata.filePath);
                }
                if (content) {
                    this.#editor.setValue(content);
                }
                this.#markSaved();
                if (onInitialContent) {
                    await onInitialContent(content, metadata);
                }
            },
            onRequestSave: async () => {
                // Edits made while the save is in flight are not in the file, so the saved version is the one
                // the content was taken from.
                const versionId = this.getVersionId();
                const content = this.#editor.getValue();
                const result = await celbridge.document.save(content);

                // A failed save leaves the file unchanged, so only a successful save is reported.
                if (!result?.success) {
                    return;
                }

                this.#savedVersionId = versionId;
                if (onSaved) {
                    onSaved();
                }
            },
            onExternalChange: async () => {
                await this.#handleExternalChange(onExternalReloadContent);
            },
            onRenamed: (metadata) => {
                log('editor: renamed', { resourceKey: metadata?.resourceKey });
                if (onRenamed) {
                    onRenamed(metadata);
                }
            },
            onRequestState,
            onRestoreState
        });

        this.#isInitialized = true;
        log('editor: initializeHost complete');

        // Report once the host will listen, so a document nobody has clicked into still offers the verbs it
        // can perform. Everything after this is driven by a focus or selection change.
        this.#notifyEditAvailability();

        // Apply any navigation that arrived before content was loaded
        if (this.#pendingNavigation) {
            const nav = this.#pendingNavigation;
            this.#pendingNavigation = null;
            this.#applyNavigation(nav.lineNumber, nav.column, nav.endLineNumber, nav.endColumn);
        }
    }

    onContentChanged(callback) {
        this.#onContentChanged = callback ?? (() => {});
    }

    /**
     * Whether the buffer holds edits the host has not saved yet. The host saves only after the document has
     * gone a second without changing, so edits stay unsaved for as long as they continue.
     */
    hasUnsavedEdits() {
        if (this.#savedVersionId === null) {
            return false;
        }

        return this.getVersionId() !== this.#savedVersionId;
    }

    /**
     * The model's alternative version id. An undo returns it to the value it had before the edit.
     */
    getVersionId() {
        return this.#editor.getModel().getAlternativeVersionId();
    }

    /**
     * The version id of the text the file held when the buffer last matched it, or null before the first
     * content arrives.
     */
    getSavedVersionId() {
        return this.#savedVersionId;
    }

    /**
     * Registers a callback fired on editor scroll changes.
     * Receives `{line, fraction}` for the topmost visible line, or null when
     * the editor has no layout (collapsed preview mode). The callback is
     * throttled to the browser's animation frame and suppressed while the
     * editor is being programmatically scrolled (to avoid echoing scrolls
     * back from the preview).
     */
    onScrollChanged(callback) {
        this.#onScrollChanged = callback ?? (() => {});
    }

    async #handleExternalChange(onExternalReloadContent) {
        // Capture editor state before reload
        const savedScrollTop = this.#editor.getScrollTop();
        const savedPosition = this.#editor.getPosition();
        const savedSelections = this.#editor.getSelections();

        // Suppress content change and scroll notifications during the entire
        // reload cycle, including the deferred state restoration. This prevents
        // setValue() from sending a scroll-position-zero event to the preview.
        this.#isReloadingExternally = true;

        const result = await celbridge.document.load();
        if (result.content !== undefined) {
            // setValue replaces the buffer and clears Monaco's undo history,
            // so Ctrl+Z after an external reload cannot replay a prior edit
            // against the new baseline.
            this.#editor.setValue(result.content);
        }

        // The host drops a pending save when the file changes on disk, so the buffer now matches the file.
        this.#markSaved();

        // Let the caller drive dependent surfaces (e.g. the preview pane)
        // before the content-loaded signal fires.
        if (onExternalReloadContent) {
            onExternalReloadContent(this.#editor.getValue(), result.metadata);
        }

        // Signal to the host that new content has been loaded so consumers can
        // refresh. This must fire outside the rAF chain below: when the Monaco
        // WebView is collapsed (Preview mode), requestAnimationFrame is
        // throttled by the browser and the rAF callbacks don't run until the
        // WebView becomes visible again. The signal is safe to send here.
        celbridge.document.notifyContentLoaded(ContentLoadedReason.ExternalReload);

        // Restore editor state after setValue. One requestAnimationFrame is
        // enough to let Monaco flush its internal view-layout scheduler.
        // setValue itself updates the model synchronously. Keep
        // isReloadingExternally true until restoration is complete.
        // Note: this callback is throttled when Monaco is collapsed, but that's
        // fine because the state it restores is only visible when shown.
        requestAnimationFrame(() => {
            try {
                this.#restoreEditorState({
                    scrollTop: savedScrollTop,
                    position: savedPosition,
                    selections: savedSelections
                });
            } catch (err) {
                // Defensive: if anything unexpected throws, we still need the
                // flag reset below to run so future edits aren't silently dropped.
                console.error('[monaco] External-reload state restore failed:', err);
            }

            this.#isReloadingExternally = false;
        });
    }

    #restoreEditorState({ scrollTop, position, selections }) {
        const model = this.#editor.getModel();

        // Restore selections, clamping each end against the new document bounds.
        // Use Monaco's ISelection shape (selectionStart*/position*) rather than
        // the IRange shape — setSelections requires ISelection fields or it
        // throws. model.validatePosition handles clamping to valid ranges.
        if (selections && selections.length > 0) {
            const clampedSelections = selections.map(selection => {
                const anchor = model.validatePosition({
                    lineNumber: selection.selectionStartLineNumber,
                    column: selection.selectionStartColumn
                });
                const cursor = model.validatePosition({
                    lineNumber: selection.positionLineNumber,
                    column: selection.positionColumn
                });
                return {
                    selectionStartLineNumber: anchor.lineNumber,
                    selectionStartColumn: anchor.column,
                    positionLineNumber: cursor.lineNumber,
                    positionColumn: cursor.column
                };
            });
            this.#editor.setSelections(clampedSelections);
        } else if (position) {
            const clamped = model.validatePosition({
                lineNumber: position.lineNumber,
                column: position.column
            });
            this.#editor.setPosition(clamped);
        }

        this.#editor.setScrollTop(scrollTop);
    }

    #applyNavigation(lineNumber, column, endLineNumber, endColumn) {
        // Use a requestAnimationFrame to let Monaco flush any pending view
        // layout after a preceding setValue() so the line/column we navigate
        // to resolves against the committed state.
        requestAnimationFrame(() => {
            if (endLineNumber > 0) {
                // Select the matched text range (supports both single-line and multi-line selections)
                this.#editor.setSelection({
                    startLineNumber: lineNumber,
                    startColumn: column,
                    endLineNumber: endLineNumber,
                    endColumn: endColumn
                });
            } else {
                // No range provided - just position the cursor
                this.#editor.setPosition({ lineNumber: lineNumber, column: column });
            }

            // Reveal the line in the center of the editor viewport. This replaces any restored scroll that
            // is still waiting.
            this.#pendingScrollPercentage = null;
            this.#editor.revealLineInCenter(lineNumber);

            // Focus the editor to make the cursor visible
            this.#editor.focus();
        });
    }

    #markSaved() {
        this.#savedVersionId = this.getVersionId();
    }

    // Replaces the editor's empty model with one named by the file's URI, which is how a language server names
    // the document. A model's URI is fixed, so the model keeps this name when the file is renamed.
    #nameModel(filePath) {
        const unnamedModel = this.#editor.getModel();
        const model = monaco.editor.createModel('', 'plaintext', monaco.Uri.file(filePath));

        this.#editor.setModel(model);
        unnamedModel?.dispose();
        this.#attachModel();
    }

    // Sends a web or mail link to the host, and returns true. Monaco handles every other link, and every link in a
    // page outside the host. The scheme is compared in lower case, since Monaco keeps a scheme's case as written. The
    // URI keeps the link's own spelling, since Monaco's encoding would change a mail address's @ to %40.
    #openLink(uri) {
        if (!celbridge.isHosted
            || !hostLinkSchemes.includes(uri.scheme.toLowerCase())) {
            return false;
        }

        celbridge.input.notifyLinkClicked(uri.toString(true));

        return true;
    }

    #attachModel() {
        this.#setupLineEndings();
        this.#setupContentChangeListener();
    }

    #shouldNotifyHost() {
        return celbridge.isHosted &&
            this.#isInitialized &&
            !this.#isReloadingExternally;
    }

    #setupLineEndings() {
        const model = this.#editor.getModel();
        model.setEOL(isWindows()
            ? monaco.editor.EndOfLineSequence.CRLF
            : monaco.editor.EndOfLineSequence.LF
        );
    }

    #setupContentChangeListener() {
        this.#editor.getModel().onDidChangeContent(() => {
            if (this.#shouldNotifyHost()) {
                celbridge.document.notifyChanged();
            }

            // Fire unconditionally so the preview stays in sync with in-flight
            // edits. The gating above is only for host-direction notifications.
            this.#onContentChanged();
        });
    }

    #setupSelectionListener() {
        // Report edit availability to the host whenever the selection or focus changes.
        // Paste/undo/redo are offered whenever the editor is writable and no-op when there is nothing to do.
        this.#editor.onDidChangeCursorSelection(() => this.#notifyEditAvailability());
        this.#editor.onDidFocusEditorText(() => {
            this.#logCaretChange('the editor took the caret');
            this.#notifyEditAvailability();
        });
        this.#editor.onDidBlurEditorText(() => {
            this.#logCaretChange('the editor lost the caret');
            this.#notifyEditAvailability();
        });

        // Monaco raises nothing for the keyboard moving to a control outside the editor, so the page's own
        // focus changes drive the report as well.
        document.addEventListener('focusin', () => this.#notifyEditAvailability());

        // A report made while the page has no window focus gives the verbs to the editor. Report again when
        // focus comes back, so the verbs go to whatever the page has focused.
        window.addEventListener('focus', () => this.#notifyEditAvailability());
    }

    // Logs the caret moving into or out of the editor text. The page's own focus lines say only that the window
    // took the keyboard, and an editor without the caret reports that too. Tracing a key that went astray needs
    // both kinds of line.
    #logCaretChange(message) {
        if (celbridge.isHosted) {
            celbridge.log.debug(message);
        }
    }

    // Whether an edit verb belongs to the platform rather than the host: the keyboard is in one of the
    // page's own text controls (the find widget, or the preview's find bar inside its iframe), or the
    // editor is off screen, where a verb would act on text the user cannot see.
    #platformOwnsEditing() {
        if (this.#editor.hasTextFocus()) {
            return false;
        }

        if (this.#isHidden) {
            return true;
        }

        // A page goes on naming the element it last focused after the window's keyboard moves to the
        // application's chrome, so the answer below means nothing until the page holds the keyboard again.
        // The selection the user made is still there, and the verbs that act on it are still the host's.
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

    #notifyEditAvailability() {
        if (!this.#shouldNotifyHost()) {
            return;
        }

        // Claiming nothing leaves the verb to the platform, which edits the focused field itself. Find is
        // the exception: the platform has no find to route to, and this document always has one.
        if (this.#platformOwnsEditing()) {
            celbridge.input.notifyEditAvailability({ canFind: true });
            return;
        }

        const selection = this.#editor.getSelection();
        const hasSelection = selection !== null && !selection.isEmpty();

        // With nothing selected the clipboard verbs take the cursor's line, so they stay available.
        const canUseClipboard = hasSelection || this.#editor.hasTextFocus();
        const canMutate = !this.#readOnly;

        celbridge.input.notifyEditAvailability({
            canCopy: canUseClipboard,
            canCut: canUseClipboard && canMutate,
            canPaste: canMutate,
            canSelectAll: true,
            canUndo: canMutate,
            canRedo: canMutate,
            // Only claim Tab while the editor text has focus, so Tab still moves between the fields of the
            // find widget or any other control hosted in the same WebView.
            canIndent: this.#editor.hasTextFocus() && canMutate,
            hostMediatedClipboard: true,
            canFind: true
        });
    }

    // A restored scroll can arrive while the editor is collapsed. It is applied at the first real layout.
    #setupPendingScrollListener() {
        this.#editor.onDidLayoutChange(() => {
            if (this.#pendingScrollPercentage === null ||
                !this.#hasUsableLayout()) {
                return;
            }

            const percentage = this.#pendingScrollPercentage;
            this.#pendingScrollPercentage = null;
            this.#applyScrollPercentage(percentage);
        });
    }

    #setupScrollListener() {
        // Dispatch scroll events on an rAF so fast scrolling coalesces into
        // one sync per frame. Skip dispatch when Monaco is collapsed (Preview
        // mode) because the layout reports scrollTop=0 while invisible.
        let scrollFramePending = false;

        this.#editor.onDidScrollChange(() => {
            if (!this.#shouldNotifyHost() || this.#suppressScrollNotify) {
                return;
            }

            if (scrollFramePending) {
                return;
            }
            scrollFramePending = true;

            requestAnimationFrame(() => {
                scrollFramePending = false;

                if (this.#suppressScrollNotify) {
                    return;
                }

                const target = this.getTopSourceLine();
                if (target !== null) {
                    this.#onScrollChanged(target);
                }
            });
        });
    }

    #setupThemeListener() {
        // Sets the editor's theme from the celbridge client's effective theme: a host override, or the OS
        // theme for the System setting. The client mirrors the theme onto html[data-theme] for the editor's
        // and the preview's CSS. The OS's prefers-color-scheme ignores an in-app override, so the page never
        // reads it.
        defineEditorThemes();

        const applyMonacoTheme = (theme) => {
            monaco.editor.setTheme(getEditorThemeName(theme));
        };

        applyMonacoTheme(celbridge.appState.current.theme);
        celbridge.appState.onChanged((appState) => applyMonacoTheme(appState.theme));
    }

    #setupPageZoomListener() {
        // Monaco maps a click to a column with character widths it measured when the editor was created. A change
        // of the page zoom can make those widths wrong, so they are measured again each time the page zoom changes.
        // The listener starts here, with the editor, so it also sees a change while the rest of the page loads.
        let pageZoom = celbridge.view.pageZoom;
        celbridge.view.onChanged(() => {
            if (celbridge.view.pageZoom !== pageZoom) {
                pageZoom = celbridge.view.pageZoom;
                monaco.editor.remeasureFonts();
            }
        });
    }
}
