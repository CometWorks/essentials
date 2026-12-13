// Small browser helpers the page cannot reach through Blazor's IJSRuntime alone.
// The module is loaded from the plugin's static assets, never from the host page.

export function captureActiveElement() {
    return document.activeElement;
}

export function focusElement(element) {
    if (element && typeof element.focus === "function") {
        element.focus();
    }
}

export function scrollToSection(id) {
    const element = document.getElementById(id);
    if (element) {
        element.scrollIntoView({ behavior: "smooth", block: "start" });
    }
}

// Scrolls a setting found by the search box into view and flashes it, so the admin sees where it lives.
export function revealElement(id) {
    const element = document.getElementById(id);
    if (!element) {
        return;
    }

    const target = element.closest(".ess-setting") || element;
    target.scrollIntoView({ behavior: "smooth", block: "center" });
    target.classList.remove("ess-flash");
    void target.offsetWidth;
    target.classList.add("ess-flash");
    window.setTimeout(() => target.classList.remove("ess-flash"), 2400);
}

export function trapDialogFocus(element) {
    if (!element) {
        return;
    }

    if (element.__essentialsTrap) {
        element.removeEventListener("keydown", element.__essentialsTrap);
    }

    element.__essentialsTrap = function (event) {
        if (event.key !== "Tab") {
            return;
        }

        const focusable = Array.from(
            element.querySelectorAll(
                'button:not([disabled]), [href], input:not([disabled]), select:not([disabled]), textarea:not([disabled]), [tabindex]:not([tabindex="-1"])'
            )
        ).filter((item) => item.offsetParent !== null);
        if (focusable.length === 0) {
            event.preventDefault();
            return;
        }

        const first = focusable[0];
        const last = focusable[focusable.length - 1];
        if (event.shiftKey && document.activeElement === first) {
            event.preventDefault();
            last.focus();
        } else if (!event.shiftKey && document.activeElement === last) {
            event.preventDefault();
            first.focus();
        }
    };

    element.addEventListener("keydown", element.__essentialsTrap);
}

// Firefox starts a drag only when the drag carries data, which Blazor cannot set; the drag handles of
// the list editor get an empty text here. The row they belong to is the drag image.
if (!window.__essentialsDragHandles) {
    window.__essentialsDragHandles = true;
    document.addEventListener("dragstart", (event) => {
        const handle = event.target instanceof Element ? event.target.closest(".ess-drag-handle") : null;
        if (!handle || !event.dataTransfer) {
            return;
        }
        event.dataTransfer.effectAllowed = "move";
        event.dataTransfer.setData("text/plain", "");
        const row = handle.closest(".ess-list-table-row, .ess-split-row");
        if (row) {
            event.dataTransfer.setDragImage(row, 16, 16);
        }
    });
}

export function setBeforeUnload(enabled) {
    const key = "__essentialsBeforeUnload";
    if (enabled) {
        if (!window[key]) {
            window[key] = function (event) {
                event.preventDefault();
                event.returnValue = "";
                return "";
            };
        }
        window.addEventListener("beforeunload", window[key]);
    } else if (window[key]) {
        window.removeEventListener("beforeunload", window[key]);
    }
}
