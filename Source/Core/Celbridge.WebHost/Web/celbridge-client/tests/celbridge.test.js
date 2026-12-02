import { describe, it, expect, vi, afterEach } from 'vitest';
import { Celbridge } from './celbridge.js';

/**
 * Creates a mock message channel for testing.
 * @returns {{ client: Celbridge, sentMessages: string[], simulateResponse: Function, simulateNotification: Function }}
 */
function createTestClient(options = {}) {
    const sentMessages = [];
    let messageHandler = null;

    const client = new Celbridge({
        postMessage: (msg) => sentMessages.push(msg),
        onMessage: (handler) => { messageHandler = handler; },
        timeout: options.timeout ?? 1000,
        // Provide a context so ready() resolves synchronously. These tests exercise the
        // request/response machinery, not the host/getContext bridge fallback (covered
        // separately). Callers can override via options.context.
        context: { secrets: {}, options: {} },
        ...options
    });

    const simulateResponse = (id, result) => {
        const response = JSON.stringify({
            jsonrpc: '2.0',
            result,
            id
        });
        messageHandler(response);
    };

    const simulateError = (id, code, message, data) => {
        const response = JSON.stringify({
            jsonrpc: '2.0',
            error: { code, message, data },
            id
        });
        messageHandler(response);
    };

    const simulateNotification = (method, params) => {
        const notification = JSON.stringify({
            jsonrpc: '2.0',
            method,
            params
        });
        messageHandler(notification);
    };

    return { client, sentMessages, simulateResponse, simulateError, simulateNotification };
}

/**
 * Completes the initialize() handshake: the document/initialize reply, then the tools/list reply the
 * client fetches straight after. Requests a test makes after this start at id 3.
 */
async function initializeClient(client, simulateResponse, result = { content: '', metadata: {} }) {
    const initPromise = client.initialize();
    simulateResponse(1, result);

    // Let initialize() resume past the handshake so tools/list has been posted before it is answered.
    await Promise.resolve();
    await Promise.resolve();
    simulateResponse(2, []);

    return initPromise;
}

describe('Celbridge', () => {
    describe('initialization', () => {
        it('should send initialize request with protocol version', async () => {
            const { client, sentMessages, simulateResponse } = createTestClient();

            const initPromise = client.initialize();

            expect(sentMessages).toHaveLength(1);
            const sent = JSON.parse(sentMessages[0]);
            expect(sent.jsonrpc).toBe('2.0');
            expect(sent.method).toBe('document/initialize');
            expect(sent.params.protocolVersion).toBe('1.0');
            expect(sent.id).toBe(1);

            simulateResponse(1, {
                content: '# Hello',
                metadata: { filePath: '/test.md', resourceKey: 'test', fileName: 'test.md' },
                localization: { key1: 'value1' },
                theme: { name: 'Dark', isDark: true }
            });

            const result = await initPromise;
            expect(result.content).toBe('# Hello');
            expect(result.metadata.filePath).toBe('/test.md');
        });

        it('should throw if initialized twice', async () => {
            const { client, simulateResponse } = createTestClient();

            await initializeClient(client, simulateResponse);

            await expect(client.initialize()).rejects.toThrow('Client already initialized');
        });
    });

    describe('ready (capability context)', () => {
        it('fetches context over the bridge via host/getContext when no global is injected', async () => {
            const { client, sentMessages, simulateResponse } = createTestClient({ context: null });

            const readyPromise = client.ready();

            // The first request is host/getContext, sent synchronously.
            expect(sentMessages).toHaveLength(1);
            const sent = JSON.parse(sentMessages[0]);
            expect(sent.method).toBe('host/getContext');

            simulateResponse(sent.id, {
                secrets: { license: 'abc' },
                options: { preview_renderer_url: 'https://x/y.js' }
            });

            await readyPromise;

            expect(client.secrets.license).toBe('abc');
            expect(client.options.preview_renderer_url).toBe('https://x/y.js');
            expect(client.isHosted).toBe(true);
        });

        it('resolves immediately and sends no request when context was injected', async () => {
            const { client, sentMessages } = createTestClient();
            await client.ready();
            expect(sentMessages).toHaveLength(0);
        });

        it('keeps a host/contextChanged notice that arrives while ready() waits for host/getContext', async () => {
            const { client, sentMessages, simulateResponse, simulateNotification } = createTestClient({ context: null });

            const readyPromise = client.ready();
            const sent = JSON.parse(sentMessages[0]);

            simulateNotification('host/contextChanged', { secrets: { api_key: 'new' }, options: {} });
            simulateResponse(sent.id, { secrets: { api_key: 'old' }, options: {} });
            await readyPromise;

            expect(client.secrets.api_key).toBe('new');
        });

        it('replaces the secrets and options, keeps the tools and calls each handler on host/contextChanged', () => {
            const { client, simulateNotification } = createTestClient({
                context: { secrets: { api_key: 'old' }, options: { mode: 'a' } }
            });
            const tools = client.tools;
            const seenValues = [];
            client.onContextChanged(() => seenValues.push(`first:${client.secrets.api_key}`));
            client.onContextChanged(() => seenValues.push(`second:${client.secrets.api_key}`));

            simulateNotification('host/contextChanged', {
                secrets: { api_key: 'new' },
                options: { mode: 'b' }
            });

            expect(client.secrets.api_key).toBe('new');
            expect(client.options.mode).toBe('b');
            expect(client.tools).toBe(tools);
            expect(seenValues).toEqual(['first:new', 'second:new']);
        });

        it('calls the later handlers and logs the error when a host/contextChanged handler throws', () => {
            const { client, simulateNotification } = createTestClient();
            const failure = new Error('handler failed');
            const seenValues = [];
            client.onContextChanged(() => {
                throw failure;
            });
            client.onContextChanged(() => seenValues.push(client.secrets.api_key));

            // Silence console.error so the expected diagnostic does not pollute the test log, and assert the
            // diagnostic fired.
            const errorSpy = vi.spyOn(console, 'error').mockImplementation(() => { });
            try {
                simulateNotification('host/contextChanged', { secrets: { api_key: 'new' }, options: {} });

                expect(seenValues).toEqual(['new']);
                expect(errorSpy).toHaveBeenCalledWith(
                    expect.stringContaining('onContextChanged'),
                    failure
                );
            } finally {
                errorSpy.mockRestore();
            }
        });
    });

    describe('request/response correlation', () => {
        it('should correlate responses by id', async () => {
            const { client, sentMessages, simulateResponse } = createTestClient();

            // Initialize first
            await initializeClient(client, simulateResponse);

            // Make two concurrent requests
            const promise1 = client.document.load();
            const promise2 = client.document.save('test content');

            expect(sentMessages).toHaveLength(4);

            // Respond out of order
            simulateResponse(4, { success: true });
            simulateResponse(3, { content: 'Content here', metadata: {} });

            const result1 = await promise1;
            const result2 = await promise2;

            expect(result1.content).toBe('Content here');
            expect(result2.success).toBe(true);
        });

        it('should handle error responses', async () => {
            const { client, simulateResponse, simulateError } = createTestClient();

            await initializeClient(client, simulateResponse);

            const loadPromise = client.document.load();
            simulateError(3, -32603, 'File not found', { path: '/missing.md' });

            await expect(loadPromise).rejects.toMatchObject({
                message: 'File not found',
                code: -32603,
                data: { path: '/missing.md' }
            });
        });
    });

    describe('timeout handling', () => {
        it('should timeout requests that do not receive a response', async () => {
            const { client, simulateResponse } = createTestClient({ timeout: 50 });

            await initializeClient(client, simulateResponse);

            const loadPromise = client.document.load();

            await expect(loadPromise).rejects.toMatchObject({
                message: expect.stringContaining('timeout')
            });
        });

        it('should not timeout if response arrives in time', async () => {
            const { client, simulateResponse } = createTestClient({ timeout: 500 });

            await initializeClient(client, simulateResponse);

            const loadPromise = client.document.load();

            // Respond quickly
            simulateResponse(3, { content: 'Fast response' });

            const result = await loadPromise;
            expect(result.content).toBe('Fast response');
        });
    });

    describe('notifications', () => {
        it('should send document changed notification', async () => {
            const { client, sentMessages, simulateResponse } = createTestClient();

            await initializeClient(client, simulateResponse);

            client.document.notifyChanged();

            expect(sentMessages).toHaveLength(3);
            const notification = JSON.parse(sentMessages[2]);
            expect(notification.jsonrpc).toBe('2.0');
            expect(notification.method).toBe('document/changed');
            expect(notification.id).toBeUndefined(); // Notifications have no id
        });

        it('should receive and dispatch incoming notifications', async () => {
            const { client, simulateResponse, simulateNotification } = createTestClient();

            await initializeClient(client, simulateResponse);

            const handler = vi.fn();
            client.document.onExternalChange(handler);

            simulateNotification('document/externalChange', {});

            expect(handler).toHaveBeenCalledOnce();
        });

        it('hands a rename handler the document\'s new metadata', async () => {
            const { client, simulateResponse, simulateNotification } = createTestClient();

            await initializeClient(client, simulateResponse);

            const handler = vi.fn();
            client.document.onRenamed(handler);

            const metadata = { resourceKey: 'project:site/renamed.html', fileName: 'renamed.html' };
            simulateNotification('document/renamed', { metadata });

            expect(handler).toHaveBeenCalledWith(metadata);
        });

        it('cel.viewState mirrors per-view state pushed by the host', () => {
            const { client, simulateNotification } = createTestClient();

            const handler = vi.fn();
            client.viewState.onChanged(handler);

            simulateNotification('viewState/changed', { writable: 'ReadOnlyAttribute' });

            expect(handler).toHaveBeenCalledOnce();
            expect(handler).toHaveBeenCalledWith({ writable: 'ReadOnlyAttribute' });
            expect(client.viewState.current).toEqual({ writable: 'ReadOnlyAttribute' });
        });

        it('cel.viewState replays the latest snapshot to a late subscriber', () => {
            const { client, simulateNotification } = createTestClient();

            // The host seeds the store with a connect-time push before the editor subscribes.
            simulateNotification('viewState/changed', { writable: 'Writable' });

            const handler = vi.fn();
            client.viewState.onChanged(handler);

            expect(handler).toHaveBeenCalledOnce();
            expect(handler).toHaveBeenCalledWith({ writable: 'Writable' });
        });

        it('cel.appState mirrors app-global state pushed by the host', () => {
            const { client, simulateNotification } = createTestClient();

            const handler = vi.fn();
            client.appState.onChanged(handler);

            simulateNotification('appState/changed', { theme: 'Dark' });

            expect(handler).toHaveBeenCalledWith({ theme: 'Dark' });
            expect(client.appState.current.theme).toBe('Dark');
        });

                });

                describe('document operations', () => {
                    it('should send load request', async () => {
                        const { client, sentMessages, simulateResponse } = createTestClient();

                        await initializeClient(client, simulateResponse, { content: '', metadata: { locale: 'en' } });

                        const loadPromise = client.document.load();
                        const sent = JSON.parse(sentMessages[2]);
                        expect(sent.method).toBe('document/load');

            simulateResponse(3, {
                content: '# Test',
                metadata: { filePath: '/test.md', resourceKey: 'test', fileName: 'test.md' }
            });

            const result = await loadPromise;
            expect(result.content).toBe('# Test');
            expect(result.metadata.filePath).toBe('/test.md');
        });

        it('should send save request with content', async () => {
            const { client, sentMessages, simulateResponse } = createTestClient();

            await initializeClient(client, simulateResponse);

            const savePromise = client.document.save('# New content');
            const sent = JSON.parse(sentMessages[2]);
            expect(sent.method).toBe('document/save');
            expect(sent.params.content).toBe('# New content');

            simulateResponse(3, { success: true });

            const result = await savePromise;
            expect(result.success).toBe(true);
        });
    });

    describe('dialog operations', () => {
        it('should send pickImage request and return path', async () => {
            const { client, sentMessages, simulateResponse } = createTestClient();

            await initializeClient(client, simulateResponse);

            const pickPromise = client.dialog.pickImage(['.png', '.jpg']);
            const sent = JSON.parse(sentMessages[2]);
            expect(sent.method).toBe('dialog/pickImage');
            expect(sent.params.extensions).toEqual(['.png', '.jpg']);

            simulateResponse(3, { path: '/images/photo.png' });

            const result = await pickPromise;
            expect(result).toBe('/images/photo.png');
        });

        it('should return path when file is selected', async () => {
            const { client, simulateResponse } = createTestClient();

            await initializeClient(client, simulateResponse);

            const pickPromise = client.dialog.pickFile(['.txt']);
            simulateResponse(3, { path: '/documents/notes.txt' });

            const result = await pickPromise;
            expect(result).toBe('/documents/notes.txt');
        });

        it('should return null when dialog is cancelled', async () => {
            const { client, simulateResponse } = createTestClient();

            await initializeClient(client, simulateResponse);

            const pickPromise = client.dialog.pickFile(['.txt']);
            simulateResponse(3, { path: null });

            const result = await pickPromise;
            expect(result).toBeNull();
        });

        it('should send alert request', async () => {
            const { client, sentMessages, simulateResponse } = createTestClient();

            await initializeClient(client, simulateResponse);

            const alertPromise = client.dialog.showAlert('Title', 'Message');
            const sent = JSON.parse(sentMessages[2]);
            expect(sent.method).toBe('dialog/showAlert');
            expect(sent.params.title).toBe('Title');
            expect(sent.params.message).toBe('Message');

            simulateResponse(3, {});

            await alertPromise; // Should resolve without error
        });
    });

    describe('input operations', () => {
        it('should send link clicked notification with href', async () => {
            const { client, sentMessages, simulateResponse } = createTestClient();

            await initializeClient(client, simulateResponse);

            client.input.notifyLinkClicked('/docs/intro.md');

            expect(sentMessages).toHaveLength(3);
            const notification = JSON.parse(sentMessages[2]);
            expect(notification.jsonrpc).toBe('2.0');
            expect(notification.method).toBe('input/linkClicked');
            expect(notification.params.href).toBe('/docs/intro.md');
            expect(notification.id).toBeUndefined();
        });

    });

    describe('input/releaseFocus handling', () => {
        afterEach(() => {
            delete globalThis.document;
        });

        it('blurs the active element when the host sends input/releaseFocus', () => {
            const { simulateNotification } = createTestClient();

            const blur = vi.fn();
            const activeElement = { blur };
            globalThis.document = { body: {}, activeElement };

            simulateNotification('input/releaseFocus', {});

            expect(blur).toHaveBeenCalledTimes(1);
        });

        it('does not blur when nothing is focused (active element is the body)', () => {
            const { simulateNotification } = createTestClient();

            const body = { blur: vi.fn() };
            globalThis.document = { body, activeElement: body };

            simulateNotification('input/releaseFocus', {});

            expect(body.blur).not.toHaveBeenCalled();
        });

        it('restores focus to the released element when the host sends input/grantFocus', () => {
            const { simulateNotification } = createTestClient();

            const activeElement = { blur: vi.fn(), focus: vi.fn() };
            globalThis.document = {
                body: {},
                activeElement,
                contains: () => true
            };

            simulateNotification('input/releaseFocus', {});
            simulateNotification('input/grantFocus', {});

            expect(activeElement.focus).toHaveBeenCalledTimes(1);
        });

        it('does not restore focus to an element that has left the document', () => {
            const { simulateNotification } = createTestClient();

            const activeElement = { blur: vi.fn(), focus: vi.fn() };
            globalThis.document = {
                body: {},
                activeElement,
                contains: () => false
            };

            simulateNotification('input/releaseFocus', {});
            simulateNotification('input/grantFocus', {});

            expect(activeElement.focus).not.toHaveBeenCalled();
        });

        it('leaves focus alone when the page has focused something else since the release', () => {
            const { simulateNotification } = createTestClient();

            const editorBody = { blur: vi.fn(), focus: vi.fn() };
            const popoverInput = { blur: vi.fn(), focus: vi.fn() };
            globalThis.document = {
                body: {},
                activeElement: editorBody,
                contains: () => true
            };

            simulateNotification('input/releaseFocus', {});

            // The page opened a popover and focused its field while the surface was away.
            globalThis.document.activeElement = popoverInput;

            simulateNotification('input/grantFocus', {});

            expect(editorBody.focus).not.toHaveBeenCalled();
        });

        it('does nothing on input/grantFocus when no element was released', () => {
            const { simulateNotification } = createTestClient();

            const body = { focus: vi.fn() };
            globalThis.document = { body, activeElement: body, contains: () => true };

            simulateNotification('input/grantFocus', {});

            expect(body.focus).not.toHaveBeenCalled();
        });
    });


    describe('logging', () => {
        it('should not throw when setting log level', () => {
            const { client } = createTestClient();
            expect(() => client.setLogLevel('debug')).not.toThrow();
            expect(() => client.setLogLevel('warn')).not.toThrow();
            expect(() => client.setLogLevel('error')).not.toThrow();
            expect(() => client.setLogLevel('none')).not.toThrow();
        });
    });

    describe('edge cases', () => {
        it('should handle response with no matching request', async () => {
            const { simulateResponse } = createTestClient();

            // This should not throw, just log a warning
            expect(() => simulateResponse(999, { content: 'orphan' })).not.toThrow();
        });

        it('should handle malformed JSON gracefully', async () => {
            const sentMessages = [];
            let messageHandler = null;

            new Celbridge({
                postMessage: (msg) => sentMessages.push(msg),
                onMessage: (handler) => { messageHandler = handler; }
            });

            // The transport is expected to log the parse failure rather than throw.
            // Silence console.error so the expected diagnostic does not pollute the
            // test log, and assert the diagnostic actually fired.
            const errorSpy = vi.spyOn(console, 'error').mockImplementation(() => { });
            try {
                expect(() => messageHandler('{ invalid json')).not.toThrow();
                expect(errorSpy).toHaveBeenCalledWith(
                    expect.stringContaining('Error parsing message'),
                    expect.any(SyntaxError)
                );
            } finally {
                errorSpy.mockRestore();
            }
        });
    });
});
