import { keymap } from "prosemirror-keymap";
import { MarkdownSerializerState } from "prosemirror-markdown";
import { Selection } from "prosemirror-state";
import { columnResizing, goToNextCell, tableEditing, tableNodes, TableView } from "prosemirror-tables";

const defaultWidth = 100;
const defaultBorder = 1;
const minColumnWidth = 48;
const maxColumnWidth = 4096;
const maxNewRows = 50;
const maxNewColumns = 20;
const metadataPattern = /^<!-- briareus-table width=([0-9]{1,3}) border=([0-9])(?: cols=([0-9]{1,4}(?:,[0-9]{1,4})*))? -->$/u;

const baseNodes = tableNodes({
    tableGroup: "block",
    cellContent: "paragraph",
    cellAttributes: {
        alignment: {
            default: null,
            getFromDOM: element => readAlignment(element.style.textAlign),
            setDOMAttr(value, attrs) {
                const alignment = readAlignment(value);
                if (alignment) attrs.style = `${attrs.style ?? ""}text-align:${alignment};`;
            }
        }
    }
});

/** Defines a rectangular table compatible with GitHub Flavored Markdown. */
export const tableNodeSpecs = {
    ...baseNodes,
    table: {
        ...baseNodes.table,
        attrs: { width: { default: defaultWidth }, border: { default: defaultBorder } },
        parseDOM: [{
            tag: "table",
            getAttrs: element => ({
                width: boundedNumber(Number(element.dataset.brWidth), 10, 100, defaultWidth),
                border: boundedNumber(Number(element.dataset.brBorder), 0, 8, defaultBorder)
            })
        }],
        toDOM: node => ["table", { "data-br-width": tableWidth(node.attrs), "data-br-border": tableBorder(node.attrs) }, ["tbody", 0]]
    },
    table_cell: rectangularCell(baseNodes.table_cell),
    table_header: rectangularCell(baseNodes.table_header)
};

/** Applies a bounded integer policy to pasted or model-provided dimensions. */
function boundedNumber(value, min, max, fallback) {
    return Number.isInteger(value) && value >= min && value <= max ? value : fallback;
}

/** Returns the table's effective width as a percentage. */
function tableWidth(attrs) {
    return boundedNumber(attrs.width, 10, 100, defaultWidth);
}

/** Returns the table's effective border width in pixels. */
function tableBorder(attrs) {
    return boundedNumber(attrs.border, 0, 8, defaultBorder);
}

/** Returns an alignment supported by GFM pipe tables. */
function readAlignment(value) {
    return value === "left" || value === "center" || value === "right" ? value : null;
}

/** Treats externally pasted HTML cells as individual GFM cells. */
function rectangularCell(spec) {
    return {
        ...spec,
        parseDOM: spec.parseDOM.map(rule => ({
            ...rule,
            getAttrs(element) {
                const attrs = rule.getAttrs(element);
                const width = boundedNumber(attrs.colwidth?.[0], minColumnWidth, maxColumnWidth, 0);
                return { ...attrs, colspan: 1, rowspan: 1, colwidth: width ? [width] : null };
            }
        }))
    };
}

/** Reads only the explicitly supported table metadata from a full HTML comment. */
export function readTableMetadata(comment) {
    const match = metadataPattern.exec(comment.trim());
    if (!match) return null;
    const width = boundedNumber(Number(match[1]), 10, 100, null);
    const border = boundedNumber(Number(match[2]), 0, 8, null);
    const cols = match[3]?.split(",").map(Number) ?? [];
    if (width === null || border === null || cols.some(value => value !== 0 && (value < minColumnWidth || value > maxColumnWidth))) {
        return null;
    }
    return { width, border, cols };
}

/** Writes a GFM table and optional visual properties without exposing raw style declarations. */
export function serializeTable(state, table) {
    const header = table.firstChild;
    const dividers = [];
    const columns = [];
    header.forEach(cell => {
        const alignment = readAlignment(cell.attrs.alignment);
        dividers.push({ left: ":---", center: ":---:", right: "---:" }[alignment] ?? "---");
        columns.push(Math.min(cell.attrs.colwidth?.[0] ?? 0, maxColumnWidth));
    });

    table.forEach((row, _offset, index) => {
        const contents = [];
        row.forEach(cell => contents.push(serializeCell(state, cell.firstChild)));
        writeRow(state, contents);
        if (index === 0) writeRow(state, dividers);
    });

    const width = tableWidth(table.attrs);
    const border = tableBorder(table.attrs);
    const hasColumnWidths = columns.some(Boolean);
    if (width !== defaultWidth || border !== defaultBorder || hasColumnWidths) {
        state.closeBlock(table);
        const widths = hasColumnWidths ? ` cols=${columns.join(",")}` : "";
        state.write(`<!-- briareus-table width=${width} border=${border}${widths} -->`);
    }
    state.closeBlock(table);
}

/** Serializes the inline content before escaping structural pipe characters for a GFM cell. */
function serializeCell(state, paragraph) {
    const nodes = { ...state.nodes, hard_break: output => output.write("<br>") };
    const inline = new MarkdownSerializerState(nodes, state.marks, { ...state.options });
    inline.renderInline(paragraph, false);
    return inline.out.trim().replaceAll("|", "\\|");
}

/** Writes one row, retaining the serializer's enclosing list or quote indentation. */
function writeRow(state, cells) {
    state.write(`| ${cells.join(" | ")} |`);
    state.ensureNewLine();
}

/** Applies validated table settings to an already-sanitized preview table. */
export function styleTable(table, attrs = {}) {
    table.classList.add("markdown-sized-table");
    table.style.setProperty("--briareus-table-width", `${tableWidth(attrs)}%`);
    table.style.setProperty("--briareus-table-border", `${tableBorder(attrs)}px`);
    if (!attrs.cols?.some(Boolean)) return;

    const group = table.ownerDocument.createElement("colgroup");
    for (const width of attrs.cols) {
        const column = table.ownerDocument.createElement("col");
        if (boundedNumber(width, minColumnWidth, maxColumnWidth, 0)) column.style.width = `${width}px`;
        group.append(column);
    }
    table.prepend(group);
}

/** Supplies the editor table's border and width alongside ProseMirror's column resizing. */
class ConfigurableTableView extends TableView {
    /** Creates a table view and applies its settings. */
    constructor(node, cellWidth) {
        super(node, cellWidth);
        this.applySettings(node);
    }

    /** Refreshes both the resizable columns and the surrounding table settings. */
    update(node) {
        if (!super.update(node)) return false;
        this.applySettings(node);
        return true;
    }

    /** Keeps layout-only changes outside the document mutation observer. */
    ignoreMutation(record) {
        return (record.type === "attributes" && record.target === this.dom) || super.ignoreMutation(record);
    }

    /** Applies only bounded layout properties. */
    applySettings(node) {
        this.dom.style.setProperty("--briareus-table-width", `${tableWidth(node.attrs)}%`);
        this.table.style.setProperty("--briareus-table-border", `${tableBorder(node.attrs)}px`);
    }
}

/** Adds table editing, keyboard traversal, and drag handles without affecting prose. */
export const tablePlugins = [
    columnResizing({ cellMinWidth: minColumnWidth, defaultCellMinWidth: minColumnWidth, View: ConfigurableTableView }),
    keymap({
        Tab: goToNextCell(1),
        "Shift-Tab": goToNextCell(-1),
        Enter: state => !!locateTable(state),
        "Shift-Enter": state => !!locateTable(state)
    }),
    tableEditing()
];

/** Adds an accessible table button and properties dialog to the writing toolbar. */
export function attachTableControls(toolbar, view) {
    const owner = toolbar.ownerDocument;
    const group = owner.createElement("div");
    group.className = "format-group";
    group.innerHTML = `<button type="button" class="markdown-table-button" id="markdown-table-button" aria-haspopup="dialog">
        <svg viewBox="0 0 24 24" aria-hidden="true"><rect x="3" y="4" width="18" height="16" rx="2"/><path d="M3 9h18M3 14h18M9 4v16M15 4v16"/></svg>
        <span>Table</span>
    </button>`;
    toolbar.append(group);
    const button = group.firstElementChild;

    const dialog = owner.createElement("dialog");
    dialog.setAttribute("aria-labelledby", "markdown-table-title");
    dialog.innerHTML = `<form>
        <h2 id="markdown-table-title">Insert table</h2>
        <div class="markdown-table-fields">
            <label>Rows <input name="rows" type="number" min="1" value="3" required title="Number of rows, including the header"></label>
            <label>Columns <input name="columns" type="number" min="1" value="3" required title="Number of columns"></label>
            <label>Table width (%) <input name="width" type="number" min="10" max="100" value="100" required title="Percentage of the writing area used by the table"></label>
            <label>Border width (px) <input name="border" type="number" min="0" max="8" value="1" required title="Thickness of every cell border. Zero hides borders."></label>
        </div>
        <p class="markdown-table-error" role="alert" hidden></p>
        <div class="dialog-actions">
            <button type="button" class="markdown-table-cancel" title="Close without changing the table">Cancel</button>
            <button type="submit" class="action-button" title="Apply these table settings">Insert table</button>
        </div>
    </form>`;
    owner.body.append(dialog);
    const form = dialog.firstElementChild;
    const title = dialog.querySelector("h2");
    const apply = dialog.querySelector("[type=submit]");
    const error = dialog.querySelector("[role=alert]");
    const fields = Object.fromEntries(["rows", "columns", "width", "border"].map(name => [name, form.elements.namedItem(name)]));
    let table;

    button.addEventListener("mousedown", event => event.preventDefault());
    button.addEventListener("click", () => {
        table = locateTable(view.state);
        const rows = table?.node.childCount ?? 3;
        const columns = table?.node.firstChild.childCount ?? 3;
        fields.rows.max = String(Math.max(maxNewRows, rows));
        fields.columns.max = String(Math.max(maxNewColumns, columns));
        fields.rows.value = String(rows);
        fields.columns.value = String(columns);
        fields.width.value = String(tableWidth(table?.node.attrs ?? {}));
        fields.border.value = String(tableBorder(table?.node.attrs ?? {}));
        title.textContent = table ? "Edit table" : "Insert table";
        apply.textContent = table ? "Apply changes" : "Insert table";
        error.hidden = true;
        dialog.showModal();
        fields.rows.focus();
        fields.rows.select();
    });

    dialog.querySelector(".markdown-table-cancel").addEventListener("click", () => dialog.close());
    dialog.addEventListener("close", () => {
        table = null;
        if (!toolbar.closest("[hidden]")) view.focus();
    });
    form.addEventListener("input", () => { error.hidden = true; });
    form.addEventListener("submit", event => {
        event.preventDefault();
        const rows = fields.rows.valueAsNumber;
        const columns = fields.columns.valueAsNumber;
        if (table && wouldRemoveContent(table.node, rows, columns)) {
            error.textContent = "Clear the cells you want to remove, then reduce the row or column count.";
            error.hidden = false;
            return;
        }

        const attrs = { width: fields.width.valueAsNumber, border: fields.border.valueAsNumber };
        applyTable(view, table, rows, columns, attrs);
        dialog.close();
    });

    return {
        /** Reflects the current selection without stealing keyboard focus. */
        update() {
            const text = locateTable(view.state) ? "Edit table" : "Insert table";
            button.setAttribute("aria-label", text);
            button.title = text;
        },

        /** Closes any open table dialog when loading a new document. */
        close() {
            if (dialog.open) dialog.close();
        }
    };
}

/** Locates the table that contains the selection, if one is active. */
function locateTable(state) {
    const { $from } = state.selection;
    for (let depth = $from.depth; depth > 0; depth--) {
        const node = $from.node(depth);
        if (node.type.spec.tableRole === "table") return { node, position: $from.before(depth) };
    }
    const node = $from.nodeAfter;
    if (state.selection.node === node && node?.type.spec.tableRole === "table") return { node, position: $from.pos };
    return null;
}

/** Prevents resizing from silently discarding text, images, or other inline content. */
function wouldRemoveContent(table, rows, columns) {
    for (let row = 0; row < table.childCount; row++) {
        const cells = table.child(row);
        for (let column = 0; column < cells.childCount; column++) {
            if ((row >= rows || column >= columns) && cells.child(column).firstChild.content.size > 0) return true;
        }
    }
    return false;
}

/** Replaces or inserts a table and positions the caret in its first cell. */
function applyTable(view, current, rows, columns, attrs) {
    const { state } = view;
    const { nodes } = state.schema;
    const table = createTable(nodes, current?.node, rows, columns, attrs);
    const { $to } = state.selection;
    const afterBlock = $to.depth ? $to.after(1) : $to.pos;
    const emptyParagraph = $to.depth === 1 && $to.parent.type === nodes.paragraph && $to.parent.content.size === 0;
    const position = current?.position ?? (emptyParagraph ? $to.before(1) : afterBlock);
    const end = current ? position + current.node.nodeSize : afterBlock;
    const transaction = state.tr.replaceWith(position, end, table);
    const afterTable = position + table.nodeSize;
    if (afterTable === transaction.doc.content.size) transaction.insert(afterTable, nodes.paragraph.create());
    transaction.setSelection(Selection.near(transaction.doc.resolve(position + 3)));
    view.dispatch(transaction.scrollIntoView());
}

/** Keeps existing cell formatting whenever the table dimensions change. */
function createTable(nodes, previous, rows, columns, attrs) {
    const rowNodes = Array.from({ length: rows }, (_, rowIndex) => {
        const oldRow = previous?.maybeChild(rowIndex);
        const cellType = rowIndex === 0 ? nodes.table_header : nodes.table_cell;
        const cells = Array.from({ length: columns }, (_, columnIndex) => {
            const oldCell = oldRow?.maybeChild(columnIndex);
            return oldCell ? cellType.create(oldCell.attrs, oldCell.content) : cellType.createAndFill();
        });
        return nodes.table_row.create(null, cells);
    });
    return nodes.table.create(attrs, rowNodes);
}
