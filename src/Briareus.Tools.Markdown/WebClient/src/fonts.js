const fontFamilies = Object.freeze({
    "segoe-ui": ["Segoe UI", '"Segoe UI", sans-serif'],
    aptos: ["Aptos", 'Aptos, "Segoe UI", sans-serif'],
    arial: ["Arial", "Arial, sans-serif"],
    calibri: ["Calibri", 'Calibri, "Segoe UI", sans-serif'],
    cambria: ["Cambria", "Cambria, Georgia, serif"],
    consolas: ["Consolas", "Consolas, monospace"],
    "courier-new": ["Courier New", '"Courier New", monospace'],
    georgia: ["Georgia", "Georgia, serif"],
    tahoma: ["Tahoma", "Tahoma, sans-serif"],
    "times-new-roman": ["Times New Roman", '"Times New Roman", serif'],
    verdana: ["Verdana", "Verdana, sans-serif"]
});
const fontSizes = [8, 9, 10, 11, 12, 14, 16, 18, 20, 22, 24, 26, 28, 32, 36, 40, 48, 56, 64, 72];
const fontKeys = ["family", "size", "color"];
const defaultColor = "#eef4fb";
const emptyFontStyle = Object.freeze({ family: null, size: null, color: null });
const selectedColor = /^[0-9a-f]{6}$/i;

/** Accepts the bounded font attributes used by the visual editor and preview. */
function normalizeFontStyle(attrs) {
    return {
        family: typeof attrs.family === "string" && Object.hasOwn(fontFamilies, attrs.family) ? attrs.family : null,
        size: Number.isInteger(attrs.size) && attrs.size >= 8 && attrs.size <= 72 ? attrs.size : null,
        color: typeof attrs.color === "string" && selectedColor.test(attrs.color) ? attrs.color.toLowerCase() : null
    };
}

/** Parses a font span's metadata and rejects unknown or duplicated attributes. */
export function readFontStyle(value) {
    if (typeof value !== "string" || value.length > 80 || !value) return null;
    const attrs = { ...emptyFontStyle };
    for (const field of value.split(" ")) {
        const match = /^(family|size|color)=([a-z0-9-]+)$/i.exec(field);
        if (!match) return null;
        const [, key, raw] = match;
        if (!fontKeys.includes(key) || attrs[key] !== null) return null;
        if (key === "size" && !/^[1-9][0-9]?$/u.test(raw)) return null;
        attrs[key] = key === "size" ? Number(raw) : raw;
    }

    const normalized = normalizeFontStyle(attrs);
    return fontKeys.some(key => attrs[key] !== null && normalized[key] === null) ? null : normalized;
}

/** Serializes only the chosen font attributes in a stable order. */
export function writeFontStyle(attrs) {
    const normalized = normalizeFontStyle(attrs);
    return fontKeys.filter(key => normalized[key] !== null).map(key => `${key}=${normalized[key]}`).join(" ");
}

/** Generates style declarations exclusively from validated values. */
export function fontStyleCss(attrs) {
    const { family, size, color } = normalizeFontStyle(attrs);
    const declarations = [];
    if (family !== null) declarations.push(`font-family: ${fontFamilies[family][1]}`);
    if (size !== null) declarations.push(`font-size: ${size}pt`);
    if (color !== null) declarations.push(`color: #${color}`);
    return declarations.join("; ");
}

/** Defines the ProseMirror mark shared by the visual editor and Markdown conversion. */
export const fontStyleMark = {
    attrs: {
        family: { default: null },
        size: { default: null },
        color: { default: null }
    },
    parseDOM: [{
        tag: "span[data-briareus-font]",
        getAttrs: element => readFontStyle(element.getAttribute("data-briareus-font")) ?? false
    }],
    toDOM(mark) {
        return ["span", { "data-briareus-font": writeFontStyle(mark.attrs), style: fontStyleCss(mark.attrs) }, 0];
    }
};

/** Adds the font controls to the existing Write toolbar. */
export function createFontControls(toolbar, view) {
    const document = toolbar.ownerDocument;
    const group = document.createElement("div");
    group.className = "format-group font-controls";
    group.setAttribute("role", "group");
    group.setAttribute("aria-label", "Font formatting");

    const family = createSelect(document, "Font family", "Choose a font family for the selection or new text");
    family.className = "font-family-picker";
    addOption(family, "", "Default font");
    for (const [key, [name]] of Object.entries(fontFamilies)) addOption(family, key, name);

    const size = createSelect(document, "Font size", "Choose a font size in points");
    size.className = "font-size-picker";
    addOption(size, "", "Default size");
    for (const points of fontSizes) addOption(size, String(points), `${points} pt`);

    const color = document.createElement("input");
    color.type = "color";
    color.className = "font-color-picker";
    color.setAttribute("aria-label", "Font color");
    color.title = "Choose a font color for the selection or new text";
    color.value = defaultColor;

    const reset = document.createElement("button");
    reset.type = "button";
    reset.className = "font-reset-button";
    reset.title = "Restore default font family, size, and color";
    reset.setAttribute("aria-label", "Clear font formatting");
    reset.innerHTML = '<svg viewBox="0 0 24 24" aria-hidden="true"><path d="M4 18 9.5 5 15 18M6 14h7m3 3 4-4 2 2-4 4h-2z"/></svg>';

    family.addEventListener("change", () => setFontStyle(view, { family: family.value || null }));
    size.addEventListener("change", () => setFontStyle(view, { size: size.value ? Number(size.value) : null }));
    color.addEventListener("change", () => setFontStyle(view, { color: color.value.slice(1) }));
    reset.addEventListener("click", () => setFontStyle(view, emptyFontStyle));

    group.append(family, size, color, reset);
    const paragraphStyle = toolbar.querySelector("#block-style");
    if (paragraphStyle) paragraphStyle.after(group);
    else toolbar.prepend(group);

    return {
        /** Reflects the current caret or selection when ProseMirror updates its toolbar. */
        update(state) {
            const { attrs, available, formatted } = fontSelection(state, state.schema.marks.font_style);
            family.disabled = size.disabled = color.disabled = !available;
            reset.disabled = !formatted;
            family.value = attrs.family ?? "";
            updateFontSize(size, attrs.size);
            color.value = attrs.color ? `#${attrs.color}` : defaultColor;
        }
    };
}

/** Creates a labeled native toolbar selector. */
function createSelect(document, name, tooltip) {
    const select = document.createElement("select");
    select.setAttribute("aria-label", name);
    select.title = tooltip;
    return select;
}

/** Appends one native selector option. */
function addOption(select, value, label) {
    const option = select.ownerDocument.createElement("option");
    option.value = value;
    option.textContent = label;
    select.append(option);
    return option;
}

/** Keeps a valid size entered in Source visible even between the toolbar's common choices. */
function updateFontSize(select, points) {
    select.querySelector("[data-custom-size]")?.remove();
    if (points !== null && !fontSizes.includes(points)) {
        addOption(select, String(points), `${points} pt`).dataset.customSize = "";
    }
    select.value = points === null ? "" : String(points);
}

/** Reads the font at the caret or on the first formattable text in a selection. */
function fontSelection(state, type) {
    const { $from, empty, from, to } = state.selection;
    if (empty) {
        const mark = type.isInSet(state.storedMarks ?? $from.marks());
        const available = $from.parent.type.allowsMarkType(type);
        return { attrs: mark?.attrs ?? emptyFontStyle, available, formatted: available && Boolean(mark) };
    }

    let attrs;
    let formatted = false;
    state.doc.nodesBetween(from, to, (node, _position, parent) => {
        if (!node.isText || !parent?.type.allowsMarkType(type)) return;
        const mark = type.isInSet(node.marks);
        attrs ??= mark?.attrs ?? emptyFontStyle;
        formatted ||= Boolean(mark);
    });
    return { attrs: attrs ?? emptyFontStyle, available: Boolean(attrs), formatted };
}

/** Changes only the requested font attributes across the selection or in newly typed text. */
function setFontStyle(view, patch) {
    const { state } = view;
    const type = state.schema.marks.font_style;
    const { from, to, empty } = state.selection;
    const transaction = state.tr;
    if (empty) {
        const attrs = { ...fontSelection(state, type).attrs, ...patch };
        transaction.removeStoredMark(type);
        if (writeFontStyle(attrs)) transaction.addStoredMark(type.create(attrs));
    } else {
        state.doc.nodesBetween(from, to, (node, position, parent) => {
            if (!node.isText || !parent?.type.allowsMarkType(type)) return;
            const previous = type.isInSet(node.marks)?.attrs ?? emptyFontStyle;
            const next = { ...previous, ...patch };
            if (writeFontStyle(previous) === writeFontStyle(next)) return;
            const start = Math.max(from, position);
            const end = Math.min(to, position + node.nodeSize);
            transaction.removeMark(start, end, type);
            if (writeFontStyle(next)) transaction.addMark(start, end, type.create(next));
        });
    }
    if (transaction.docChanged || transaction.storedMarksSet) view.dispatch(transaction);
    view.focus();
}
