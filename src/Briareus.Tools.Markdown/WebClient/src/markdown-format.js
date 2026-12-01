import MarkdownIt from "markdown-it";
import { readFontStyle, writeFontStyle } from "./fonts.js";
import { readTableMetadata } from "./tables.js";

const fontSpan = /^<span data-briareus-font="([^"<>]{1,100})">$/u;
const spanOpening = /^<span(?:\s[^>]*)?>$/iu;
const spanClosing = /^<\/span\s*>$/iu;
const escapedCharacters = { "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;" };

/** Creates the shared Markdown dialect. Arbitrary HTML remains text in the preview. */
export function createMarkdownTokenizer(options = {}) {
    const markdown = new MarkdownIt({ html: true, linkify: false, typographer: false, ...options });
    markdown.core.ruler.after("inline", "briareus_format", state => {
        recognizeTableOptions(state.tokens);
        state.tokens.forEach((token, index, tokens) => {
            if (token.type !== "inline") return;
            const inCell = ["td_open", "th_open"].includes(tokens[index - 1]?.type);
            recognizeInlineFormatting(token.children, inCell);
        });
    });
    markdown.renderer.rules.html_block = (tokens, index) =>
        `<p class="markdown-raw-html">${escapeMarkup(tokens[index].content)}</p>\n`;
    markdown.renderer.rules.html_inline = (tokens, index) => escapeMarkup(tokens[index].content);
    markdown.renderer.rules.font_style_open = (tokens, index) =>
        `<span data-briareus-font="${escapeMarkup(tokens[index].attrGet("data-briareus-font"))}">`;
    markdown.renderer.rules.font_style_close = () => "</span>";
    return markdown;
}

/** Escapes text used in generated HTML fragments. */
export function escapeMarkup(text) {
    return text.replace(/[&<>"]/g, character => escapedCharacters[character]);
}

/** Recognizes paired Briareus font spans and line breaks inside pipe-table cells. */
function recognizeInlineFormatting(children, inCell) {
    const spans = [];
    for (const token of children) {
        if (token.type !== "html_inline") continue;
        if (inCell && token.content === "<br>") {
            token.type = "hardbreak";
            token.tag = "br";
            token.content = "";
        } else if (spanOpening.test(token.content) && !token.content.endsWith("/>")) {
            const attributes = token.content.match(fontSpan)?.[1];
            spans.push({ opening: token, font: attributes ? readFontStyle(attributes) : null });
        } else if (spanClosing.test(token.content)) {
            const span = spans.pop();
            if (span?.font && token.content === "</span>") {
                span.opening.type = "font_style_open";
                span.opening.tag = "span";
                span.opening.nesting = 1;
                span.opening.attrSet("data-briareus-font", writeFontStyle(span.font));
                span.opening.content = "";
                token.type = "font_style_close";
                token.tag = "span";
                token.nesting = -1;
                token.content = "";
            }
        }
    }
}

/** Associates an optional adjacent layout comment with its pipe table. */
function recognizeTableOptions(tokens) {
    let table = null;
    let columns = 0;
    let headerRow = false;
    for (let index = 0; index < tokens.length; index++) {
        const token = tokens[index];
        switch (token.type) {
            case "table_open":
                table = token;
                columns = 0;
                break;
            case "thead_open":
                headerRow = true;
                break;
            case "thead_close":
                headerRow = false;
                break;
            case "th_open":
                if (headerRow) columns++;
                break;
            case "table_close": {
                const comment = tokens[index + 1];
                const layout = comment?.type === "html_block" && comment.level === token.level
                    ? readTableMetadata(comment.content.trim()) : null;
                if (table && layout && (layout.cols.length === 0 || layout.cols.length === columns)) {
                    if (layout.width !== 100 || layout.border !== 1 || layout.cols.some(Boolean)) {
                        const cols = layout.cols.some(Boolean) ? layout.cols : [];
                        table.meta = { ...table.meta, briareusTable: { width: layout.width, border: layout.border, cols } };
                    }
                    tokens.splice(index + 1, 1);
                }
                table = null;
                break;
            }
        }
    }
}
