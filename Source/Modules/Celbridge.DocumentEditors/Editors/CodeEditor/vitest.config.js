import { defineConfig } from 'vitest/config';
import { fileURLToPath } from 'node:url';

export default defineConfig({
    test: {
        include: ['tests/**/*.test.js'],
        environment: 'jsdom',
        alias: {
            '/assets/celbridge-client/celbridge.js':
                fileURLToPath(new URL('./tests/fixtures/celbridge-stub.js', import.meta.url)),
            '/assets/celbridge-client/api/document-api.js':
                fileURLToPath(new URL('./tests/fixtures/document-api-stub.js', import.meta.url)),
            '/assets/celbridge-client/ui/find-bar.js':
                fileURLToPath(new URL('./tests/fixtures/find-bar-stub.js', import.meta.url)),
            // The localization module uses only a table of strings and the DOM, so jsdom runs the real module.
            '/assets/celbridge-client/localization.js':
                fileURLToPath(new URL(
                    '../../../../Core/Celbridge.WebHost/Web/celbridge-client/localization.js',
                    import.meta.url)),
            // The Monaco modules run as-is, and import the stub as the client.
            '../celbridge.js':
                fileURLToPath(new URL('./tests/fixtures/celbridge-stub.js', import.meta.url)),
            '/assets/celbridge-client/ui/monaco.js':
                fileURLToPath(new URL(
                    '../../../../Core/Celbridge.WebHost/Web/celbridge-client/ui/monaco.js',
                    import.meta.url)),
            '/assets/celbridge-client/ui/monaco-themes.js':
                fileURLToPath(new URL(
                    '../../../../Core/Celbridge.WebHost/Web/celbridge-client/ui/monaco-themes.js',
                    import.meta.url)),
            // The platform check reads nothing but the navigator, so it runs as-is under jsdom.
            '/assets/celbridge-client/platform.js':
                fileURLToPath(new URL(
                    '../../../../Core/Celbridge.WebHost/Web/celbridge-client/platform.js',
                    import.meta.url)),
            // The splitter gesture talks to nothing but the DOM, so it runs as-is under jsdom.
            '/assets/celbridge-client/ui/splitter.js':
                fileURLToPath(new URL(
                    '../../../../Core/Celbridge.WebHost/Web/celbridge-client/ui/splitter.js',
                    import.meta.url))
        }
    }
});
