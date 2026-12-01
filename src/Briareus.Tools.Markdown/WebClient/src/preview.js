import DOMPurify from 'dompurify';
import { fontStyleCss, readFontStyle } from './fonts.js';
import { createMarkdownImage, imageDataUrl } from './images.js';
import { createMarkdownTokenizer, escapeMarkup } from './markdown-format.js';
import { readWriteMargins } from './ruler.js';
import { styleTable } from './tables.js';

const maximumDocumentLength = 2_000_000;
const maximumDiagrams = 24;
const maximumDiagramLength = 24_000;
const maximumDiagramEdges = 400;
const maximumSvgLength = 4_000_000;
const renderVersions = new WeakMap();
const markdownParser = createMarkdownTokenizer({ linkify: true });
const ordinaryFence = markdownParser.renderer.rules.fence;

let nextDiagramId = 0;
let mermaidModule;
let lastDiagramRender = Promise.resolve();

markdownParser.renderer.rules.fence = (tokens, index, options, environment, renderer) => {
    const token = tokens[index];
    const language = token.info.trim().split(/\s+/, 1)[0];
    if (language.toLowerCase() !== 'mermaid') {
        return ordinaryFence(tokens, index, options, environment, renderer);
    }

    if (environment.diagrams.length === maximumDiagrams) {
        environment.hasAdditionalDiagrams = true;
        return ordinaryFence(tokens, index, options, environment, renderer);
    }

    environment.diagrams.push(token.content);
    return '<figure class="markdown-diagram"><p>Rendering diagram…</p></figure>\n';
};

markdownParser.renderer.rules.link_open = (tokens, index) => {
    const destination = escapeMarkup(tokens[index].attrGet('href') ?? '');
    return `<span class="markdown-link" title="${destination}">`;
};
markdownParser.renderer.rules.link_close = () => '</span>';

markdownParser.renderer.rules.image = (tokens, index, options, environment, renderer) => {
    const token = tokens[index];
    const description = renderer.renderInlineAsText(token.children ?? [], options, environment);
    const source = imageDataUrl(token.attrGet('src'));
    if (source) {
        const image = environment.images.push({ source, alt: description, title: token.attrGet('title') }) - 1;
        return `<span data-briareus-image="${image}"></span>`;
    }
    const altText = description.trim() ? `Image: ${description}` : 'Image';
    return `<span class="markdown-image-description">${escapeMarkup(altText)}</span>`;
};

markdownParser.renderer.rules.table_open = (tokens, index, options, environment, renderer) => {
    const token = tokens[index];
    if (token.meta?.briareusTable) {
        const table = environment.tables.push(token.meta.briareusTable) - 1;
        token.attrSet('data-briareus-table', String(table));
    }
    return renderer.renderToken(tokens, index, options);
};

for (const name of ['th_open', 'td_open']) {
    markdownParser.renderer.rules[name] = (tokens, index, options, _environment, renderer) => {
        const token = tokens[index];
        const alignment = /^text-align:(left|center|right)$/u.exec(token.attrGet('style') ?? '')?.[1];
        if (alignment) token.attrSet('data-briareus-align', alignment);
        return renderer.renderToken(tokens, index, options);
    };
}

/** Renders the latest Markdown document and its Mermaid fences inside the preview element. */
export async function renderPreview(container, markdown) {
    const version = (renderVersions.get(container) ?? 0) + 1;
    renderVersions.set(container, version);
    container.classList.add('markdown-preview-content');

    if (markdown.length > maximumDocumentLength) {
        container.replaceChildren(makeMessage(container, 'This document exceeds the preview size limit.'));
        return;
    }
    const { body, margins } = readWriteMargins(markdown);
    container.style.setProperty('--write-margin-left', `${margins.left}px`);
    container.style.setProperty('--write-margin-right', `${margins.right}px`);
    if (!body.trim()) {
        container.replaceChildren(makeMessage(container, 'Write something to see it here.'));
        return;
    }
    const environment = { diagrams: [], images: [], tables: [], hasAdditionalDiagrams: false };
    const documentHtml = markdownParser.render(body, environment);
    const content = DOMPurify.sanitize(documentHtml, {
        USE_PROFILES: { html: true },
        FORBID_TAGS: ['img', 'video', 'audio', 'source', 'link', 'style', 'form'],
        FORBID_ATTR: ['style', 'src', 'srcset', 'href', 'target', 'ping'],
        RETURN_DOM_FRAGMENT: true
    });
    applyDocumentFormatting(content, container.ownerDocument, environment);
    const figures = [...content.querySelectorAll('figure.markdown-diagram')];
    if (environment.hasAdditionalDiagrams) {
        content.appendChild(makeMessage(container, `The first ${maximumDiagrams} diagrams can render. The remaining diagrams are shown as code.`));
    }
    container.replaceChildren(content);

    for (const [index, figure] of figures.entries()) {
        if (renderVersions.get(container) !== version) {
            return;
        }
        await renderDiagram(figure, environment.diagrams[index]);
    }
}

/** Applies validated document options after scrubbing any document-controlled HTML. */
function applyDocumentFormatting(content, document, environment) {
    for (const span of content.querySelectorAll('span[data-briareus-font]')) {
        const font = readFontStyle(span.dataset.briareusFont);
        if (font) span.style.cssText = fontStyleCss(font);
    }
    for (const span of content.querySelectorAll('span[data-briareus-image]')) {
        const image = environment.images[Number(span.dataset.briareusImage)];
        if (image) {
            const element = createMarkdownImage(document, image.source, image.alt, image.title);
            if (element) span.replaceWith(element);
        }
    }
    for (const table of content.querySelectorAll('table')) {
        const layout = environment.tables[Number(table.dataset.briareusTable)];
        styleTable(table, layout);
    }
    for (const cell of content.querySelectorAll('th[data-briareus-align],td[data-briareus-align]')) {
        const alignment = cell.dataset.briareusAlign;
        if (['left', 'center', 'right'].includes(alignment)) cell.style.textAlign = alignment;
    }
}

/** Creates a plain-text preview notice or an inline diagram error. */
function makeMessage(container, message, className = 'markdown-preview-notice') {
    const paragraph = container.ownerDocument.createElement('p');
    paragraph.className = className;
    paragraph.textContent = message;
    return paragraph;
}

/** Renders a bounded diagram, leaving the rest of the preview available if it fails. */
async function renderDiagram(figure, source) {
    const diagram = source.trim();
    if (diagram.length > maximumDiagramLength) {
        showDiagramError(figure, 'This Mermaid diagram exceeds the size limit.');
        return;
    }
    if (diagram.startsWith('---') || /%%\s*\{/.test(diagram)) {
        showDiagramError(figure, 'Mermaid configuration blocks are disabled in the preview. Remove the frontmatter or directive to render this diagram.');
        return;
    }

    try {
        const svg = await renderDiagramSvg(figure, diagram);
        if (svg && figure.isConnected) {
            const image = await createDiagramImage(figure.ownerDocument, svg);
            figure.replaceChildren(image);
        }
    } catch {
        showDiagramError(figure, 'This Mermaid diagram could not be rendered. Check the syntax in Source.');
    }
}

/** Serializes Mermaid's global configuration and per-diagram render. */
function renderDiagramSvg(figure, diagram) {
    const operation = lastDiagramRender.then(async () => {
        const mermaid = await getMermaid();
        if (!figure.isConnected) {
            return null;
        }

        // Mermaid uses a live layout box to measure text. Its temporary SVG stays outside the preview.
        const document = figure.ownerDocument;
        const workspace = document.createElement('div');
        workspace.inert = true;
        workspace.setAttribute('aria-hidden', 'true');
        workspace.style.cssText = 'position:fixed;inset:0 auto auto -10000px;width:1200px;visibility:hidden;pointer-events:none';
        document.body.appendChild(workspace);

        try {
            const highContrast = document.documentElement.dataset.highContrast === 'true' ||
                document.defaultView.matchMedia('(forced-colors: active)').matches;
            mermaid.initialize(mermaidOptions(highContrast));
            const { svg } = await mermaid.render(`briareus-diagram-${++nextDiagramId}`, diagram, workspace);
            return svg;
        } finally {
            workspace.remove();
        }
    });
    lastDiagramRender = operation.catch(() => {});
    return operation;
}

/** Loads the bundled renderer only when a preview contains a supported Mermaid fence. */
function getMermaid() {
    mermaidModule ??= import('mermaid').then(module => module.default);
    return mermaidModule;
}

/** Defines the editor-controlled Mermaid configuration and accessible colors. */
function mermaidOptions(highContrast) {
    const palette = highContrast
        ? { background: '#000000', node: '#101010', border: '#ffffff', text: '#ffffff' }
        : { background: '#17212d', node: '#233b45', border: '#83d8c8', text: '#eef4fb' };

    return {
        startOnLoad: false,
        securityLevel: 'strict',
        suppressErrorRendering: true,
        htmlLabels: false,
        maxTextSize: maximumDiagramLength,
        maxEdges: maximumDiagramEdges,
        theme: 'base',
        themeVariables: {
            darkMode: true,
            background: palette.background,
            primaryColor: palette.node,
            primaryBorderColor: palette.border,
            primaryTextColor: palette.text,
            lineColor: palette.border,
            textColor: palette.text,
            fontFamily: 'Segoe UI, sans-serif'
        }
    };
}

/** Loads sanitized SVG as an image so diagram markup and CSS cannot become part of the editor page. */
async function createDiagramImage(document, svgText) {
    if (svgText.length > maximumSvgLength) {
        throw new Error('The rendered SVG exceeds the preview size limit.');
    }

    const fragment = DOMPurify.sanitize(svgText, {
        USE_PROFILES: { svg: true },
        FORBID_TAGS: ['foreignobject', 'image', 'a', 'animate', 'animatecolor', 'animatemotion', 'animatetransform', 'set'],
        FORBID_ATTR: ['href', 'xlink:href', 'src', 'srcset'],
        RETURN_DOM_FRAGMENT: true
    });
    const svg = fragment.querySelector('svg');
    if (!svg) {
        throw new Error('The diagram renderer did not produce an SVG image.');
    }

    const title = svg.querySelector(':scope > title')?.textContent?.trim() || 'Mermaid diagram';
    const description = svg.querySelector(':scope > desc')?.textContent?.trim();
    const image = document.createElement('img');
    image.alt = description ? `${title}. ${description}` : title;
    image.draggable = false;

    // Convert percentage-based SVG dimensions to intrinsic dimensions without changing aspect ratio.
    const viewBox = svg.getAttribute('viewBox')?.trim().split(/[\s,]+/).map(Number);
    if (viewBox?.length === 4 && viewBox.every(Number.isFinite) && viewBox[2] > 0 && viewBox[3] > 0) {
        const scale = Math.min(1, 4096 / Math.max(viewBox[2], viewBox[3]));
        svg.setAttribute('width', String(Math.max(1, Math.ceil(viewBox[2] * scale))));
        svg.setAttribute('height', String(Math.max(1, Math.ceil(viewBox[3] * scale))));
    }

    const svgImage = new Blob([new XMLSerializer().serializeToString(svg)], { type: 'image/svg+xml' });
    const url = URL.createObjectURL(svgImage);
    try {
        image.src = url;
        await image.decode();
        return image;
    } finally {
        URL.revokeObjectURL(url);
    }
}

/** Replaces an individual diagram with its readable failure state. */
function showDiagramError(figure, message) {
    figure.replaceChildren(makeMessage(figure, message, 'markdown-diagram-error'));
}
