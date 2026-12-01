const maximumBytes = 900 * 1024;
const maximumSide = 8192;
const maximumPixels = 16_000_000;
const base64Alphabet = /^[A-Za-z0-9+/]+={0,2}$/u;
const dataHeader = /^data:image\/(png|jpeg|gif|webp);base64,/iu;
const pngSignature = [0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a];

/** Accepts bounded embedded raster images whose media type and size match the encoded data. */
export function imageDataUrl(source) {
    if (typeof source !== 'string' || source.length > maximumBytes * 4 / 3 + 32) return null;

    const match = source.match(dataHeader);
    if (!match) return null;

    const payload = source.slice(match[0].length);
    if (payload.length % 4 !== 0 || !base64Alphabet.test(payload)) return null;

    let bytes;
    try {
        bytes = Uint8Array.from(atob(payload), value => value.charCodeAt(0));
    } catch {
        return null;
    }
    if (bytes.length > maximumBytes) return null;

    const dimensions = imageDimensions(bytes, match[1].toLowerCase());
    return dimensions && dimensions.every(side => side > 0 && side <= maximumSide) &&
        dimensions[0] * dimensions[1] <= maximumPixels ? source : null;
}

/** Reads PNG, GIF, JPEG, or WebP dimensions before handing data to the browser's decoder. */
function imageDimensions(bytes, mediaType) {
    const view = new DataView(bytes.buffer, bytes.byteOffset, bytes.byteLength);
    switch (mediaType) {
        case 'png':
            return bytes.length >= 33 && pngSignature.every((value, index) => bytes[index] === value) &&
                view.getUint32(8) === 13 && hasFourCc(bytes, 12, 'IHDR')
                ? [view.getUint32(16), view.getUint32(20)] : null;
        case 'gif':
            return bytes.length >= 13 && (hasFourCc(bytes, 0, 'GIF87a') || hasFourCc(bytes, 0, 'GIF89a'))
                ? [view.getUint16(6, true), view.getUint16(8, true)] : null;
        case 'jpeg':
            return readJpegDimensions(bytes, view);
        case 'webp':
            return readWebpDimensions(bytes, view);
        default:
            return null;
    }
}

/** Looks for the first JPEG Start of Frame segment before the image data. */
function readJpegDimensions(bytes, view) {
    if (bytes[0] !== 0xff || bytes[1] !== 0xd8) return null;
    let position = 2;
    while (bytes[position++] === 0xff) {
        while (bytes[position] === 0xff) position++;
        if (position >= bytes.length - 2) break;

        const marker = bytes[position++];
        if (marker === 0xd9 || marker === 0xda) break;

        const length = view.getUint16(position);
        if (length < 2 || length > bytes.length - position) break;
        if (length >= 8 && marker >= 0xc0 && marker <= 0xcf && ![0xc4, 0xc8, 0xcc].includes(marker)) {
            return [view.getUint16(position + 5), view.getUint16(position + 3)];
        }
        position += length;
    }
    return null;
}

/** Reads a WebP canvas or simple frame header from the first RIFF chunk. */
function readWebpDimensions(bytes, view) {
    if (bytes.length < 25 || !hasFourCc(bytes, 0, 'RIFF') || !hasFourCc(bytes, 8, 'WEBP') ||
        view.getUint32(4, true) !== bytes.length - 8) return null;

    const size = view.getUint32(16, true);
    if (size > bytes.length - 20) return null;
    if (size === 10 && hasFourCc(bytes, 12, 'VP8X')) {
        return [readCanvasDimension(bytes, 24), readCanvasDimension(bytes, 27)];
    }
    if (size >= 5 && hasFourCc(bytes, 12, 'VP8L') && bytes[20] === 0x2f && (bytes[24] & 0xe0) === 0) {
        const dimensions = view.getUint32(21, true);
        return [(dimensions & 0x3fff) + 1, ((dimensions >>> 14) & 0x3fff) + 1];
    }
    if (size >= 10 && hasFourCc(bytes, 12, 'VP8 ') && (bytes[20] & 1) === 0 &&
        bytes[23] === 0x9d && bytes[24] === 0x01 && bytes[25] === 0x2a) {
        return [view.getUint16(26, true) & 0x3fff, view.getUint16(28, true) & 0x3fff];
    }
    return null;
}

/** Reads a three-byte WebP canvas dimension encoded as size minus one. */
function readCanvasDimension(bytes, offset) {
    return 1 + bytes[offset] + (bytes[offset + 1] << 8) + (bytes[offset + 2] << 16);
}

/** Matches a literal ASCII file or chunk signature at the given offset. */
function hasFourCc(bytes, offset, type) {
    return [...type].every((value, index) => bytes[offset + index] === value.charCodeAt(0));
}

/** Creates an embedded image or an accessible placeholder without following stored paths or URLs. */
export function createMarkdownImage(document, source, alternativeText, title) {
    const description = typeof alternativeText === 'string' ? alternativeText : '';
    const accepted = imageDataUrl(source);
    if (!accepted) return createPlaceholder(document, description);

    const image = document.createElement('img');
    image.className = 'markdown-embedded-image';
    image.alt = description;
    if (typeof title === 'string' && title) image.title = title;
    image.addEventListener('error', () => image.replaceWith(createPlaceholder(document, description)), { once: true });
    image.src = accepted;
    return image;
}

/** Renders the ProseMirror image node without trusting URLs from pasted content or Markdown files. */
export function renderMarkdownImage(node, view) {
    const { src, alt, title } = node.attrs;
    const container = view.dom.ownerDocument.createElement('span');
    container.className = 'markdown-image-node';
    container.contentEditable = 'false';
    container.append(createMarkdownImage(container.ownerDocument, src, alt, title));
    return { dom: container };
}

/** Displays a readable replacement for linked or invalid image data. */
function createPlaceholder(document, alternativeText) {
    const placeholder = document.createElement('span');
    placeholder.className = 'markdown-image-description';
    placeholder.setAttribute('role', 'img');
    placeholder.setAttribute('aria-label', alternativeText || 'Image');
    placeholder.textContent = alternativeText ? `Image: ${alternativeText}` : 'Image';
    return placeholder;
}

/** Adds a native image picker command and an accessible image description dialog to Write mode. */
export function attachImageControls(toolbar, view, requestSelection) {
    const document = toolbar.ownerDocument;
    const group = document.createElement('div');
    group.className = 'format-group';
    group.innerHTML = `<button type="button" class="markdown-image-button" aria-label="Insert image" title="Insert an image from this computer">
        <svg viewBox="0 0 24 24" aria-hidden="true"><rect x="3" y="4" width="18" height="16" rx="2"/>
        <circle cx="9" cy="9" r="1.5"/><path d="m4 16 4-4 3 3 4-5 5 6"/></svg>
        <span>Image</span>
    </button><output class="image-insert-notice" aria-live="polite" hidden></output>`;
    toolbar.append(group);
    const button = group.querySelector('button');
    button.disabled = !requestSelection;
    const notice = group.querySelector('output');

    const dialog = document.createElement('dialog');
    dialog.setAttribute('aria-labelledby', 'insert-image-heading');
    dialog.innerHTML = `<form class="insert-image-form">
        <h2 id="insert-image-heading">Insert image</h2>
        <div class="insert-image-preview"></div>
        <label for="image-alternative-text">Alternative text</label>
        <input id="image-alternative-text" type="text" maxlength="500" aria-describedby="image-alternative-help"
            title="Describe the image for readers using assistive technology">
        <p id="image-alternative-help">Describe the image, or leave this field empty for a decorative image.</p>
        <p class="link-error" role="alert" hidden></p>
        <div class="dialog-actions">
            <button type="button" title="Cancel image insertion">Cancel</button>
            <button type="submit" title="Insert this image into the document">Insert</button>
        </div>
    </form>`;
    document.body.append(dialog);
    const description = dialog.querySelector('input');
    const preview = dialog.querySelector('.insert-image-preview');
    const error = dialog.querySelector('[role="alert"]');
    let nextRequest = 0;
    let activeRequest;

    button.addEventListener('click', () => {
        setNotice('');
        button.disabled = true;
        activeRequest = { id: ++nextRequest };
        requestSelection(nextRequest);
    });
    dialog.querySelector('[type="button"]').addEventListener('click', () => dialog.close());
    dialog.addEventListener('close', () => {
        if (activeRequest?.source) reset();
        if (!activeRequest && !view.dom.closest('[hidden]')) view.focus();
    });
    dialog.querySelector('form').addEventListener('submit', insert);

    /** Drops a completed or superseded request when the user opens another document. */
    function reset() {
        activeRequest = undefined;
        preview.replaceChildren();
        button.disabled = !requestSelection;
        setNotice('');
        if (dialog.open) dialog.close();
    }

    /** Displays picker results and opens the description dialog only once the image decodes. */
    async function accept(message) {
        const request = activeRequest;
        if (!request || message.requestId !== request.id) return;
        if (!message.source) {
            reset();
            if (typeof message.error === 'string') setNotice(message.error);
            button.focus();
            return;
        }

        const image = createMarkdownImage(document, message.source, 'Preview of the selected image');
        if (image.localName !== 'img') {
            reset();
            setNotice('Choose a supported image within the file and dimension limits.');
            button.focus();
            return;
        }

        try {
            await image.decode();
        } catch {
            if (activeRequest === request) {
                reset();
                setNotice('The selected image could not be displayed.');
                button.focus();
            }
            return;
        }
        if (activeRequest !== request) return;
        if (view.dom.closest('[hidden]')) {
            reset();
            return;
        }

        request.source = image.getAttribute('src');
        description.value = typeof message.name === 'string' ? message.name.slice(0, 500) : '';
        error.hidden = true;
        preview.replaceChildren(image);
        dialog.showModal();
        description.focus();
        description.select();
    }

    /** Inserts validated image data as one transaction so it can be undone normally. */
    function insert(event) {
        event.preventDefault();
        if (!activeRequest?.source) return;
        const state = view.state;
        const image = state.schema.nodes.image.create({ src: activeRequest.source, alt: description.value.trim() });
        view.dispatch(state.tr.replaceSelectionWith(image, false).scrollIntoView());
        if (view.state.doc.eq(state.doc)) {
            error.textContent = 'The image could not be inserted here. Check the document size or move the cursor to a paragraph.';
            error.hidden = false;
            return;
        }
        dialog.close();
    }

    /** Shows the latest picker result beside the image button and announces it to screen readers. */
    function setNotice(message) {
        notice.textContent = message;
        notice.hidden = !message;
    }

    return { accept, reset };
}
