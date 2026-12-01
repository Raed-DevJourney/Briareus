import MarkdownIt from "markdown-it";
import { defaultMarkdownParser, defaultMarkdownSerializer } from "prosemirror-markdown";

const semanticParser = new MarkdownIt({ html: true, linkify: false, typographer: false });
const frontMatter = /^(---|\+\+\+)[ \t]*\r?\n[\s\S]*?\r?\n\1(?:[ \t]*\r?\n|[ \t]*$)/u;

/** Serializes a visual document as ordinary CommonMark text. */
export function serializeWriteDocument(document) {
    return defaultMarkdownSerializer.serialize(document);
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

    const document = defaultMarkdownParser.parse(markdown);
    const outputTokens = semanticParser.parse(serializeWriteDocument(document), {});
    return signature(inputTokens) === signature(outputTokens) ? document : null;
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
            token.children ? projectTokens(token.children) : token.content
        ]);
    }
    return result;
}
