// Image popover module for Markdown editor
// All controls shown in a single view with immediate changes.
// Escape reverts to original state; clicking away keeps changes. A new image still without a source is
// removed however its popover closes, since an image with nothing in it is invisible in the note.

import { Image } from '../lib/tiptap.js';
import { setupDismiss, positionAtTop, registerPopover, hideAllPopovers } from './popover-utils.js';

let ctx = null;
let imagePopoverEl = null;
let editorWrapper = null;
let toolbarEl = null;
let srcInputEl = null;

let currentPos = null;
let currentWrapperEl = null;
let isNewImage = false;
let originalAttrs = null;
let isPickerOpen = false;
let isApplyingAttrs = false;
// Counts each opening of the popover, so a close queued for one opening cannot close the next.
let popoverSession = 0;

// ---------------------------------------------------------------------------
// Image extension
// ---------------------------------------------------------------------------

export function createImageExtension(context) {
    ctx = context;

    return Image.extend({
        addNodeView() {
            return ({ node, getPos, editor: ed }) => {
                const wrapper = document.createElement('div');
                wrapper.className = 'image-node-wrapper';
                wrapper.contentEditable = 'false';

                const img = document.createElement('img');

                function applyAttrs() {
                    const src = node.attrs.src || '';
                    // An empty src resolves to the page's own URL, which the browser then fetches and fails
                    // to decode, so a node with no image yet carries no src attribute at all.
                    if (src) {
                        img.src = ctx.resolveImageSrc(src);
                    } else {
                        img.removeAttribute('src');
                    }
                    if (node.attrs.alt) img.alt = node.attrs.alt;
                    if (node.attrs.title) img.title = node.attrs.title;
                }

                applyAttrs();
                wrapper.appendChild(img);

                img.addEventListener('click', (e) => {
                    e.stopPropagation();
                    const pos = typeof getPos === 'function' ? getPos() : null;
                    if (pos == null) return;

                    const sel = ed.state.selection;
                    const alreadySelected = sel.node != null && sel.from === pos;

                    if (!alreadySelected) {
                        ed.chain().setNodeSelection(pos).run();
                    }
                });

                // Clicking empty space around the image (wrapper but not img) hides popover but keeps selection
                wrapper.addEventListener('click', (e) => {
                    if (e.target === img) return; // handled by img click
                    e.stopPropagation();
                    hidePopover();
                });

                return {
                    dom: wrapper,
                    update(updatedNode) {
                        if (updatedNode.type.name !== 'image') return false;
                        node = updatedNode;
                        applyAttrs();
                        return true;
                    },
                    selectNode() {
                        img.classList.add('ProseMirror-selectednode');
                    },
                    deselectNode() {
                        img.classList.remove('ProseMirror-selectednode');
                        if (!isApplyingAttrs) {
                            hidePopoverAfterUpdate();
                        }
                    },
                };
            };
        },
    }).configure({ inline: false, allowBase64: true });
}

// ---------------------------------------------------------------------------
// Popover init
// ---------------------------------------------------------------------------

export function init(context) {
    ctx = context;
    imagePopoverEl = document.getElementById('image-popover');
    editorWrapper = document.getElementById('editor-wrapper');
    toolbarEl = document.getElementById('toolbar');
    srcInputEl = document.getElementById('image-popover-src-input');

    registerPopover(hidePopover);

    imagePopoverEl.addEventListener('mousedown', (e) => {
        if (e.target !== srcInputEl) {
            e.preventDefault();
        }
    });

    document.getElementById('image-popover-delete').addEventListener('click', () => deleteImage());

    document.getElementById('image-popover-src-browse').addEventListener('click', async () => {
        isPickerOpen = true;
        try {
            const path = await ctx.client.dialog.pickImage([]);
            isPickerOpen = false;
            if (path) {
                srcInputEl.value = path;
                applyAttrsToNode({ src: path });
                srcInputEl.focus();
            }
        } catch (e) {
            isPickerOpen = false;
            console.error('[ImagePopover] Failed to pick image:', e);
        }
    });

    srcInputEl.addEventListener('input', () => {
        const src = srcInputEl.value.trim();
        if (src) {
            applyAttrsToNode({ src });
        }
    });

    srcInputEl.addEventListener('keydown', (e) => {
        if (e.key === 'Enter') { e.preventDefault(); srcInputEl.blur(); }
        else if (e.key === 'Escape') { e.preventDefault(); cancelEdit(); }
    });

    // Dismiss on scroll, resize, click outside, or window blur
    setupDismiss(editorWrapper, imagePopoverEl, hidePopover, (e) => {
        if (currentWrapperEl && currentWrapperEl.contains(e.target)) return true;
        if (e.target.closest('.cel-icon-button[data-action="image"]')) return true;
        return false;
    }, () => isPickerOpen);

    editorWrapper.addEventListener('load', (e) => {
        if (e.target.tagName === 'IMG' && e.target.closest('.tiptap')) {
            e.target.classList.remove('note-broken');
        }
    }, true);

    editorWrapper.addEventListener('error', (e) => {
        if (e.target.tagName === 'IMG' && e.target.closest('.tiptap')) {
            e.target.classList.add('note-broken');
        }
    }, true);
}

// ---------------------------------------------------------------------------
// Show / hide
// ---------------------------------------------------------------------------

function showPopoverForImage(wrapperEl, pos, node) {
    hideAllPopovers();

    popoverSession++;
    currentPos = pos;
    currentWrapperEl = wrapperEl;
    isNewImage = !node.attrs.src;

    originalAttrs = {
        src: node.attrs.src || '',
    };

    srcInputEl.value = node.attrs.src || '';

    imagePopoverEl.classList.add('visible');
    requestAnimationFrame(() => {
        positionAtTop(imagePopoverEl, toolbarEl);
        if (isNewImage) srcInputEl.focus();
    });
}

// Closes the popover. A new image that was never given a source goes with it.
function hidePopover() {
    const newImagePos = isNewImage ? currentPos : null;
    resetPopover();
    if (newImagePos != null) {
        removeImageIfEmpty(newImagePos);
    }
}

// Closes the popover from inside a view update, which cannot take a transaction of its own. The close
// waits until the update is done.
function hidePopoverAfterUpdate() {
    const session = popoverSession;
    queueMicrotask(() => {
        if (session === popoverSession) {
            hidePopover();
        }
    });
}

function resetPopover() {
    imagePopoverEl.classList.remove('visible');
    currentPos = null;
    currentWrapperEl = null;
    isNewImage = false;
    originalAttrs = null;
}

function removeImageIfEmpty(pos) {
    const node = ctx.editor.state.doc.nodeAt(pos);
    if (!node || node.type.name !== 'image' || node.attrs.src) return;
    ctx.editor.view.dispatch(ctx.editor.state.tr.delete(pos, pos + node.nodeSize));
}

// ---------------------------------------------------------------------------
// Cancel (Escape) — reverts to original attrs
// ---------------------------------------------------------------------------

function cancelEdit() {
    if (isNewImage) { deleteImage(); return; }
    if (originalAttrs) {
        applyAttrsToNode(originalAttrs);
    }
    hidePopover();
}

function deleteImage() {
    if (currentPos == null) return;
    ctx.editor.chain().setNodeSelection(currentPos).deleteSelection().focus().run();
    resetPopover();
}

// ---------------------------------------------------------------------------
// Helpers
// ---------------------------------------------------------------------------

function applyAttrsToNode(attrsUpdate) {
    if (currentPos == null) return;
    const node = ctx.editor.state.doc.nodeAt(currentPos);
    if (!node || node.type.name !== 'image') return;
    isApplyingAttrs = true;
    try {
        const tr = ctx.editor.state.tr.setNodeMarkup(currentPos, undefined, {
            ...node.attrs,
            ...attrsUpdate,
        });
        ctx.editor.view.dispatch(tr);
    } finally {
        isApplyingAttrs = false;
    }
}

// ---------------------------------------------------------------------------
// Toolbar entry point
// ---------------------------------------------------------------------------

export function toggleImage() {
    if (imagePopoverEl.classList.contains('visible')) {
        hidePopover();
        return;
    }

    if (!isImageSelected()) {
        // Tiptap leaves the new image selected only when nothing selectable follows it, so the command selects
        // it itself. An image that cannot be selected would have no popover to fill it in or remove it, so the
        // insert is dropped instead.
        ctx.editor.chain().focus().setImage({ src: '' }).command(({ tr, commands }) => {
            const pos = findInsertedImage(tr);
            if (pos != null && commands.setNodeSelection(pos)) {
                return true;
            }
            tr.setMeta('preventDispatch', true);
            return false;
        }).run();
        if (!isImageSelected()) return;
    }

    const { selection } = ctx.editor.state;
    const pos = selection.from;
    const domNode = ctx.editor.view.nodeDOM(pos);
    const wrapperEl = domNode?.closest?.('.image-node-wrapper') || domNode;
    showPopoverForImage(wrapperEl, pos, selection.node);
}

function isImageSelected() {
    const { selection } = ctx.editor.state;
    return selection.node != null && selection.node.type.name === 'image';
}

// Returns the position of an image the transaction inserted, or null if it inserted none. Each step's range is
// mapped through the steps after it, so the search holds however many steps the insert took.
function findInsertedImage(tr) {
    let found = null;
    tr.steps.forEach((step, index) => {
        const laterSteps = tr.mapping.slice(index + 1);
        step.getMap().forEach((oldStart, oldEnd, newStart, newEnd) => {
            const from = laterSteps.map(newStart, -1);
            const to = laterSteps.map(newEnd, 1);
            tr.doc.nodesBetween(from, to, (node, pos) => {
                if (found == null && node.type.name === 'image') found = pos;
                return found == null;
            });
        });
    });
    return found;
}
