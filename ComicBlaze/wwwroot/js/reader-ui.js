const readerListeners = new WeakMap();

export function attach(reader, component) {
    const listeners = new AbortController();
    readerListeners.set(reader, listeners);
    const options = { signal: listeners.signal };
    const isViewing = () => reader.classList.contains("viewer-mode");
    const openMenu = () => reader.querySelector(".reader-menu[open]");
    let tap;

    function closeMenu(menu, restoreFocus) {
        menu.open = false;
        if (restoreFocus) {
            menu.querySelector("summary").focus();
        }
    }

    document.addEventListener("keydown", event => {
        if (!isViewing() || event.defaultPrevented || document.querySelector("dialog[open]")
            || event.altKey || event.ctrlKey || event.metaKey || event.shiftKey
            || event.target.closest("input, textarea, select, [contenteditable]")) {
            return;
        }

        const menu = openMenu();
        if (menu && event.key === "Escape") {
            event.preventDefault();
            closeMenu(menu, true);
            return;
        }

        const button = reader.querySelector(`[data-reader-key="${CSS.escape(event.key)}"]`);
        if (button) {
            event.preventDefault();
            button.click();
        }
    }, options);

    document.addEventListener("pointerdown", event => {
        const menu = openMenu();
        if (menu && !menu.contains(event.target)) {
            closeMenu(menu, false);
        }

        tap = isViewing() && event.isPrimary && event.button === 0 && event.target.matches(".reader-page")
            ? { id: event.pointerId, x: event.clientX, y: event.clientY, start: event.timeStamp }
            : null;
    }, options);

    function moved(event) {
        return Math.hypot(event.clientX - tap.x, event.clientY - tap.y) > 8;
    }

    document.addEventListener("pointermove", event => {
        if (tap?.id === event.pointerId && moved(event)) {
            tap = null;
        }
    }, options);
    document.addEventListener("pointerup", event => {
        if (tap?.id === event.pointerId && !moved(event) && event.timeStamp - tap.start < 500
            && event.target.matches(".reader-page")) {
            component.invokeMethodAsync("ToggleViewerControls").catch(console.error);
        }
        tap = null;
    }, options);
    document.addEventListener("pointercancel", () => { tap = null; }, options);
    document.addEventListener("scroll", () => { tap = null; }, { ...options, capture: true });
    window.visualViewport?.addEventListener("resize", () => { tap = null; }, options);

    if (document.fullscreenEnabled && reader.requestFullscreen) {
        reader.dataset.fullscreenSupported = "";
    }
    reader.addEventListener("click", event => {
        const menuAction = event.target.closest(".reader-menu-actions :is(button, a)");
        if (menuAction) {
            const menu = menuAction.closest("details");
            // Leave focus on the menu trigger so a native dialog returns to a visible control.
            closeMenu(menu, true);
        }
        if (event.target.closest("[data-fullscreen]")) {
            const change = document.fullscreenElement ? document.exitFullscreen() : reader.requestFullscreen();
            change.catch(console.warn);
        }
    }, options);
}

export function detach(reader) {
    readerListeners.get(reader)?.abort();
    readerListeners.delete(reader);
}

export function focusReader(reader, viewing) {
    if (!viewing && document.fullscreenElement === reader) {
        document.exitFullscreen().catch(console.warn);
    }
    const target = viewing ? reader : reader.querySelector("[data-enter-viewer]");
    target?.focus({ preventScroll: true });
}

export function showDialog(dialog, resetForm) {
    if (resetForm) {
        dialog.querySelector('input[type="file"]').value = "";
    }
    dialog.showModal();
}

export function closeDialog(dialog) {
    dialog.close();
}

export function resetPageScroll(viewport) {
    viewport.scrollTop = 0;
}
