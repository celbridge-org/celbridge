import { readdirSync, readFileSync } from 'node:fs';
import { describe, it, expect } from 'vitest';

const monacoFolder = new URL('../../monaco/vs/', import.meta.url);
const sharedStyles = readFileSync(new URL('../ui/monaco.css', import.meta.url), 'utf8');

// Colors that only VS Code's own workbench registers. Monaco's stylesheet uses them for parts that Celbridge
// doesn't show, so they stay undefined.
const workbenchColors = [
    '--vscode-banner-background',
    '--vscode-banner-foreground',
    '--vscode-banner-iconForeground',
    '--vscode-chat-requestBubbleBackground',
    '--vscode-editorGutter-itemBackground',
    '--vscode-editorGutter-itemGlyphForeground',
    '--vscode-gitDecoration-addedResourceForeground',
    '--vscode-gitDecoration-deletedResourceForeground',
    '--vscode-gitDecoration-modifiedResourceForeground',
    '--vscode-panel-border',
    '--vscode-sideBarSectionHeader-background'
];

// The workers draw nothing, so their scripts are left out.
function readMonaco(extension) {
    return readdirSync(monacoFolder, { recursive: true })
        .filter((path) => path.endsWith(extension) && !path.includes('worker'))
        .map((path) => readFileSync(new URL(path.replaceAll('\\', '/'), monacoFolder), 'utf8'))
        .join('\n');
}

function findAll(text, pattern) {
    return new Set([...text.matchAll(pattern)].map((match) => match[1]));
}

describe('Monaco\'s style variables', () => {
    const styles = readMonaco('.css');
    const scripts = readMonaco('.js');

    // Monaco sets a variable in its stylesheet, or by its quoted name in a script. Monaco's theme sets one for each
    // color that Monaco registers, for example --vscode-menu-background for 'menu.background'. Monaco builds the
    // names of its icon variables from the icons' names.
    function isSetByMonaco(name) {
        const colorId = name.replace('--vscode-', '').replaceAll('-', '.');

        return name.startsWith('--vscode-icon-')
            || new RegExp(`${name}\\s*:`).test(styles)
            || scripts.includes(`"${name}"`)
            || scripts.includes(`"${colorId}"`);
    }

    it('are each set by Monaco or by the shared styles, where Monaco has no fallback', () => {
        const used = findAll(`${styles}\n${scripts}`, /var\(\s*(--vscode-[\w-]+)\s*\)/g);
        const shared = findAll(sharedStyles, /(--vscode-[\w-]+)\s*:/g);
        expect(used.size).toBeGreaterThan(100);

        const missing = [...used].filter((name) => !shared.has(name) && !isSetByMonaco(name));

        expect(missing.sort()).toEqual(workbenchColors);
    });

    // Monaco registers the menu's border color with no value, and its fallback for the color is not valid CSS.
    it('include a color for the border of the context menu', () => {
        expect(sharedStyles).toMatch(/--vscode-menu-border:\s*var\(--vscode-editorWidget-border\);/);
    });

    it('are set on the elements that carry Monaco\'s theme colors', () => {
        const selector = '.monaco-editor, .monaco-diff-editor, .monaco-component {';

        expect(scripts).toContain(selector);
        expect(sharedStyles.replace(/,\s+/g, ', ')).toContain(selector);
    });
});
