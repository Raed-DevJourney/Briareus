import assert from "node:assert/strict";
import test from "node:test";
import { parseWriteDocument, serializeWriteDocument } from "../src/rich-markdown.js";

test("formats a visual prose document as CommonMark", () => {
    const markdown = "# Plan\n\nThis is **bold** and _italic_.\n\n- First\n- Second\n";
    const document = parseWriteDocument(markdown);
    assert.ok(document);
    assert.equal(document.child(0).type.name, "heading");
    assert.match(serializeWriteDocument(document), /\*\*bold\*\*/u);
    assert.match(serializeWriteDocument(document), /First/u);
});

test("keeps Mermaid code intact in visual mode", () => {
    const markdown = "A diagram.\n\n```mermaid\nflowchart TD\n  A --> B\n```";
    const document = parseWriteDocument(markdown);
    assert.ok(document);
    assert.match(serializeWriteDocument(document), /```mermaid\nflowchart TD\n  A --> B\n```/u);
});

test("supports alternate delimiters and wrapped paragraphs", () => {
    const markdown = "A heading\n=========\n\nA wrapped\nparagraph with *emphasis*.\n\n+ One\n+ Two\n";
    assert.ok(parseWriteDocument(markdown));
});

for (const [name, markdown] of [
    ["HTML", "Visible paragraph.\n\n<div data-key=\"value\">Keep this HTML</div>"],
    ["inline HTML", "Keep <span>this markup</span> in the document."],
    ["reference definitions", "Keep this definition.\n\n[api]: https://example.com/api"],
    ["front matter", "---\ntitle: Project\n---\n\nHello."],
    ["strikethrough", "This is ~~deleted~~."],
    ["tables", "| Field | Value |\n| --- | --- |\n| One | Two |"],
    ["task lists", "- [x] First"]
]) {
    test(`protects ${name} in source mode`, () => {
        assert.equal(parseWriteDocument(markdown), null);
    });
}
