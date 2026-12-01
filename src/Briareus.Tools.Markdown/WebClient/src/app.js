import "prosemirror-view/style/prosemirror.css";
import "./styles.css";
import "./ruler.css";
import "./fonts.css";
import "./tables.css";
import "./images.css";
import { createWriteEditor } from "./write-editor.js";

const maximumLength = 2_000_000;
const host = globalThis.chrome?.webview;
const limitMessage = "This document has reached the 2,000,000-character editing limit.";

/** Initializes the editing modes and the private desktop message channel. */
function startWorkspace() {
    const tabs = [...document.querySelectorAll("[role=tab]")];
    const source = document.querySelector("#source-editor");
    const preview = document.querySelector("#preview-content");
    const message = document.querySelector("#editor-message");
    const sourceOnly = document.querySelector("#source-only");
    const writeWorkspace = document.querySelector("#write-workspace");
    const write = createWriteEditor(document.querySelector("#write-surface"), recordWriteChange,
        host ? requestId => post({ type: "pickImage", requestId, revision }) : null);
    let activeTab = tabs[0];
    let markdown = "";
    let revision = 0;
    let newline = "\n";
    let writeMarkdown;
    let changeTimer;
    let previewRevision = 0;

    for (const tab of tabs) {
        tab.addEventListener("click", () => activateTab(tab));
        tab.addEventListener("keydown", navigateTabs);
    }
    source.addEventListener("input", () => {
        if (!recordChange(source.value)) source.value = markdown;
    });
    document.querySelector("#source-only-action").addEventListener("click", () => {
        activateTab(document.querySelector("#source-tab"));
        source.focus();
    });
    document.addEventListener("keydown", handleFileShortcut);
    host?.addEventListener("message", receiveHostMessage);
    synchronizeWrite();
    post({ type: "ready" });

    /** Switches modes without treating navigation as an edit. */
    function activateTab(tab) {
        if (tab === activeTab) return;
        const currentPanel = document.getElementById(activeTab.getAttribute("aria-controls"));
        currentPanel.hidden = true;
        activeTab.setAttribute("aria-selected", "false");
        activeTab.tabIndex = -1;
        activeTab = tab;
        tab.setAttribute("aria-selected", "true");
        tab.tabIndex = 0;
        document.getElementById(tab.getAttribute("aria-controls")).hidden = false;
        switch (tab.id) {
            case "write-tab":
                synchronizeWrite();
                break;
            case "source-tab":
                synchronizeSource();
                break;
            case "preview-tab":
                void updatePreview();
                break;
        }
    }

    /** Enables standard keyboard navigation among the three views. */
    function navigateTabs(event) {
        const index = tabs.indexOf(event.currentTarget);
        const nextIndex = {
            ArrowLeft: (index - 1 + tabs.length) % tabs.length,
            ArrowRight: (index + 1) % tabs.length,
            Home: 0,
            End: tabs.length - 1
        }[event.key];
        if (nextIndex === undefined) return;
        event.preventDefault();
        const tab = tabs[nextIndex];
        activateTab(tab);
        tab.focus();
    }

    /** Loads the visual editor only after source editing or a file change. */
    function synchronizeWrite() {
        if (writeMarkdown === markdown) return;
        let supported;
        try {
            supported = write.load(markdown);
        } catch {
            supported = false;
        }
        writeMarkdown = markdown;
        writeWorkspace.hidden = !supported;
        sourceOnly.hidden = supported;
    }

    /** Brings the textarea in sync without losing its history on unnecessary assignments. */
    function synchronizeSource() {
        const text = markdown.replace(/\r\n?/gu, "\n");
        if (source.value !== text) source.value = text;
    }

    /** Lazily loads the local renderer and updates the current preview. */
    async function updatePreview() {
        const current = ++previewRevision;
        preview.replaceChildren();
        preview.setAttribute("aria-busy", "true");
        try {
            if (!markdown.trim()) {
                const hint = document.createElement("p");
                hint.className = "markdown-preview-notice";
                hint.textContent = "The document is empty.";
                preview.append(hint);
                return;
            }
            const { renderPreview } = await import("./preview.js");
            if (current !== previewRevision) return;
            await renderPreview(preview, markdown);
        } catch {
            if (current !== previewRevision) return;
            const warning = document.createElement("p");
            warning.className = "markdown-preview-notice";
            warning.setAttribute("role", "alert");
            warning.textContent = "Couldn't render this Markdown. You can still edit the document in Source.";
            preview.replaceChildren(warning);
        } finally {
            if (current === previewRevision) preview.removeAttribute("aria-busy");
        }
    }

    /** Records visual edits without reparsing or replacing the live rich editor. */
    function recordWriteChange(text) {
        if (!recordChange(text)) return false;
        writeMarkdown = markdown;
        return true;
    }

    /** Updates the host-bound draft and rejects an over-limit edit without truncating it. */
    function recordChange(text) {
        const updated = newline === "\r\n" ? text.replace(/\r?\n/gu, "\r\n") : text;
        if (updated.length > maximumLength) {
            showMessage(limitMessage);
            return false;
        }
        showMessage("");
        if (updated === markdown) return true;
        markdown = updated;
        clearTimeout(changeTimer);
        changeTimer = setTimeout(flushChanges, 110);
        return true;
    }

    /** Sends any queued draft notification before handling an explicit file shortcut. */
    function flushChanges() {
        if (changeTimer === undefined) return;
        clearTimeout(changeTimer);
        changeTimer = undefined;
        post({ type: "changed", markdown, revision });
    }

    /** Routes the editor's file shortcuts to the native file commands. */
    function handleFileShortcut(event) {
        if (!host || event.defaultPrevented || event.isComposing || !event.ctrlKey || event.altKey || event.metaKey) return;
        const key = event.key.toLowerCase();
        const command = { n: "new", o: "open", s: event.shiftKey ? "saveAs" : "save" }[key];
        if (!command || (event.shiftKey && key !== "s")) return;
        event.preventDefault();
        if (event.repeat) return;
        flushChanges();
        post({ type: "fileCommand", command });
    }

    /** Accepts only the documented native messages and echoes the active document revision. */
    function receiveHostMessage(event) {
        const data = event.data;
        if (!data || typeof data !== "object") return;

        switch (data.type) {
            case "load":
                if (typeof data.markdown === "string" && data.markdown.length <= maximumLength
                    && Number.isSafeInteger(data.revision) && data.revision > 0 && data.revision >= revision) {
                    loadDocument(data.markdown, data.revision);
                }
                break;
            case "snapshot":
                if (Number.isSafeInteger(data.requestId)) {
                    flushChanges();
                    post({ type: "snapshot", markdown, requestId: data.requestId, revision });
                }
                break;
            case "imageSelected":
                if (data.revision === revision && activeTab.id === "write-tab") write.acceptImage(data);
                break;
            case "highContrast":
                if (typeof data.enabled === "boolean") {
                    document.documentElement.dataset.highContrast = String(data.enabled);
                    if (activeTab.id === "preview-tab") void updatePreview();
                }
                break;
        }
    }

    /** Replaces the draft, resets stale edits, and updates the active document view. */
    function loadDocument(text, documentRevision) {
        clearTimeout(changeTimer);
        changeTimer = undefined;
        revision = documentRevision;
        markdown = text;
        newline = /\r\n/u.test(text) && !/(?<!\r)\n/u.test(text) ? "\r\n" : "\n";
        writeMarkdown = undefined;
        showMessage("");
        switch (activeTab.id) {
            case "write-tab":
                synchronizeWrite();
                break;
            case "source-tab":
                synchronizeSource();
                break;
            case "preview-tab":
                void updatePreview();
                break;
        }
    }

    /** Shows a concise, screen-reader-announced editor message. */
    function showMessage(text) {
        message.textContent = text;
        message.hidden = !text;
    }
}

/** Sends a structured message only when the page is running inside the desktop host. */
function post(message) {
    host?.postMessage(message);
}

try {
    startWorkspace();
} catch {
    const message = "The Markdown editor couldn’t initialize.";
    const status = document.querySelector("#editor-message");
    status.textContent = message;
    status.hidden = false;
    post({ type: "error", message });
}
