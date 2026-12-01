const defaultMargins = Object.freeze({ left: 16, right: 16 });
const minimumMargin = 8;
const maximumMargin = 240;
const pixelsPerInch = 96;
const marginLine = /^<!-- briareus-margins left=([1-9][0-9]{0,2}) right=([1-9][0-9]{0,2}) -->(?:\r?\n[ \t]*\r?\n|\r?\n|$)/u;

/** Reads a valid Briareus page-margin comment without modifying the remaining Markdown. */
export function readWriteMargins(markdown) {
    const match = marginLine.exec(markdown);
    if (!match) return { margins: defaultMargins, body: markdown };

    const left = Number(match[1]);
    const right = Number(match[2]);
    if (!isMargin(left) || !isMargin(right)) return { margins: defaultMargins, body: markdown };
    return { margins: { left, right }, body: markdown.slice(match[0].length) };
}

/** Persists custom margins as a leading Markdown comment understood by Briareus. */
export function writeMargins(markdown, margins) {
    if (!isMargin(margins?.left) || !isMargin(margins?.right)) return markdown;
    const previous = readWriteMargins(markdown);
    if (sameMargins(previous.margins, margins)) return markdown;
    if (sameMargins(margins, defaultMargins)) return previous.body;

    const newline = /\r\n|\n/u.exec(markdown)?.[0] ?? "\n";
    const comment = `<!-- briareus-margins left=${margins.left} right=${margins.right} -->`;
    return previous.body ? `${comment}${newline}${newline}${previous.body}` : comment;
}

/** Adds a horizontal ruler directly above the document and wires its two margin markers. */
export function mountWriteRuler(surface, onChange) {
    const document = surface.ownerDocument;
    const ruler = document.createElement("div");
    ruler.className = "write-ruler";
    ruler.setAttribute("role", "group");
    ruler.setAttribute("aria-label", "Horizontal ruler in inches");

    const track = document.createElement("div");
    track.className = "write-ruler-track";
    const numbers = document.createElement("div");
    numbers.className = "write-ruler-numbers";
    numbers.setAttribute("aria-hidden", "true");
    const unit = document.createElement("span");
    unit.className = "write-ruler-unit";
    unit.textContent = "in";
    unit.setAttribute("aria-hidden", "true");
    ruler.append(track, unit);
    track.append(numbers);
    surface.before(ruler);

    let margins = defaultMargins;
    let drag;
    let previousWidth;
    let previousOrigin;
    const markers = { left: createMarker("left"), right: createMarker("right") };
    new ResizeObserver(render).observe(surface);
    render();

    /** Creates a focusable slider marker that accepts mouse, touch, and keyboard input. */
    function createMarker(side) {
        const marker = document.createElement("button");
        marker.type = "button";
        marker.className = `write-ruler-marker write-ruler-marker-${side}`;
        marker.title = `Drag the ${side} margin marker or move it with the arrow keys`;
        marker.setAttribute("role", "slider");
        marker.setAttribute("aria-label", side === "left" ? "Left margin" : "Right margin");
        marker.setAttribute("aria-valuemin", String(minimumMargin));
        marker.addEventListener("pointerdown", event => {
            if (event.button !== 0 || drag) return;
            drag = { side, target: marker, id: event.pointerId, before: margins, origin: event.clientX };
            marker.setPointerCapture(event.pointerId);
            marker.focus({ preventScroll: true });
        });
        marker.addEventListener("pointermove", moveMarker);
        marker.addEventListener("pointerup", event => finishDrag(event, true));
        marker.addEventListener("pointercancel", event => finishDrag(event, false));
        marker.addEventListener("lostpointercapture", event => finishDrag(event, false));
        marker.addEventListener("keydown", event => adjustWithKeys(event, side));
        track.append(marker);
        return marker;
    }

    /** Moves an actively dragged margin with the pointer. */
    function moveMarker(event) {
        if (!drag || event.pointerId !== drag.id) return;
        const direction = drag.side === "left" ? 1 : -1;
        const startingMargin = visibleMargin(drag.before[drag.side]);
        const delta = (event.clientX - drag.origin) * direction;
        const margin = restrictMargin(startingMargin + delta);
        margins = { ...margins, [drag.side]: margin };
        render();
    }

    /** Commits a finished drag once, or restores its starting point when canceled. */
    function finishDrag(event, accept) {
        if (!drag || event.pointerId !== drag.id) return;
        const { before } = drag;
        drag = undefined;
        if (accept) commit(before);
        else setMargins(before);
    }

    /** Moves the focused marker in CSS pixels, with Shift for a larger step. */
    function adjustWithKeys(event, side) {
        if (event.key === "Escape" && drag) {
            const { before, target, id } = drag;
            drag = undefined;
            if (target.hasPointerCapture(id)) target.releasePointerCapture(id);
            setMargins(before);
            event.preventDefault();
            return;
        }

        const step = event.shiftKey ? 10 : 1;
        const current = visibleMargin(margins[side]);
        const direction = side === "left" ? 1 : -1;
        const values = {
            ArrowLeft: current - step * direction,
            ArrowRight: current + step * direction,
            ArrowUp: current + step,
            ArrowDown: current - step,
            Home: minimumMargin,
            End: layoutMaximum()
        };
        if (!Object.hasOwn(values, event.key)) return;
        event.preventDefault();
        const before = margins;
        setMargins({ ...margins, [side]: restrictMargin(values[event.key]) });
        commit(before);
    }

    /** Reports a document margin change, keeping the previous values if the editor rejects it. */
    function commit(before) {
        if (!sameMargins(before, margins) && onChange?.({ ...margins }) === false) setMargins(before);
    }

    /** Loads saved margins without reporting a document edit. */
    function setMargins(value) {
        margins = {
            left: isMargin(value?.left) ? value.left : defaultMargins.left,
            right: isMargin(value?.right) ? value.right : defaultMargins.right
        };
        render();
    }

    /** Limits an edited margin to the printable portion of the current writing area. */
    function restrictMargin(value) {
        return Math.max(minimumMargin, Math.min(layoutMaximum(), Math.round(value)));
    }

    /** Keeps at least half of a narrow viewport available for writing. */
    function layoutMaximum() {
        return Math.max(minimumMargin, Math.min(maximumMargin, Math.floor(surface.clientWidth / 4)));
    }

    /** Returns the margin position the current viewport can display. */
    function visibleMargin(value) {
        return Math.min(value, layoutMaximum());
    }

    /** Updates the editor padding, ruler ticks, and accessible marker values. */
    function render() {
        const width = surface.clientWidth;
        if (!width) return;
        const left = visibleMargin(margins.left);
        const right = visibleMargin(margins.right);
        surface.style.setProperty("--write-margin-left", `${left}px`);
        surface.style.setProperty("--write-margin-right", `${right}px`);
        ruler.style.setProperty("--ruler-width", `${width}px`);
        track.style.setProperty("--ruler-left", `${left}px`);
        track.style.setProperty("--ruler-right", `${right}px`);
        updateMarker(markers.left, left, margins.left);
        updateMarker(markers.right, right, margins.right);

        if (width === previousWidth && left === previousOrigin) return;
        previousWidth = width;
        previousOrigin = left;
        const labels = document.createDocumentFragment();
        for (let inches = 0; left + inches * pixelsPerInch <= width - 22; inches++) {
            const label = document.createElement("span");
            label.style.left = `${left + inches * pixelsPerInch}px`;
            label.textContent = String(inches);
            labels.append(label);
        }
        numbers.replaceChildren(labels);
    }

    /** Updates an individual marker's screen-reader value within the current range. */
    function updateMarker(marker, visible, saved) {
        marker.setAttribute("aria-valuemax", String(layoutMaximum()));
        marker.setAttribute("aria-valuenow", String(visible));
        const description = visible === saved ? `${saved} pixels` : `${saved} pixels, shown as ${visible} at this width`;
        marker.setAttribute("aria-valuetext", description);
    }

    return { setMargins };
}

/** Checks the stored document range, independent of the viewport width. */
function isMargin(value) {
    return Number.isInteger(value) && value >= minimumMargin && value <= maximumMargin;
}

/** Compares both edges of a document's margins. */
function sameMargins(first, second) {
    return first.left === second.left && first.right === second.right;
}
