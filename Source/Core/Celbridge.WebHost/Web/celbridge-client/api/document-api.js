// Document API: Operations for loading, saving, and managing documents.

/**
 * @typedef {import('../types.js').DocumentMetadata} DocumentMetadata
 * @typedef {import('../types.js').LoadResult} LoadResult
 * @typedef {import('../types.js').SaveResult} SaveResult
 * @typedef {import('../types.js').PipKind} PipKind
 * @typedef {import('../types.js').WatchFilesOptions} WatchFilesOptions
 * @typedef {import('../types.js').FileChange} FileChange
 */

/**
 * Reason values passed with document/contentLoaded notifications. Consumers on the host side
 * use these to tell an initial load apart from a subsequent external-change reload. Values
 * must match the ContentLoadedReason constants defined on the C# host.
 */
export const ContentLoadedReason = Object.freeze({
    Initial: 'initial',
    ExternalReload: 'external-reload',
});

/**
 * Reason values passed to the onRequestSave handler. Values must match the SaveRequestReason constants defined on
 * the C# host.
 */
export const SaveRequestReason = Object.freeze({
    // The host saves a document about a second after its last change.
    AutoSave: 'auto-save',
    // The document is closing, so this is the last request to save it. Save whatever the editor can.
    Close: 'close',
});

/**
 * Values an onRequestSave handler can return.
 */
export const SaveRequestResult = Object.freeze({
    // The editor cannot save its edits yet, for example during a drag. The host asks again a second later, and
    // reports the document as unable to save if the editor stays not ready.
    NotReady: 'not-ready',
});

// Base URL for project files. Every head serves the document over the loopback file server, so
// project files are addressed root-relative under /project/, resolved against the page's own loopback
// origin. Synthetic-origin editors do not load project files. One that did would need the same
// cross-origin remapping the shared client gets, not a root-relative path.
const PROJECT_BASE_URL = '/project/';

/**
 * Converts a project resource key to the URL the loopback server serves it at. Strips the "project:" prefix
 * so the path lines up with the project folder root, and encodes each segment, so a name holding "#", "?"
 * or "%" names the file rather than starting a fragment, a query or an escape. Returns the bare base URL
 * when the resource key is empty.
 */
export function projectUrl(resourceKey) {
    const key = resourceKey || '';
    const path = key.startsWith('project:')
        ? key.substring('project:'.length)
        : key;
    const encodedPath = path
        .split('/')
        .map((segment) => encodeURIComponent(segment))
        .join('/');
    return `${PROJECT_BASE_URL}${encodedPath}`;
}

/**
 * Document operations API.
 */
export class DocumentAPI {
    /** @type {import('../core/rpc-transport.js').RpcTransport} */
    #transport;

    // The page picks each watch id, counting up from 1, so a handler is registered before the host can send a change.
    #nextWatchId = 1;

    /** @type {Map<number, (changes: FileChange[]) => void>} */
    #watchHandlers = new Map();

    #isListeningForFileChanges = false;

    /**
     * @param {import('../core/rpc-transport.js').RpcTransport} transport
     */
    constructor(transport) {
        this.#transport = transport;
    }

    /**
     * Loads the current document content from disk.
     * Content is text for text documents or base64-encoded for binary documents.
     * @returns {Promise<LoadResult>}
     */
    async load() {
        return this.#transport.request('document/load', {});
    }

    /**
     * Saves the document content.
     * Content is text for text documents or base64-encoded for binary documents.
     * @param {string} content - The content to save.
     * @returns {Promise<SaveResult>}
     */
    async save(content) {
        return this.#transport.request('document/save', { content });
    }

    /**
     * Notifies the host that the document content has changed.
     * This is a notification (no response expected).
     */
    notifyChanged() {
        this.#transport.notify('document/changed', {});
    }

    /**
     * Registers a handler for external file change notifications. The host sends none until the editor has
     * reported its content loaded, so register before calling notifyContentLoaded.
     * @param {Function} handler - Called when the file changes externally.
     */
    onExternalChange(handler) {
        this.#transport.addEventListener('document/externalChange', handler);
    }

    /**
     * Registers a handler for rename notifications from the host. A rename or a move keeps the document
     * open in the same editor, which otherwise keeps the name and path it was given when it opened. The host
     * sends none until the editor has reported its content loaded, so register before calling
     * notifyContentLoaded.
     * @param {Function} handler - Called with the document's new DocumentMetadata.
     */
    onRenamed(handler) {
        this.#transport.addEventListener('document/renamed', (params) => handler(params?.metadata));
    }

    /**
     * Registers the handler for save requests from the host. The handler gets the current content and awaits
     * document.save(content). An editor in the middle of a change returns SaveRequestResult.NotReady to save later.
     * A handler must either save or return SaveRequestResult.NotReady. Any other answer counts as a failed save. A
     * page has one save handler, so a second call replaces the first.
     * @param {(request: { reason: string }) => (void | string | Promise<void | string>)} handler - Called with the
     *   request. The request's reason is one of SaveRequestReason.
     */
    onRequestSave(handler) {
        this.#transport.setRequestHandler('document/requestSave', async (params) => {
            const reason = params?.reason ?? SaveRequestReason.AutoSave;
            const result = await handler({ reason });

            return { ready: result !== SaveRequestResult.NotReady };
        });
    }

    /**
     * Notifies the host that an import operation has completed.
     * Used by editors that load binary content (e.g., spreadsheets).
     * @param {boolean} success - Whether the import succeeded.
     * @param {string} [error] - Error message if import failed.
     */
    notifyImportComplete(success, error = null) {
        this.#transport.notify('document/importComplete', { success, error });
    }

    /**
     * Notifies the host that document content has been loaded and the editor is ready for edits.
     * Call this after content has been set in the editor (e.g., after setValue in Monaco).
     * @param {string} [reason] - One of ContentLoadedReason.Initial (default) or
     *   ContentLoadedReason.ExternalReload. Consumers branch on this to distinguish the first
     *   content load from reloads triggered by external file changes.
     */
    notifyContentLoaded(reason = ContentLoadedReason.Initial) {
        this.#transport.notify('document/contentLoaded', { reason });
    }

    /**
     * Registers a handler for state save requests from the host.
     * The handler should return the current editor state as a JSON string, or null
     * if the editor has no state to save.
     * @param {Function} handler - Called when the host requests the editor state. Should return a string or null.
     */
    onRequestState(handler) {
        this.#transport.setRequestHandler('document/requestState', handler);
    }

    /**
     * Writes a report document into the project's reports folder and returns the resource key it
     * opens by, ready to hand to `dialog.showNotification` as its action.
     *
     * The report's `id` names the kind of report, not the run: the current one always sits at that
     * name, and writing a new one moves the previous into history. Pick an id that will not collide
     * with another package or with the host's own — qualifying it with your package name is the
     * simple way.
     *
     * @param {Object} report - A report document. Required: `id` (lowercase letters, digits, hyphens
     *   and dots), `title`, `severity`, `summary`, and `sections`.
     * @returns {Promise<string>} - The resource key the written report opens by.
     */
    async writeReport(report) {
        const result = await this.#transport.request('document/writeReport', {
            reportJson: JSON.stringify(report)
        });

        return result.resource;
    }

    /**
     * Sets the editor's status pip, replacing any pip before it. The host adds the label to the tooltip of
     * the surface that draws the pip.
     *
     * @param {PipKind} kind - The kind of state the pip marks, which picks the pip's color. The host
     *   rejects any other value.
     * @param {string} label - One line, already localized by the caller. The host rejects an empty label.
     * @param {Object} [options] - Options for the pip.
     * @param {boolean} [options.pulse] - Fades the pip out and back in every few seconds, for a state that
     *   is under way. Defaults to false.
     * @returns {Promise<void>}
     */
    async setPip(kind, label, options) {
        await this.#transport.request('document/setPip', {
            kind,
            label,
            pulse: options?.pulse ?? false
        });
    }

    /**
     * Clears the editor's status pip.
     * @returns {Promise<void>}
     */
    async clearPip() {
        await this.#transport.request('document/clearPip', {});
    }

    /**
     * Starts a watch on the files in a root. The host calls the handler with each batch of changes to the files and
     * folders that the filters match, made in Celbridge or outside it. A page can run several watches, each with
     * its own handler. A watch never changes, so a page that wants other filters starts a new watch, then ends the
     * old one. Start watches once `initialize()` has resolved, because initializing ends every watch on the page.
     * `watchFiles` rejects when called before then.
     *
     * Each change says what is at the key when the change is delivered, not how the item changed. The same change
     * can arrive twice. A changed folder may contain new or changed files, so list the folder again. A rename arrives
     * as the old key absent and a file at the new key. When the host loses track of changes, the handler receives a
     * change that names the root itself as a folder.
     *
     * @param {WatchFilesOptions} options - The root and the filters. Pass `{}` to follow every file and folder in
     *   the project.
     * @param {(changes: FileChange[]) => void} handler - Called with the changes of each batch.
     * @returns {Promise<number>} - The watch id, to pass to `unwatchFiles`. The host rejects an unknown or
     *   unwatched root, and a pattern it refuses.
     */
    async watchFiles(options, handler) {
        if (typeof handler !== 'function') {
            throw new TypeError('watchFiles needs a handler function.');
        }

        // Initializing ends every watch on the page, so a watch started before initializing would end unseen.
        if (!this.#transport.isInitialized) {
            throw new Error('watchFiles needs the client initialized. Await initialize() first.');
        }

        this.#listenForFileChanges();

        const watchId = this.#nextWatchId++;
        this.#watchHandlers.set(watchId, handler);

        try {
            await this.#transport.request('document/watchFiles', {
                watchId,
                root: options?.root ?? 'project:',
                include: options?.include ?? '',
                exclude: options?.exclude ?? ''
            });
        } catch (error) {
            this.#watchHandlers.delete(watchId);
            throw error;
        }

        return watchId;
    }

    /**
     * Ends a watch. The handler receives no more changes, including any batch already on its way. Ending a watch
     * twice is not an error.
     * @param {number} watchId - The watch id from `watchFiles`.
     * @returns {Promise<void>}
     */
    async unwatchFiles(watchId) {
        this.#watchHandlers.delete(watchId);

        await this.#transport.request('document/unwatchFiles', { watchId });
    }

    #listenForFileChanges() {
        if (this.#isListeningForFileChanges) {
            return;
        }

        this.#isListeningForFileChanges = true;
        this.#transport.addEventListener('document/filesChanged', (params) => {
            // A batch for a watch that has ended is dropped.
            const handler = this.#watchHandlers.get(params?.watchId);
            if (handler) {
                handler(params.changes ?? []);
            }
        });
    }

    /**
     * Registers a handler for state restore requests from the host.
     * The handler receives a previously saved state string and should restore the editor to that state.
     * An async handler is awaited, so the host's request completes once the restore has, up to the
     * host's own timeout.
     * @param {Function} handler - Called with the state string to restore.
     */
    onRestoreState(handler) {
        this.#transport.setRequestHandler('document/restoreState', (params) => {
            // The host sends the state string as a positional argument, which arrives as an array
            const state = Array.isArray(params) ? params[0] : params;
            return handler(state);
        });
    }
}
