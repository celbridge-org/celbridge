// Utility demo: a small per-project surface built on the shared section switcher. Its notes are persisted as
// a JSON state blob in the utils: root through the standard document save contract. Served over the loopback
// file server, so the shared client is addressed root-relative under /assets/ (resolved against the page's
// own loopback origin).

import celbridge from '/assets/celbridge-client/celbridge.js';
import { ContentLoadedReason } from '/assets/celbridge-client/api/document-api.js';
import { attachSectionSwitcher } from '/assets/celbridge-client/ui/section-switcher.js';
import { t } from '/assets/celbridge-client/localization.js';

const client = celbridge;

const notesInput = document.getElementById('notes-input');
const notesCount = document.getElementById('notes-count');
const fontSelect = document.getElementById('font-select');
const wrapLinesCheckbox = document.getElementById('wrap-lines');
const checkSpellingCheckbox = document.getElementById('check-spelling');
const textSizeGroup = document.getElementById('text-size');
const textSizeRadios = Array.from(textSizeGroup.querySelectorAll('input[type="radio"]'));
const showNotesButton = document.getElementById('show-notes');
const togglePipButton = document.getElementById('toggle-pip');

const switcher = attachSectionSwitcher(document.getElementById('demo-switcher'));

// The settings of a file with none recorded. The template records none.
const DEFAULT_SETTINGS = { font: 'mono', wrapLines: true, checkSpelling: false, textSize: 'medium' };

// A file may record any font the Font dropdown offers, and any size the Text Size group offers.
const FONTS = Array.from(fontSelect.options, (option) => option.value);
const TEXT_SIZES = textSizeRadios.map((radio) => radio.value);

// Gates change notifications while the document is read-only or being loaded by the framework, so a
// non-user write does not schedule an auto-save.
let suppressChangeNotifications = false;

function applyReadOnlyState(readOnly) {
    suppressChangeNotifications = readOnly;
    notesInput.readOnly = readOnly;
    fontSelect.disabled = readOnly;
    wrapLinesCheckbox.disabled = readOnly;
    checkSpellingCheckbox.disabled = readOnly;
    textSizeGroup.disabled = readOnly;
}

// Reads the notes and the settings beside them from the file's content. A setting missing from the file, or
// stored in the wrong shape, takes its default.
function parseState(content) {
    const state = { text: '', ...DEFAULT_SETTINGS };
    if (!content) {
        return state;
    }

    let parsed = null;
    try {
        parsed = JSON.parse(content);
    } catch {
        // The check below treats content that fails to parse as plain text.
    }

    // A file without the JSON envelope, for example one edited by hand, shows its content as plain text.
    if (parsed === null || typeof parsed !== 'object') {
        state.text = content;
        return state;
    }

    if (typeof parsed.text === 'string') {
        state.text = parsed.text;
    }
    if (FONTS.includes(parsed.font)) {
        state.font = parsed.font;
    }
    if (typeof parsed.wrapLines === 'boolean') {
        state.wrapLines = parsed.wrapLines;
    }
    if (typeof parsed.checkSpelling === 'boolean') {
        state.checkSpelling = parsed.checkSpelling;
    }
    if (TEXT_SIZES.includes(parsed.textSize)) {
        state.textSize = parsed.textSize;
    }

    return state;
}

function serializeState() {
    return JSON.stringify({
        text: notesInput.value,
        font: fontSelect.value,
        wrapLines: wrapLinesCheckbox.checked,
        checkSpelling: checkSpellingCheckbox.checked,
        textSize: selectedTextSize(),
    });
}

function selectedTextSize() {
    return textSizeRadios.find((radio) => radio.checked).value;
}

function applyState(state) {
    notesInput.value = state.text;
    fontSelect.value = state.font;
    wrapLinesCheckbox.checked = state.wrapLines;
    checkSpellingCheckbox.checked = state.checkSpelling;
    for (const radio of textSizeRadios) {
        radio.checked = radio.value === state.textSize;
    }
    applySettings();
    updateCount();
}

// Applies the Font, Wrap Lines, Check Spelling and Text Size settings to the Notes text box.
function applySettings() {
    const textSize = selectedTextSize();
    notesInput.classList.toggle('proportional', fontSelect.value === 'ui');
    notesInput.classList.toggle('no-wrap', !wrapLinesCheckbox.checked);
    notesInput.classList.toggle('text-small', textSize === 'small');
    notesInput.classList.toggle('text-large', textSize === 'large');
    notesInput.spellcheck = checkSpellingCheckbox.checked;
}

// Shows the length of the notes under the Notes text box, as an example of a message about a value.
function updateCount() {
    const count = notesInput.value.length;
    notesCount.textContent = count === 1 ? '1 character' : `${count} characters`;
}

// The host resets the document's save timer on every notification, so the write is already debounced.
function notifyChanged() {
    if (suppressChangeNotifications) {
        return;
    }

    client.document.notifyChanged();
}

notesInput.addEventListener('input', () => {
    updateCount();
    notifyChanged();
});

for (const control of [fontSelect, wrapLinesCheckbox, checkSpellingCheckbox, ...textSizeRadios]) {
    control.addEventListener('change', () => {
        applySettings();
        notifyChanged();
    });
}

applyState(parseState(''));

// A bare JavaScript alert() is unhandled and silently does nothing on the macOS head.
async function showNotes() {
    try {
        await client.dialog.showAlert('Notes', notesInput.value || 'Nothing saved yet.');
    } catch (e) {
        console.error('[UtilityDemo] Failed to show the notes:', e);
    }
}

showNotesButton.addEventListener('click', () => { showNotes(); });

// The host clears the pip whenever the page starts again. This flag says whether the page has set a pip since
// loading.
let isPipSet = false;

async function togglePip() {
    try {
        if (isPipSet) {
            await client.document.clearPip();
        } else {
            await client.document.setPip('alert', t('UtilityDemo_Status_Label'), { pulse: true });
        }

        isPipSet = !isPipSet;
        togglePipButton.textContent = isPipSet ? 'Clear Pip' : 'Set Pip';
    } catch (e) {
        console.error('[UtilityDemo] Failed to change the pip:', e);
    }
}

togglePipButton.addEventListener('click', () => { togglePip(); });

client.viewState.onChanged((viewState) => {
    if (viewState.writable) {
        applyReadOnlyState(viewState.writable !== 'Writable');
    }
});

async function initializeEditor() {
    try {
        await client.initializeDocument({
            onContent: (content) => {
                applyState(parseState(content));
            },
            onRequestSave: async () => {
                const payload = serializeState();
                try {
                    await client.document.save(payload);
                } catch (e) {
                    console.error('[UtilityDemo] Failed to save:', e);
                }
            },
            onExternalChange: async () => {
                try {
                    const { content } = await client.document.load();
                    applyState(parseState(content));
                } catch (e) {
                    console.error('[UtilityDemo] Failed to reload content:', e);
                }

                client.document.notifyContentLoaded(ContentLoadedReason.ExternalReload);
            },
            onRequestState: () => JSON.stringify({
                activeSection: switcher.selected(),
                scrollTop: switcher.scrollTop()
            }),
            onRestoreState: (stateJson) => {
                try {
                    const state = JSON.parse(stateJson);
                    if (typeof state.activeSection === 'string') {
                        switcher.select(state.activeSection);
                    }
                    if (typeof state.scrollTop === 'number' && state.scrollTop > 0) {
                        switcher.setScrollTop(state.scrollTop);
                    }
                } catch (e) {
                    console.error('[UtilityDemo] Failed to restore state:', e);
                }
            }
        });
    } catch (e) {
        console.error('[UtilityDemo] Failed to initialize:', e);
    }
}

initializeEditor();
