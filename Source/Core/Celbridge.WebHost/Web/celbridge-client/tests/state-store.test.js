// @vitest-environment jsdom

import { describe, it, expect, afterEach } from 'vitest';
import { computePageZoom, createAppStateStore, createViewStateStore, pageZoom } from '../core/state-store.js';

// A fake RPC transport. The test sends each host notification by hand.
function createTransport() {
    const listeners = {};

    return {
        addEventListener(method, listener) {
            (listeners[method] ??= []).push(listener);
        },
        send(method, snapshot) {
            for (const listener of listeners[method] ?? []) {
                listener(snapshot);
            }
        },
    };
}

function setDevicePixelRatio(ratio) {
    Object.defineProperty(window, 'devicePixelRatio', { value: ratio, configurable: true });
}

describe('computePageZoom', () => {
    it('is 1 when the engine adds nothing to the host scale', () => {
        expect(computePageZoom(2, 2)).toBe(1);
    });

    it('is the Windows text size the engine folded into devicePixelRatio', () => {
        expect(computePageZoom(1.875, 1.5)).toBe(1.25);
    });

    it('is the macOS document zoom level the engine folded into devicePixelRatio', () => {
        expect(computePageZoom(3, 2)).toBe(1.5);
        expect(computePageZoom(4.5, 2)).toBe(2.25);
    });

    it('reaches the largest macOS Text Size at the largest document zoom level', () => {
        expect(computePageZoom(14.029411315917969, 2)).toBe(7.0147);
    });

    it('rounds away the single-precision error of a zoomed devicePixelRatio', () => {
        expect(computePageZoom(2.200000047683716, 2)).toBe(1.1);
    });

    it('is 1 until the host publishes its scale', () => {
        expect(computePageZoom(2, 0)).toBe(1);
    });

    it('is 1 when the factor is not a plausible scale', () => {
        expect(computePageZoom(20, 2)).toBe(1);
        expect(computePageZoom(0.5, 2)).toBe(1);
    });
});

describe('pageZoom', () => {
    afterEach(() => {
        setDevicePixelRatio(1);
    });

    it('follows devicePixelRatio over the host scale, and calls its handlers once for each change', () => {
        const transport = createTransport();
        createAppStateStore(transport);
        createViewStateStore(transport);
        const changes = [];
        pageZoom.onChanged(() => changes.push(pageZoom.current));

        setDevicePixelRatio(2);
        transport.send('appState/changed', { rasterizationScale: '2' });

        expect(pageZoom.current).toBe(1);
        expect(changes).toEqual([]);

        setDevicePixelRatio(3);
        transport.send('viewState/changed', { documentZoom: '1.5' });
        transport.send('viewState/changed', { documentZoom: '1.5', writable: 'Writable' });

        expect(pageZoom.current).toBe(1.5);
        expect(document.documentElement.style.getPropertyValue('--cel-page-zoom')).toBe('1.5');
        expect(changes).toEqual([1.5]);
    });
});
