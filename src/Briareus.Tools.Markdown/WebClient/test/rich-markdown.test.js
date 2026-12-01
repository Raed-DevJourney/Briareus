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

test("round-trips pipe tables with alignment, borders, and column widths", () => {
    const markdown = "| Field | Value |\n| :--- | ---: |\n| One \\| Two | **Three** |\n\n<!-- briareus-table width=80 border=2 cols=120,0 -->";
    const document = parseWriteDocument(markdown);
    assert.ok(document);
    const table = document.firstChild;
    assert.equal(table.type.name, "table");
    assert.equal(table.attrs.width, 80);
    assert.equal(table.attrs.border, 2);
    assert.deepEqual(table.firstChild.firstChild.attrs.colwidth, [120]);
    assert.equal(table.firstChild.lastChild.attrs.alignment, "right");
    assert.equal(table.lastChild.firstChild.textContent, "One | Two");
    assert.ok(document.eq(parseWriteDocument(serializeWriteDocument(document))));
});

test("round-trips font styles while retaining inline Markdown emphasis", () => {
    const markdown = 'Test **<span data-briareus-font="family=georgia size=24 color=e38c58">styled text</span>**';
    const document = parseWriteDocument(markdown);
    assert.ok(document);
    const text = document.firstChild.lastChild;
    assert.deepEqual(text.marks.map(mark => mark.type.name), ["strong", "font_style"]);
    assert.equal(text.marks[1].attrs.color, "e38c58");
    assert.equal(serializeWriteDocument(document), markdown);
});

for (const [name, markdown] of [
    ["HTML", "Visible paragraph.\n\n<div data-key=\"value\">Keep this HTML</div>"],
    ["inline HTML", "Keep <span>this markup</span> in the document."],
    ["reference definitions", "Keep this definition.\n\n[api]: https://example.com/api"],
    ["front matter", "---\ntitle: Project\n---\n\nHello."],
    ["strikethrough", "This is ~~deleted~~."],
    ["invalid font metadata", '<span data-briareus-font="family=bad-url">Keep this markup</span>'],
    ["task lists", "- [x] First"]
]) {
    test(`protects ${name} in source mode`, () => {
        assert.equal(parseWriteDocument(markdown), null);
    });
}
