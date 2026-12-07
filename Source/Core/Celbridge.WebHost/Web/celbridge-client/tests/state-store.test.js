import { describe, it, expect } from 'vitest';
import { computePageZoom } from '../core/state-store.js';

describe('computePageZoom', () => {
    it('is 1 when the engine adds nothing to the host scale', () => {
        expect(computePageZoom(2, 2, 1)).toBe(1);
    });

    it('is the extra factor the engine applied, for example the Windows text size', () => {
        expect(computePageZoom(1.875, 1.5, 1)).toBe(1.25);
    });

    it('leaves out a document zoom the engine folded into devicePixelRatio', () => {
        expect(computePageZoom(3, 2, 1.5)).toBe(1);
        expect(computePageZoom(6, 2, 3)).toBe(1);
        expect(computePageZoom(1.5, 2, 0.75)).toBe(1);
    });

    it('rounds away the single-precision error of a zoomed devicePixelRatio', () => {
        expect(computePageZoom(2.200000047683716, 2, 1.1)).toBe(1);
    });

    it('keeps the text size when a document zoom is applied on top of it', () => {
        expect(computePageZoom(1.875 * 2, 1.5, 2)).toBe(1.25);
    });

    it('is 1 until the host publishes its scale', () => {
        expect(computePageZoom(2, 0, 1)).toBe(1);
    });

    it('is 1 when the factor is not a plausible scale', () => {
        expect(computePageZoom(20, 2, 1)).toBe(1);
        expect(computePageZoom(0.5, 2, 1)).toBe(1);
    });
});
