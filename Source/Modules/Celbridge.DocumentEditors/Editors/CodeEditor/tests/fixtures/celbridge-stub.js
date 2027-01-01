// Test stub for the celbridge client module. The real module is served by
// the file server at /assets/celbridge-client/...; vitest aliases that URL
// to this file so editor-controller.js can be imported under jsdom without
// the live host environment.

export const __capturedHandlers = {};

const notificationHandlers = {};

// Delivers a notification from the host to the handlers registered for it.
export function __notify(method, params) {
    for (const handler of notificationHandlers[method] ?? []) {
        handler(params);
    }
}

// Every availability report the editor sends, newest last.
export const __capturedEditAvailability = [];

// Every document or window the editor asked the client to watch for the shortcut keys, oldest first.
export const __shortcutKeyTargets = [];

const celbridge = {
    options: {},
    // Reports to the host are gated on this, so a test opts in before asserting on them.
    isHosted: false,
    appState: {
        current: { theme: 'Light' },
        onChanged: (handler) => { __capturedHandlers.onAppStateChanged = handler; }
    },
    viewState: {
        current: {},
        onChanged: (handler) => { __capturedHandlers.onViewStateChanged = handler; }
    },
    view: {
        pageZoom: 1,
        onChanged: (handler) => { __capturedHandlers.onViewChanged = handler; }
    },
    document: {
        notifyChanged: () => {},
        notifyContentLoaded: () => {},
        save: async () => {},
        load: async () => ({})
    },
    input: {
        notifyLinkClicked: () => {},
        notifyEditAvailability: (availability) => { __capturedEditAvailability.push(availability); },
        onReloadKey: (handler) => { __capturedHandlers.onReloadKey = handler; },
        watchShortcutKeys: (target) => { __shortcutKeyTargets.push(target); }
    },
    log: {
        debug: () => {},
        info: () => {},
        warn: () => {},
        error: () => {}
    },
    initializeDocument: async (handlers) => {
        Object.assign(__capturedHandlers, handlers);
    },
    onNotification: (method, handler) => {
        (notificationHandlers[method] ??= []).push(handler);
    },
    onRequest: () => {}
};

export default celbridge;
