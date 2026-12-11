// Note editor entry point
// TipTap-based rich text editor using native JSON storage format

import { Editor, StarterKit, Link, Placeholder, TaskList, TaskItem, CellSelection } from '../lib/tiptap.js';
import { t } from '/assets/celbridge-client/localization.js';
import celbridge from '/assets/celbridge-client/celbridge.js';
import { ContentLoadedReason, projectUrl } from '/assets/celbridge-client/api/document-api.js';

import { createImageExtension, init as initImagePopover, toggleImage } from './note-image-popover.js';
import { init as initLinkPopover, toggleLink } from './note-link-popover.js';
import { createTableExtensions, init as initTablePopover, toggleTable } from './note-table-popover.js';
import { hideAllPopovers } from './popover-utils.js';

// Table clipboard handling: when all cells in a table are selected, copy/cut
// the entire table.

function findTableFromCellSelection(state) {
    const { selection } = state;
    if (!(selection instanceof CellSelection)) return null;

    // Find the table node containing the selection
    const $anchor = selection.$anchorCell;
    for (let depth = $anchor.depth; depth >= 0; depth--) {
        const node = $anchor.node(depth);
        if (node.type.name === 'table') {
            return {
                node,
                pos: $anchor.before(depth),
                depth
            };
        }
    }
    return null;
}

function areAllCellsSelected(state) {
    const { selection } = state;
    if (!(selection instanceof CellSelection)) return false;

    const tableInfo = findTableFromCellSelection(state);
    if (!tableInfo) return false;

    const { node: tableNode } = tableInfo;

    // Count total cells in the table
    let totalCells = 0;
    tableNode.forEach(row => {
        row.forEach(() => {
            totalCells++;
        });
    });

    // Count selected cells
    let selectedCells = 0;
    selection.forEachCell(() => {
        selectedCells++;
    });

    return selectedCells === totalCells && totalCells > 0;
}

function handleTableClipboard(event, isCut, editor) {
    const { state } = editor;

    if (!areAllCellsSelected(state)) {
        return false; // Let default handling proceed
    }

    const tableInfo = findTableFromCellSelection(state);
    if (!tableInfo) return false;

    const { pos } = tableInfo;

    // Select the entire table node, then let default clipboard handling work
    // This converts cell selection to node selection which copies the whole table
    editor.commands.setNodeSelection(pos);

    // For cut, we need to delete after the copy completes
    if (isCut) {
        // Use setTimeout to let the copy happen first, then delete
        setTimeout(() => {
            editor.commands.deleteSelection();
        }, 0);
    }

    // Return false to let the default copy/cut proceed with the new node selection
    return false;
}

// DOM elements
const toolbarEl = document.getElementById('toolbar');
const editorEl = document.getElementById('editor');
const editorWrapperEl = document.getElementById('editor-wrapper');
const tocPanel = document.getElementById('toc-panel');
const tocList = document.getElementById('toc-list');
const tocEmpty = document.getElementById('toc-empty');

// State
let changeTimer = null;
const CHANGE_DEBOUNCE_MS = 300;
let projectBaseUrl = '';
let documentBaseUrl = '';
let isReadOnly = false;

// Toolbar actions that don't mutate the document (and so stay enabled in
// read-only mode). The TOC toggles a UI panel, undo/redo run editor commands
// that no-op against a read-only buffer but are conceptually mutating so they
// dim with the rest.
const NON_MUTATING_TOOLBAR_ACTIONS = new Set(['toc']);

// Get the client instance
const client = celbridge;

// Resource key resolution for images
function resolveImageSrc(src) {
    if (!src) return src;
    if (/^https?:\/\//i.test(src) || src.startsWith('data:')) return src;
    // '/' prefix means project-root-relative path
    if (src.startsWith('/') && projectBaseUrl) {
        return projectBaseUrl + src.substring(1);
    }
    // Otherwise resolve relative to document
    if (documentBaseUrl) return documentBaseUrl + src;
    return src;
}

function unresolveImageSrc(resolvedSrc) {
    if (!resolvedSrc) return resolvedSrc;
    if (documentBaseUrl && resolvedSrc.startsWith(documentBaseUrl)) {
        return resolvedSrc.substring(documentBaseUrl.length);
    }
    return resolvedSrc;
}

// Shared context object for popover modules
const ctx = {
    editor: null,
    client,
    resolveImageSrc,
    unresolveImageSrc,
};

// Create the Image extension before editor init (needs ctx for toolbar references)
const imageExtension = createImageExtension(ctx);

// Create the Table extensions
const tableExtensions = createTableExtensions();

// Create the TipTap editor
// Note: We don't use the Markdown extension since we're using JSON storage
const editor = new Editor({
    element: editorEl,
    editorProps: {
        attributes: {
            class: 'tiptap',
        },
        handleDOMEvents: {
            click: (view, event) => {
                if (event.target.closest('a')) {
                    event.preventDefault();
                }
                return false;
            },
            copy: (view, event) => {
                // ctx.editor is set after editor creation, so use it from closure
                if (ctx.editor) {
                    return handleTableClipboard(event, false, ctx.editor);
                }
                return false;
            },
            cut: (view, event) => {
                if (ctx.editor) {
                    return handleTableClipboard(event, true, ctx.editor);
                }
                return false;
            },
        },
    },
    extensions: [
        StarterKit.configure({
            // Disable Link in StarterKit to avoid duplicate with our custom Link configuration
            link: false,
        }),
        // Note: We do NOT include Markdown extension - using native JSON format
        Link.configure({
            openOnClick: false,
            autolink: true,
            HTMLAttributes: {
                target: null,
                rel: 'noopener noreferrer nofollow',
            },
            // Allow relative paths (which don't have a protocol) in addition to standard URLs
            isAllowedUri: (url, ctx) => {
                // Allow relative paths (no protocol/colon, or starts with ./ or ../)
                if (!url.includes(':') || url.startsWith('./') || url.startsWith('../')) {
                    return true;
                }
                // For URLs with protocols, use the default validation
                return ctx.defaultValidate(url);
            },
        }),
        Placeholder.configure({
            placeholder: 'Start writing...',
        }),
        TaskList,
        TaskItem.configure({
            nested: true,
        }),
        imageExtension,
        ...tableExtensions,
    ],
    content: '',
    onUpdate: ({ transaction }) => {
        // Guard against TipTap firing onUpdate without an actual content
        // change. setEditable() emits update by default with a no-op
        // transaction, which would otherwise mark the buffer modified and
        // trigger an auto-save — and on a file that was just flipped to
        // read-only, that save would strip the attribute and clobber the
        // user's read-only choice. We also pass emitUpdate=false from
        // applyReadOnlyState, but the docChanged check is the durable
        // guarantee.
        if (!transaction?.docChanged) {
            return;
        }
        // Every edit changes what undo and redo can do, so report ahead of the debounce.
        reportEditAvailability();
        // Debounce change notifications
        if (changeTimer) clearTimeout(changeTimer);
        changeTimer = setTimeout(() => {
            client.document.notifyChanged();
        }, CHANGE_DEBOUNCE_MS);
    },
    onFocus: () => reportEditAvailability(),
});

// Store editor in context for modules
ctx.editor = editor;

// The editor uses Tab to indent list items and to move between table cells, and ignores it elsewhere. An ignored
// Tab would let the browser move the keyboard out of the page into the app's own controls. The editor's handlers
// run first, so this only cancels a Tab they didn't use.
editorEl.addEventListener('keydown', (event) => {
    if (event.key === 'Tab' && !event.defaultPrevented) {
        event.preventDefault();
    }
});

// Initialize popover modules
initImagePopover(ctx);
initLinkPopover(ctx);
initTablePopover(ctx);

// Main toolbar separator logic
function updateToolbarSeparators() {
    const children = Array.from(toolbarEl.children);

    // First, show all separators
    children.forEach(child => {
        if (child.classList.contains('cel-toolbar-separator')) {
            child.hidden = false;
        }
    });

    // Get only currently visible elements (groups may be hidden)
    const visibleChildren = children.filter(child => child.offsetParent !== null);

    // Hide separators that are at the start, end, or next to other separators
    visibleChildren.forEach((child, index) => {
        if (!child.classList.contains('cel-toolbar-separator')) return;

        const isFirst = index === 0;
        const isLast = index === visibleChildren.length - 1;
        const prevIsSeparator = index > 0 && visibleChildren[index - 1].classList.contains('cel-toolbar-separator');
        const nextIsSeparator = index < visibleChildren.length - 1 && visibleChildren[index + 1].classList.contains('cel-toolbar-separator');

        if (isFirst || isLast || prevIsSeparator || nextIsSeparator) {
            child.hidden = true;
        }
    });
}

// Main toolbar state updates
function updateToolbar() {
    toolbarEl.querySelectorAll('.cel-icon-button[data-action]').forEach(btn => {
        const action = btn.dataset.action;
        let isActive;

        switch (action) {
            case 'bold': isActive = editor.isActive('bold'); break;
            case 'italic': isActive = editor.isActive('italic'); break;
            case 'strike': isActive = editor.isActive('strike'); break;
            case 'code': isActive = editor.isActive('code'); break;
            case 'heading1': isActive = editor.isActive('heading', { level: 1 }); break;
            case 'heading2': isActive = editor.isActive('heading', { level: 2 }); break;
            case 'heading3': isActive = editor.isActive('heading', { level: 3 }); break;
            case 'paragraph': isActive = editor.isActive('paragraph'); break;
            case 'bulletList': isActive = editor.isActive('bulletList'); break;
            case 'orderedList': isActive = editor.isActive('orderedList'); break;
            case 'taskList': isActive = editor.isActive('taskList'); break;
            case 'blockquote': isActive = editor.isActive('blockquote'); break;
            case 'codeBlock': isActive = editor.isActive('codeBlock'); break;
            case 'link': isActive = editor.isActive('link'); break;
            case 'image': isActive = editor.state.selection.node?.type.name === 'image'; break;
            case 'table': isActive = editor.isActive('table'); break;
            case 'toc': isActive = tocPanel.classList.contains('visible'); break;
            default: return;
        }

        btn.setAttribute('aria-pressed', String(isActive));
    });

    updateToolbarSeparators();
}

// Table of Contents
let tocUpdatePending = false;

function collectHeadings() {
    const headings = [];
    editor.state.doc.descendants((node, pos) => {
        if (node.type.name === 'heading') {
            headings.push({
                level: node.attrs.level,
                text: node.textContent,
                pos: pos,
            });
        }
    });
    return headings;
}

function scheduleTocUpdate() {
    if (!tocPanel.classList.contains('visible') || tocUpdatePending) return;
    tocUpdatePending = true;
    requestAnimationFrame(() => {
        tocUpdatePending = false;
        updateToc();
    });
}

function updateToc() {
    if (!tocPanel.classList.contains('visible')) return;

    const headings = collectHeadings();

    tocList.innerHTML = '';
    tocEmpty.classList.toggle('visible', headings.length === 0);

    headings.forEach((h) => {
        const btn = document.createElement('button');
        btn.className = 'toc-item';
        btn.dataset.level = h.level;
        btn.textContent = h.text || '(empty heading)';
        btn.title = h.text || '(empty heading)';
        btn.addEventListener('click', () => {
            editor.chain().focus().setTextSelection(h.pos + 1).run();
            const domPos = editor.view.domAtPos(h.pos + 1);
            const el = domPos.node.nodeType === 1 ? domPos.node : domPos.node.parentElement;
            if (el) {
                el.scrollIntoView({ behavior: 'smooth', block: 'start' });
            }
        });
        tocList.appendChild(btn);
    });

    highlightActiveTocItem();
}

function highlightActiveTocItem() {
    if (!tocPanel.classList.contains('visible')) return;

    const { from } = editor.state.selection;
    const items = tocList.querySelectorAll('.toc-item');
    let activeIndex = -1;

    const headings = collectHeadings();
    for (let i = headings.length - 1; i >= 0; i--) {
        if (from >= headings[i].pos) {
            activeIndex = i;
            break;
        }
    }

    items.forEach((item, idx) => {
        item.classList.toggle('active', idx === activeIndex);
    });
}

function toggleToc() {
    tocPanel.classList.toggle('visible');
    if (tocPanel.classList.contains('visible')) {
        updateToc();
    }
    updateToolbar();
}

document.getElementById('toc-close').addEventListener('click', () => {
    toggleToc();
});

// Applies the document's writable state to the TipTap editor and the
// toolbar. TipTap's setEditable disables typing, paste, and drop on the
// content surface. The toolbar handler short-circuits separately so the
// mutating buttons can't smuggle commands past the editable flag. Open
// mutating popovers are dismissed so a previously-spawned link/image/table
// editor doesn't strand over a now-read-only document.
function applyReadOnlyState(readOnly) {
    isReadOnly = readOnly === true;
    if (editor && typeof editor.setEditable === 'function') {
        // Pass emitUpdate=false so TipTap doesn't fire a no-op update event
        // that the onUpdate handler would misread as "the user typed
        // something" and use to schedule notifyChanged. Without this,
        // toggling read-only externally would round-trip through a save and
        // overwrite the user's read-only attribute on disk.
        editor.setEditable(!isReadOnly, false);
    }
    toolbarEl.querySelectorAll('.cel-icon-button[data-action]').forEach(btn => {
        const action = btn.dataset.action;
        if (NON_MUTATING_TOOLBAR_ACTIONS.has(action)) {
            return;
        }
        btn.disabled = isReadOnly;
    });
    if (isReadOnly) {
        hideAllPopovers();
    }

    reportEditAvailability();
}

// Reports which edit verbs the host Edit menu should offer. Cut, copy and paste stay with the platform,
// whose clipboard carries the note's formatting where the host's plain text would flatten it.
function reportEditAvailability() {
    // The read-only handler can run before the editor view exists.
    if (!editor?.view) {
        return;
    }

    client.input.notifyEditAvailability({
        canSelectAll: true,
        canUndo: !isReadOnly && editor.can().undo(),
        canRedo: !isReadOnly && editor.can().redo(),
    });
}

// Main toolbar click handler
toolbarEl.addEventListener('click', (e) => {
    const btn = e.target.closest('.cel-icon-button[data-action]');
    if (!btn) return;

    const action = btn.dataset.action;

    if (isReadOnly && !NON_MUTATING_TOOLBAR_ACTIONS.has(action)) {
        return;
    }

    switch (action) {
        case 'bold': editor.chain().focus().toggleBold().run(); break;
        case 'italic': editor.chain().focus().toggleItalic().run(); break;
        case 'strike': editor.chain().focus().toggleStrike().run(); break;
        case 'code': editor.chain().focus().toggleCode().run(); break;
        case 'heading1': editor.chain().focus().toggleHeading({ level: 1 }).run(); break;
        case 'heading2': editor.chain().focus().toggleHeading({ level: 2 }).run(); break;
        case 'heading3': editor.chain().focus().toggleHeading({ level: 3 }).run(); break;
        case 'paragraph': editor.chain().focus().setParagraph().run(); break;
        case 'bulletList': editor.chain().focus().toggleBulletList().run(); break;
        case 'orderedList': editor.chain().focus().toggleOrderedList().run(); break;
        case 'taskList': editor.chain().focus().toggleTaskList().run(); break;
        case 'blockquote': editor.chain().focus().toggleBlockquote().run(); break;
        case 'codeBlock': editor.chain().focus().toggleCodeBlock().run(); break;
        case 'horizontalRule': editor.chain().focus().setHorizontalRule().run(); break;
        case 'link': toggleLink(); break;
        case 'image': toggleImage(); break;
        case 'table': toggleTable(); break;
        case 'toc': toggleToc(); break;
        case 'undo': editor.chain().focus().undo().run(); break;
        case 'redo': editor.chain().focus().redo().run(); break;
    }
});

// Toolbar state listeners
editor.on('selectionUpdate', () => {
    updateToolbar();
    highlightActiveTocItem();
});
editor.on('transaction', ({ transaction }) => {
    updateToolbar();
    if (transaction.docChanged) {
        scheduleTocUpdate();
    }
});

// Theme needs no JS here: the celbridge client mirrors the effective theme onto html[data-theme],
// which note.css keys off.

// Initialize the client and load content
async function initializeEditor() {
    try {
        // Enable debug logging during development
        // client.setLogLevel('debug');

        await client.initializeDocument({
            onContent: async (content, metadata) => {
                // Set base URLs for resolving relative paths. projectUrl('') yields the project
                // root for the current head (loopback /project/ or the project virtual host).
                projectBaseUrl = projectUrl('');
                const resourceKey = metadata?.resourceKey || '';
                const lastSlash = resourceKey.lastIndexOf('/');
                documentBaseUrl = lastSlash >= 0
                    ? projectUrl(resourceKey.substring(0, lastSlash + 1))
                    : projectBaseUrl;

                // Localization is auto-loaded by celbridge.js during initialize()
                // Update the TipTap placeholder with the localized text
                const placeholderExt = editor.extensionManager.extensions.find(e => e.name === 'placeholder');
                if (placeholderExt) {
                    placeholderExt.options.placeholder = t('Note_NoteEditor_Placeholder');
                    editor.view.dispatch(editor.state.tr);
                }

                // Parse JSON content and load into editor
                let jsonContent = { type: 'doc', content: [{ type: 'paragraph' }] };
                if (content) {
                    try {
                        jsonContent = JSON.parse(content);
                    } catch {
                        console.warn('[Note] Failed to parse content as JSON, using empty document');
                    }
                }
                // Suppress the update event: loading the document is initialization,
                // not a user edit. Without this, the empty-to-loaded transition fires
                // onUpdate with docChanged=true, which schedules notifyChanged and
                // triggers an auto-save attempt before the user has touched anything.
                // For a locked file the policy denies the write and the user sees a
                // bogus "save failed" alert seconds after opening.
                editor.commands.setContent(jsonContent, { emitUpdate: false });

                // Show the editor
                editorWrapperEl.classList.add('visible');
                toolbarEl.hidden = false;
            },
            onRequestSave: async () => {
                const jsonContent = JSON.stringify(editor.getJSON());
                try {
                    await client.document.save(jsonContent);
                } catch (e) {
                    console.error('[Note] Failed to save:', e);
                }
            },
            onExternalChange: async () => {
                // Editor state (scroll, selection) is preserved by the framework via
                // onRequestState / onRestoreState, orchestrated around this handler by
                // ContributionDocumentView. Just load the new content and signal completion.
                try {
                    const { content } = await client.document.load();
                    const jsonContent = content ? JSON.parse(content) : { type: 'doc', content: [{ type: 'paragraph' }] };
                    // emitUpdate=false: an external reload is the disk overwriting the
                    // buffer, not a user edit. Letting it fire onUpdate would queue an
                    // immediate counter-save that races the reload we just took.
                    editor.commands.setContent(jsonContent, { emitUpdate: false });
                } catch (e) {
                    console.error('[Note] Failed to reload content:', e);
                }

                client.document.notifyContentLoaded(ContentLoadedReason.ExternalReload);
            },
            onRequestState: () => {
                return JSON.stringify({
                    scrollTop: editorWrapperEl.scrollTop,
                    selectionFrom: editor.state.selection.from,
                    selectionTo: editor.state.selection.to
                });
            },
            onRestoreState: (stateJson) => {
                try {
                    const state = JSON.parse(stateJson);
                    if (state.selectionFrom !== undefined && state.selectionTo !== undefined) {
                        const maxPos = editor.state.doc.content.size;
                        const from = Math.min(state.selectionFrom, maxPos);
                        const to = Math.min(state.selectionTo, maxPos);
                        editor.commands.setTextSelection({ from, to });
                    }
                    if (state.scrollTop !== undefined) {
                        editorWrapperEl.scrollTop = state.scrollTop;
                    }
                } catch (e) {
                    console.error('[Note] Failed to restore state:', e);
                }
            }
        });
    } catch (e) {
        console.error('[Note] Failed to initialize:', e);
    }
}

// The host routes an edit verb here when the note holds focus.
client.onNotification('input/performEdit', (params) => {
    const command = params?.command;
    if (command === 'selectAll') {
        editor.chain().focus().selectAll().run();
    } else if (command === 'undo') {
        editor.chain().focus().undo().run();
    } else if (command === 'redo') {
        editor.chain().focus().redo().run();
    }
});

client.viewState.onChanged((viewState) => {
    if (viewState.writable) {
        applyReadOnlyState(viewState.writable !== 'Writable');
    }
});

// Start initialization
initializeEditor();

// Main toolbar resize observer
new ResizeObserver(() => {
    requestAnimationFrame(() => {
        updateToolbarSeparators();
    });
}).observe(toolbarEl);
