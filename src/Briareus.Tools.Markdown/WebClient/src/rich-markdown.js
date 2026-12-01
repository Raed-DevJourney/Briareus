import { MarkdownParser, MarkdownSerializer, defaultMarkdownParser, defaultMarkdownSerializer, schema } from "prosemirror-markdown";
import { Schema } from "prosemirror-model";
import { fontStyleMark, readFontStyle, writeFontStyle } from "./fonts.js";
import { createMarkdownTokenizer } from "./markdown-format.js";
import { serializeTable, tableNodeSpecs } from "./tables.js";

/** The visual schema adds persisted fonts and pipe tables to the shared CommonMark nodes. */
export const editorSchema = new Schema({
    nodes: schema.spec.nodes.append(tableNodeSpecs),
    marks: schema.spec.marks.addToEnd("font_style", fontStyleMark)
});

const semanticParser = createMarkdownTokenizer();
const frontMatter = /^(---|\+\+\+)[ \t]*\r?\n[\s\S]*?\r?\n\1(?:[ \t]*\r?\n|[ \t]*$)/u;
const parser = new MarkdownParser(editorSchema, {
    parse(tokens) { return wrapTableCellText(tokens); }
}, {
    ...defaultMarkdownParser.tokens,
    table: { block: "table", getAttrs: token => token.meta?.briareusTable ?? null },
    thead: { ignore: true },
    tbody: { ignore: true },
    tr: { block: "table_row" },
    th: { block: "table_header", getAttrs: cellAttributes },
    td: { block: "table_cell", getAttrs: cellAttributes },
    font_style: { mark: "font_style", getAttrs: token => readFontStyle(token.attrGet("data-briareus-font")) }
});
const serializer = new MarkdownSerializer({
    ...defaultMarkdownSerializer.nodes,
    table: serializeTable
}, {
    ...defaultMarkdownSerializer.marks,
    font_style: {
        open: (_state, mark) => `<span data-briareus-font="${writeFontStyle(mark.attrs)}">`,
        close: "</span>"
    }
});

/** Serializes the visual document as Markdown with layout metadata where needed. */
export function serializeWriteDocument(document) {
    return serializer.serialize(document);
}

/**
 * Returns a visual document only when Markdown semantics survive the visual editor's round trip.
 * Extensions it cannot preserve stay editable in Source mode.
 */
export function parseWriteDocument(markdown) {
    if (frontMatter.test(markdown)) return null;

    const environment = {};
    const inputTokens = semanticParser.parse(markdown, environment);
    if (environment.references || inputTokens.some(hasRawHtml)) return null;

    try {
        const document = parser.parse(inputTokens);
        const outputTokens = semanticParser.parse(serializeWriteDocument(document), {});
        return signature(inputTokens) === signature(outputTokens) ? document : null;
    } catch {
        return null;
    }
}

/** Supplies the paragraph wrappers and stored column sizes expected by ProseMirror table cells. */
function wrapTableCellText(tokens) {
    const result = [];
    let layout;
    let column = 0;
    for (const token of tokens) {
        if (token.type === "table_open") layout = token.meta?.briareusTable;
        if (token.type === "tr_open") column = 0;
        if (token.type === "th_open" || token.type === "td_open") {
            const cell = new token.constructor(token.type, token.tag, token.nesting);
            cell.attrs = token.attrs;
            cell.meta = { columnWidth: layout?.cols[column++] };
            result.push(cell, new token.constructor("paragraph_open", "p", 1));
        } else {
            if (token.type === "th_close" || token.type === "td_close") {
                result.push(new token.constructor("paragraph_close", "p", -1));
            }
            result.push(token);
        }
    }
    return result;
}

/** Reads the alignment from a GFM delimiter and the width assigned to this column. */
function cellAttributes(token) {
    const alignment = /^text-align:(left|center|right)$/u.exec(token.attrGet("style") ?? "")?.[1] ?? null;
    return { alignment, colwidth: token.meta.columnWidth ? [token.meta.columnWidth] : null };
}

/** Detects HTML that the visual editor cannot safely round-trip. */
function hasRawHtml(token) {
    return token.type === "html_block" || token.type === "html_inline" || token.children?.some(hasRawHtml);
}

/** Compares content and structure while allowing equivalent Markdown delimiters and soft wrapping. */
function signature(tokens) {
    return JSON.stringify(projectTokens(tokens));
}

/** Projects rendered semantics, retaining extension tokens and significant text. */
function projectTokens(tokens) {
    const result = [];
    for (const token of tokens) {
        const previous = result.at(-1);
        if (token.type === "text" || token.type === "softbreak") {
            const value = token.type === "softbreak" ? " " : token.content;
            if (previous?.[0] === "text") previous[1] += value;
            else result.push(["text", value]);
            continue;
        }

        if (token.type === "inline") {
            const taskMarker = token.content.match(/^\[[ xX]\](?=\s|$)/u)?.[0];
            result.push(["inline", projectTokens(token.children ?? []), taskMarker]);
            continue;
        }

        const type = token.type === "fence" && !token.info.trim() ? "code_block" : token.type;
        const attributes = token.attrs?.slice().sort(([a], [b]) => a.localeCompare(b));
        result.push([
            type,
            token.tag,
            token.hidden,
            attributes ?? [],
            token.info.trim(),
            token.meta?.briareusTable ?? null,
            token.children ? projectTokens(token.children) : token.content
        ]);
    }
    return result;
}
