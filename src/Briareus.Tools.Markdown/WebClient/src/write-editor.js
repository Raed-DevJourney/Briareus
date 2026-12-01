import { baseKeymap, lift, setBlockType, toggleMark, wrapIn } from "prosemirror-commands";
import { history, redo, undo } from "prosemirror-history";
import { keymap } from "prosemirror-keymap";
import { liftListItem, splitListItem, wrapInList } from "prosemirror-schema-list";
import { EditorState } from "prosemirror-state";
import { EditorView } from "prosemirror-view";
import { createFontControls } from "./fonts.js";
import { attachImageControls, renderMarkdownImage } from "./images.js";
import { editorSchema as schema, parseWriteDocument, serializeWriteDocument } from "./rich-markdown.js";
import { mountWriteRuler, readWriteMargins, writeMargins } from "./ruler.js";
import { attachTableControls, tablePlugins } from "./tables.js";

const { marks, nodes } = schema;

/** Creates a rich text surface whose only persisted representation is Markdown. */
export function createWriteEditor(surface, onChange, requestImage) {
    const toolbar = document.querySelector(".format-bar");
    const style = document.querySelector("#block-style");
    const controls = document.querySelectorAll("[data-format]");
    const dialog = document.querySelector("#link-dialog");
    const label = document.querySelector("#link-label");
    const address = document.querySelector("#link-url");
    const linkError = document.querySelector("#link-error");
    const removeLink = document.querySelector("#remove-link");
    let baseline = schema.topNodeType.createAndFill();
    let originalMarkdown = "";
    let margins = readWriteMargins("").margins;
    let linkRange;
    let fontControls;
    let tableControls;

    const commands = {
        strong: toggleMark(marks.strong),
        em: toggleMark(marks.em),
        code: toggleMark(marks.code),
        link: openLinkDialog,
        bullet_list: changeList(nodes.bullet_list),
        ordered_list: changeList(nodes.ordered_list),
        blockquote: toggleBlock(nodes.blockquote, wrapIn(nodes.blockquote)),
        code_block: toggleBlock(nodes.code_block, setBlockType(nodes.code_block), setBlockType(nodes.paragraph)),
        horizontal_rule: insertRule,
        undo,
        redo
    };
    const plugins = [
        history(),
        ...tablePlugins,
        keymap({
            "Mod-b": commands.strong,
            "Mod-i": commands.em,
            "Mod-k": commands.link,
            "Mod-z": undo,
            "Shift-Mod-z": redo,
            "Mod-y": redo,
            "Shift-Enter": insertBreak,
            "Enter": splitListItem(nodes.list_item)
        }),
        keymap(baseKeymap)
    ];
    const freshState = document => EditorState.create({ schema, doc: document, plugins });
    const view = new EditorView(surface, {
        state: freshState(),
        attributes: {
            role: "textbox",
            "aria-label": "Formatted Markdown editor",
            "aria-multiline": "true",
            "aria-placeholder": "Start writing",
            spellcheck: "true",
            title: "Write and format your Markdown document"
        },
        nodeViews: { image: renderMarkdownImage },
        markViews: { link: renderInertLink },
        dispatchTransaction(transaction) {
            const state = view.state.apply(transaction);
            if (!state.doc.eq(view.state.doc) && !saveDraft(state.doc, margins)) {
                view.updateState(view.state);
                return;
            }
            view.updateState(state);
            updateToolbar();
        }
    });
    fontControls = createFontControls(toolbar, view);
    tableControls = attachTableControls(toolbar, view);
    const imageControls = attachImageControls(toolbar, view, requestImage);
    const ruler = mountWriteRuler(surface, nextMargins => {
        if (!saveDraft(view.state.doc, nextMargins)) return false;
        margins = nextMargins;
        return true;
    });

    /** Keeps the exact loaded source until its visual content or margins change. */
    function saveDraft(document, nextMargins) {
        const text = document.eq(baseline) ? originalMarkdown : serializeWriteDocument(document);
        return onChange(writeMargins(text, nextMargins));
    }

    for (const control of controls) {
        control.addEventListener("click", () => execute(commands[control.dataset.format]));
    }
    style.addEventListener("change", () => {
        const command = style.value === "paragraph"
            ? setBlockType(nodes.paragraph)
            : setBlockType(nodes.heading, { level: Number(style.value) });
        execute(command);
    });

    dialog.addEventListener("close", () => {
        linkRange = undefined;
        if (!surface.closest("[hidden]")) view.focus();
    });
    document.querySelector("#cancel-link").addEventListener("click", () => dialog.close());
    removeLink.addEventListener("click", () => {
        const { from, to } = linkRange;
        view.dispatch(view.state.tr.removeMark(from, to, marks.link));
        dialog.close();
    });
    document.querySelector("#link-form").addEventListener("submit", applyLink);

    /** Runs a toolbar command against the selection and returns focus to the writing surface. */
    function execute(command) {
        command(view.state, view.dispatch, view);
        if (!dialog.open) view.focus();
    }

    /** Reflects the caret's paragraph, marks, and undo capabilities in the formatting bar. */
    function updateToolbar() {
        const { state } = view;
        const paragraph = state.selection.$from.parent;
        style.value = paragraph.type === nodes.heading ? String(paragraph.attrs.level) : "paragraph";
        for (const control of controls) {
            const name = control.dataset.format;
            if (name === "undo" || name === "redo") {
                control.disabled = !commands[name](state);
                continue;
            }
            if (marks[name]) control.setAttribute("aria-pressed", String(hasMark(state, marks[name])));
            else if (name !== "horizontal_rule") {
                control.setAttribute("aria-pressed", String(isInBlock(state, nodes[name])));
            }
        }
        fontControls?.update(state);
        tableControls?.update();
    }

    /** Opens a local link form on the current selection or the surrounding link. */
    function openLinkDialog() {
        if (dialog.open) return true;
        const range = findLinkRange(view.state);
        if (!range) return false;
        linkRange = range;
        label.value = view.state.doc.textBetween(range.from, range.to);
        address.value = range.mark?.attrs.href ?? "";
        removeLink.hidden = !range.mark;
        linkError.hidden = true;
        dialog.showModal();
        (label.value ? address : label).focus();
        return true;
    }

    /** Applies a safe link without evaluating or following its address. */
    function applyLink(event) {
        event.preventDefault();
        const text = label.value.trim();
        const href = address.value.trim();
        if (!text || !isLinkAddress(href)) {
            linkError.textContent = "Enter link text and a valid web address, email link, or document anchor.";
            linkError.hidden = false;
            address.focus();
            return;
        }

        const { from, to, mark } = linkRange;
        const { state } = view;
        const transaction = state.tr;
        if (state.doc.textBetween(from, to) !== text) {
            transaction.insertText(text, from, to);
        }
        transaction.removeMark(from, from + text.length, marks.link);
        transaction.addMark(from, from + text.length, marks.link.create({ href, title: mark?.attrs.title }));
        view.dispatch(transaction);
        dialog.close();
    }

    return {
        /** Loads the document when the current Markdown can be edited without losing its meaning. */
        load(markdown) {
            if (dialog.open) dialog.close();
            tableControls.close();
            imageControls.reset();
            const layout = readWriteMargins(markdown);
            margins = layout.margins;
            ruler.setMargins(margins);
            baseline = parseWriteDocument(layout.body);
            originalMarkdown = markdown;
            if (!baseline) return false;
            view.updateState(freshState(baseline));
            updateToolbar();
            return true;
        },

        /** Receives the image selected by the native file picker for the active document. */
        acceptImage(message) {
            imageControls.accept(message);
        }
    };
}

/** Checks whether a mark applies at the caret or anywhere in the current selection. */
function hasMark(state, mark) {
    const { empty, $from, from, to } = state.selection;
    return empty
        ? !!mark.isInSet(state.storedMarks ?? $from.marks())
        : state.doc.rangeHasMark(from, to, mark);
}

/** Checks whether the selection starts in the given block type. */
function isInBlock(state, type) {
    const position = state.selection.$from;
    for (let depth = position.depth; depth > 0; depth--) {
        if (position.node(depth).type === type) return true;
    }
    return false;
}

/** Creates a block formatting command that can also return the selection to normal text. */
function toggleBlock(type, apply, remove = lift) {
    return (state, dispatch) => (isInBlock(state, type) ? remove : apply)(state, dispatch);
}

/** Adds, switches, or lifts list formatting. */
function changeList(type) {
    const addList = wrapInList(type, { tight: true });
    const remove = liftListItem(nodes.list_item);
    return (state, dispatch) => {
        const position = state.selection.$from;
        for (let depth = position.depth; depth > 0; depth--) {
            const list = position.node(depth);
            if (list.type !== nodes.bullet_list && list.type !== nodes.ordered_list) continue;
            if (list.type === type) return remove(state, dispatch);
            dispatch?.(state.tr.setNodeMarkup(position.before(depth), type, { tight: list.attrs.tight }).scrollIntoView());
            return true;
        }
        return addList(state, dispatch);
    };
}

/** Inserts a horizontal divider after the current block without replacing its text. */
function insertRule(state, dispatch) {
    const position = state.selection.$to;
    const afterBlock = position.depth > 0 ? position.after(1) : position.pos;
    const transaction = state.tr.insert(afterBlock, nodes.horizontal_rule.create());
    dispatch?.(transaction.scrollIntoView());
    return true;
}

/** Inserts a Markdown hard line break where the current text node supports it. */
function insertBreak(state, dispatch) {
    const { $from } = state.selection;
    const index = $from.index();
    if (!$from.parent.canReplaceWith(index, index, nodes.hard_break)) return false;
    dispatch?.(state.tr.replaceSelectionWith(nodes.hard_break.create()).scrollIntoView());
    return true;
}

/** Finds the selected text range or the link around a collapsed caret. */
function findLinkRange(state) {
    const { from, to, $from, $to } = state.selection;
    if (!$from.sameParent($to) || !$from.parent.type.allowsMarkType(marks.link)) return null;
    const mark = marks.link.isInSet($from.marks()) ?? marks.link.isInSet($from.nodeAfter?.marks ?? []);
    if (from < to || !mark) return { from, to, mark };

    const ranges = [];
    const base = $from.start();
    $from.parent.forEach((node, offset) => {
        if (!mark.isInSet(node.marks)) return;
        const start = offset + base;
        const end = start + node.nodeSize;
        const previous = ranges.at(-1);
        if (previous?.to === start) previous.to = end;
        else ranges.push({ from: start, to: end, mark });
    });
    return ranges.find(range => range.from <= from && from <= range.to) ?? { from, to };
}

/** Restricts new links to harmless address forms. */
function isLinkAddress(value) {
    if (value.startsWith("#")) return value.length > 1 && !/\s/u.test(value);
    if (!/^(?:https?:\/\/|mailto:)/iu.test(value) || /[\u0000-\u0020\u007f]/u.test(value)) return false;
    return URL.canParse(value);
}

/** Displays a link as text with formatting while the workspace stays offline. */
function renderInertLink() {
    const element = document.createElement("span");
    element.className = "rich-link";
    return { dom: element, contentDOM: element };
}
