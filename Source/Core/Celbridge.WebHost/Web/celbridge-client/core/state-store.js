// State store: a read-only mirror of host state. The host is the sole writer and pushes a full snapshot to
// every connected WebView — on connect and on every change. The client never asks. Registering the change
// listener (in the constructor) is the whole subscription. There is no per-key subscription or delta
// protocol — each update is the whole (small) state object. Only the latest snapshot is retained.
//
// One primitive used at two scopes, structurally identical and distinguished only by the RPC method each
// rides: one app-global store shared by every WebView (theme, and later locale, flags) and one store per
// document view carrying that view's own state (a document's writability). The host seeds each store before
// the view connects, so a late subscriber still sees the current value: onChanged replays the latest
// snapshot to the handler on registration.

/**
 * @typedef {import('../types.js').WebViewTheme} WebViewTheme
 */

export class Store {
    /** @type {Object<string, string>} */
    #latest = {};

    /** @type {boolean} */
    #hasSnapshot = false;

    /** @type {Function[]} */
    #handlers = [];

    #transport;

    /** @type {((snapshot: Object<string, string>) => void) | undefined} */
    #onApply;

    /**
     * @param {object} transport - The RpcTransport this WebView talks to the host over.
     * @param {string} changedMethod - The host-to-client notification this store mirrors (e.g. 'appState/changed').
     * @param {(snapshot: Object<string, string>) => void} [onApply] - Optional side effect run on each
     *   snapshot before handlers (used by the app store to mirror the theme onto html[data-theme]).
     */
    constructor(transport, changedMethod, onApply) {
        this.#transport = transport;
        this.#onApply = onApply;
        this.#transport.addEventListener(changedMethod, (snapshot) => this.#apply(snapshot || {}));
    }

    /**
     * The latest full snapshot, e.g. `{ theme: 'Dark' }`. Empty until the first snapshot arrives. Read
     * keys directly: `cel.appState.current.theme`.
     * @returns {Object<string, string>}
     */
    get current() {
        return this.#latest;
    }

    /**
     * Registers a handler called with the full snapshot whenever it changes. If a snapshot has already
     * arrived, the handler is invoked immediately with it, so a handler registered after the host's
     * connect-time push still sees the current value. Either way the handler runs once per snapshot.
     * @param {(snapshot: Object<string, string>) => void} handler
     */
    onChanged(handler) {
        this.#handlers.push(handler);
        if (this.#hasSnapshot) {
            this.#invoke(handler, this.#latest);
        }
    }

    /**
     * @param {Object<string, string>} snapshot
     */
    #apply(snapshot) {
        this.#latest = snapshot;
        this.#hasSnapshot = true;
        if (this.#onApply) {
            this.#onApply(snapshot);
        }
        for (const handler of this.#handlers) {
            this.#invoke(handler, snapshot);
        }
    }

    /**
     * @param {Function} handler
     * @param {Object<string, string>} snapshot
     */
    #invoke(handler, snapshot) {
        try {
            handler(snapshot);
        } catch (error) {
            console.error('[Store] Error in change handler:', error);
        }
    }
}

/**
 * Creates the app-global state store, shared by every WebView. Mirrors the theme onto html[data-theme] so
 * attribute-keyed editor CSS follows it with no JS of its own.
 * @param {object} transport
 * @returns {Store}
 */
export function createAppStateStore(transport) {
    return new Store(transport, 'appState/changed', (snapshot) => {
        applyDataTheme(snapshot.theme);
        applyPageZoom(snapshot.rasterizationScale);
    });
}

/**
 * Creates a per-view state store (e.g. a document's writability). Derives the page zoom again on each snapshot,
 * because the host reports each document zoom change in this view's state.
 * @param {object} transport
 * @returns {Store}
 */
export function createViewStateStore(transport) {
    return new Store(transport, 'viewState/changed', () => {
        refreshPageZoom();
    });
}

/**
 * Mirrors the theme onto <html data-theme> so attribute-keyed editor CSS follows it.
 * @param {WebViewTheme|undefined} theme
 */
function applyDataTheme(theme) {
    if ((theme === 'Dark' || theme === 'Light') && typeof document !== 'undefined' && document.documentElement) {
        document.documentElement.dataset.theme = theme === 'Dark' ? 'dark' : 'light';
    }
}

// The web engine renders at its own rasterization scale. On Windows the engine folds in the Text size. On macOS it
// folds in the Text Size times the document zoom level. So a CSS pixel here can be larger than a device-independent
// pixel in the native chrome.
// devicePixelRatio carries the host's scale and the engine's extra factor together. Dividing out the host's scale
// leaves the engine's factor. The native-mirroring dimensions divide by that factor (see celbridge-tokens.css), so
// they keep their native size while the page's text grows.

// Outside this range the derived factor is not a plausible scale, so dimensions keep their declared sizes
// rather than trust it.
const MIN_PAGE_ZOOM = 0.5;
// The largest macOS Text Size times the largest document zoom level is about 7. The limit leaves room for that.
const MAX_PAGE_ZOOM = 8;

// The derived factor is rounded to four decimal places.
const PAGE_ZOOM_PRECISION = 10000;

/** @type {number} */
let hostRasterizationScale = 0;

/** @type {number} */
let currentPageZoom = 1;

/** @type {Function[]} */
const pageZoomHandlers = [];

/** @type {MediaQueryList|null} */
let resolutionQuery = null;

/**
 * The page zoom mirrored onto the root element as --cel-page-zoom: the Windows Text size, or the macOS Text Size
 * times the document zoom level. 1 until the host publishes its rasterization scale.
 */
export const pageZoom = {
    /** @returns {number} */
    get current() {
        return currentPageZoom;
    },

    /**
     * Registers a handler called each time the page zoom changes.
     * @param {() => void} handler
     */
    onChanged(handler) {
        pageZoomHandlers.push(handler);
    },
};

/**
 * Records the host's rasterization scale, and derives the page zoom again.
 * @param {string|undefined} rasterizationScale - The host's own rasterization scale, from the snapshot.
 */
function applyPageZoom(rasterizationScale) {
    const scale = Number.parseFloat(rasterizationScale ?? '');
    if (Number.isFinite(scale) && scale > 0) {
        hostRasterizationScale = scale;
    }

    refreshPageZoom();
}

function refreshPageZoom() {
    updatePageZoom();
    watchResolution();
}

function updatePageZoom() {
    if (typeof document === 'undefined' || !document.documentElement) {
        return;
    }

    const next = derivePageZoom();
    document.documentElement.style.setProperty('--cel-page-zoom', String(next));

    if (next === currentPageZoom) {
        return;
    }

    currentPageZoom = next;
    for (const handler of pageZoomHandlers) {
        try {
            handler();
        } catch (error) {
            console.error('[pageZoom] Error in change handler:', error);
        }
    }
}

/**
 * @returns {number} The factor the engine applied on top of the host's rasterization scale, or 1 when it
 *   cannot be derived.
 */
function derivePageZoom() {
    if (typeof window === 'undefined') {
        return 1;
    }

    return computePageZoom(window.devicePixelRatio, hostRasterizationScale);
}

/**
 * @param {number} devicePixelRatio - The page's devicePixelRatio.
 * @param {number} hostScale - The host's rasterization scale, or 0 when the host has not published it.
 * @returns {number} The factor left once the host's scale is divided out. Returns 1 when that factor is not a
 *   plausible scale.
 */
export function computePageZoom(devicePixelRatio, hostScale) {
    if (hostScale <= 0) {
        return 1;
    }

    const factor = devicePixelRatio / hostScale;
    if (!Number.isFinite(factor) || factor < MIN_PAGE_ZOOM || factor > MAX_PAGE_ZOOM) {
        return 1;
    }

    // An engine reports a zoomed devicePixelRatio as a single-precision number. 2.2 arrives as 2.200000047683716.
    // Rounding keeps that error out of every dimension that divides by the result.
    return Math.round(factor * PAGE_ZOOM_PRECISION) / PAGE_ZOOM_PRECISION;
}

// devicePixelRatio changes when the text scale changes or the window moves to a monitor at another scale, and
// has no change event of its own. A resolution query re-armed at each new ratio stands in for one. A monitor
// move also changes the host's scale, so this can fire on a stale one. The snapshot that follows corrects it.
function watchResolution() {
    if (typeof window === 'undefined' || !window.matchMedia) {
        return;
    }

    if (resolutionQuery) {
        resolutionQuery.removeEventListener('change', onResolutionChanged);
    }

    resolutionQuery = window.matchMedia(`(resolution: ${window.devicePixelRatio}dppx)`);
    resolutionQuery.addEventListener('change', onResolutionChanged);
}

function onResolutionChanged() {
    refreshPageZoom();
}
