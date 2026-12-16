import { defineConfig } from 'vitest/config';
import { fileURLToPath } from 'node:url';

export default defineConfig({
    test: {
        include: ['tests/**/*.test.js'],
        environment: 'jsdom',
        alias: {
            // These modules use only the DOM and the navigator, so jsdom runs the real modules.
            '/assets/celbridge-client/localization.js':
                fileURLToPath(new URL(
                    '../../../../Core/Celbridge.WebHost/Web/celbridge-client/localization.js',
                    import.meta.url)),
            '/assets/celbridge-client/platform.js':
                fileURLToPath(new URL(
                    '../../../../Core/Celbridge.WebHost/Web/celbridge-client/platform.js',
                    import.meta.url))
        }
    }
});
