export function attach(reader, component) {
    const listeners = new AbortController();
    const options = { signal: listeners.signal };
    const openMenu = () => reader.querySelector(".reader-menu[open]");
    const viewport = window.visualViewport;
    const content = reader.querySelector(".reader-content");
    let zoom = 1;
    let gesture;
    let pair;
    let pendingTap;

    function cancelTap() {
        clearTimeout(pendingTap?.timer);
        pendingTap = null;
    }

    // Scale only the spread. Its transformed overflow remains natively scrollable.
    function zoomAt(scale, x, y, dx = 0, dy = 0) {
        const next = Math.min(5, Math.max(1, scale));
        const ratio = next / zoom;
        const left = (content.scrollLeft + x) * ratio - x - dx;
        const top = (content.scrollTop + y) * ratio - y - dy;
        zoom = next;
        content.style.setProperty("--page-zoom", zoom);
        content.scrollTo(left, top);
    }

    function resetPage(keepZoom = false) {
        cancelTap();
        gesture = null;
        pair = null;
        if (!keepZoom) zoomAt(1, 0, 0);
        content.scrollTo(0, 0);
        if (zoom > 1) {
            // Skip the enlarged margins around a centered page.
            const image = content.querySelector(".reader-page");
            if (!image) return;
            const align = () => {
                if (!content.contains(image) || zoom === 1) return;
                const page = image.getBoundingClientRect();
                const bounds = content.getBoundingClientRect();
                const spread = image.closest(".page-spread");
                const insetX = spread ? 0 : Math.max(0, (bounds.width - page.width) / 2);
                const insetY = Math.max(0, (bounds.height - page.height) / 2);
                content.scrollBy(page.left - bounds.left - insetX, page.top - bounds.top - insetY);
            };
            if (image.complete) align();
            else image.addEventListener("load", align, { ...options, once: true });
        }
    }

    function measurePair([a, b]) {
        const bounds = content.getBoundingClientRect();
        return {
            x: (a.clientX + b.clientX) / 2 - bounds.left,
            y: (a.clientY + b.clientY) / 2 - bounds.top,
            distance: Math.max(1, Math.hypot(a.clientX - b.clientX, a.clientY - b.clientY))
        };
    }

    // Leave single-finger scrolling to the browser, including momentum.
    const multiTouch = { ...options, passive: false };
    content.addEventListener("touchstart", event => {
        pair = null;
        if (event.touches.length !== 2 || !event.target.closest(".reader-pages")) return;
        if (event.cancelable) event.preventDefault();
        cancelTap();
        gesture = null;
        const start = measurePair(event.touches);
        pair = { start, last: start, time: event.timeStamp };
    }, multiTouch);
    content.addEventListener("touchmove", event => {
        if (!pair || event.touches.length !== 2) return;
        if (event.cancelable) event.preventDefault();
        const next = measurePair(event.touches);
        const { start } = pair;
        // A change in span commits to a pinch, even if the fingers later move
        // together horizontally. Parallel swipes must not move the old page.
        if (pair.anchor || Math.abs(next.distance - start.distance) > Math.max(8, start.distance * 0.08)) {
            const anchor = pair.anchor ?? start;
            zoomAt(zoom * next.distance / anchor.distance, anchor.x, anchor.y,
                next.x - anchor.x, next.y - anchor.y);
            pair.anchor = next;
        }
        pair.last = next;
    }, multiTouch);
    content.addEventListener("touchend", event => {
        const swipe = pair;
        pair = null;
        if (!swipe || swipe.anchor) return;
        const dx = swipe.last.x - swipe.start.x;
        const dy = swipe.last.y - swipe.start.y;
        if (isSwipe(dx, dy, event.timeStamp - swipe.time)) turnPage(dx < 0);
    }, options);
    content.addEventListener("touchcancel", () => { pair = null; }, options);

    function isSwipe(dx, dy, elapsed) {
        return elapsed < 800 && Math.abs(dx) >= 45 && Math.abs(dx) > 1.5 * Math.abs(dy);
    }

    function closeMenu(menu, restoreFocus) {
        menu.open = false;
        if (restoreFocus) {
            menu.querySelector("summary").focus();
        }
    }

    document.addEventListener("keydown", event => {
        if (!reader.isConnected || event.defaultPrevented || document.querySelector("dialog[open]")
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
            gesture = null;
            return;
        }

        gesture = null;
        const pages = event.target.closest(".reader-pages");
        if (!pages) cancelTap();
        if (!pages || !reader.contains(pages) || !event.isPrimary || event.button !== 0) return;

        const touch = event.pointerType === "touch";
        gesture = {
            id: event.pointerId, x: event.clientX, y: event.clientY, start: event.timeStamp,
            touch, moved: false,
            canSwipe: touch && zoom === 1 && !(viewport?.scale > 1) && content.scrollWidth <= content.clientWidth
        };
    }, options);

    document.addEventListener("pointermove", event => {
        if (gesture?.id !== event.pointerId) return;
        const dx = Math.abs(event.clientX - gesture.x);
        const dy = Math.abs(event.clientY - gesture.y);
        if (dy > 12 && dy > dx) {
            gesture = null;
        } else if (Math.hypot(dx, dy) > 8) {
            gesture.moved = true;
        }
    }, options);
    function finishGesture(event, point) {
        const start = gesture;
        gesture = null;
        const dx = point.clientX - start.x;
        const dy = point.clientY - start.y;
        const elapsed = event.timeStamp - start.start;
        if (start.canSwipe && isSwipe(dx, dy, elapsed)) {
            turnPage(dx < 0);
            return;
        }
        if (start.moved || Math.hypot(dx, dy) > 8 || elapsed >= 500) return;

        if (!start.touch) {
            handleTap(start);
            return;
        }
        const previous = pendingTap;
        cancelTap();
        if (previous && Math.hypot(start.x - previous.x, start.y - previous.y) <= 32) {
            const bounds = content.getBoundingClientRect();
            zoomAt(zoom > 1 ? 1 : 2.5, start.x - bounds.left, start.y - bounds.top);
            return;
        }
        if (previous) handleTap(previous);
        pendingTap = start;
        start.timer = setTimeout(() => {
            pendingTap = null;
            handleTap(start);
        }, 280);
    }

    function handleTap(start) {
        const bounds = reader.getBoundingClientRect();
        const position = viewport?.scale > 1
            ? (start.x - viewport.offsetLeft) / viewport.width
            : (start.x - bounds.left) / bounds.width;
        if (start.touch && (position < 0.3 || position > 0.7)) {
            turnPage(position > 0.7);
        } else {
            if (reader.querySelector(".reader-controls :focus-visible")) focusReader(reader);
            component.invokeMethodAsync("ToggleViewerControls").catch(console.error);
        }
    }
    document.addEventListener("pointerup", event => {
        if (gesture?.id === event.pointerId) finishGesture(event, event);
    }, options);
    // Native panning cancels pointer events. A passive touchend still lets us
    // recognize a swipe when the page had nowhere to scroll.
    document.addEventListener("touchend", event => {
        if (gesture?.touch) finishGesture(event, event.changedTouches[0]);
    }, { ...options, passive: true });
    function turnPage(forward) {
        const key = forward ? "ArrowRight" : "ArrowLeft";
        reader.querySelector(`[data-reader-key="${key}"]`)?.click();
    }
    const cancelGesture = () => {
        cancelTap();
        gesture = null;
    };
    document.addEventListener("pointercancel", () => {
        if (gesture?.touch) gesture.moved = true;
        else cancelGesture();
    }, options);
    document.addEventListener("touchcancel", cancelGesture, options);
    document.addEventListener("scroll", cancelGesture, { ...options, capture: true });
    viewport?.addEventListener("scroll", cancelGesture, options);
    viewport?.addEventListener("resize", cancelGesture, options);

    if (document.fullscreenEnabled && reader.requestFullscreen) {
        reader.dataset.fullscreenSupported = "";
    }
    reader.addEventListener("click", event => {
        if (event.target.closest("[data-reader-fit]")) resetPage();
        const menuAction = event.target.closest(".reader-menu-actions :is(button, a)");
        if (menuAction) {
            const menu = menuAction.closest("details");
            // Leave focus on the menu trigger so a native dialog returns to a visible control.
            const hideControls = menuAction.matches(".reader-hide-controls");
            closeMenu(menu, !hideControls);
            if (hideControls) focusReader(reader);
        }
        if (event.target.closest("[data-fullscreen]")) {
            const change = document.fullscreenElement ? document.exitFullscreen() : reader.requestFullscreen();
            change.catch(console.warn);
        }
    }, options);

    return {
        resetPage,
        detach() {
            cancelTap();
            listeners.abort();
        }
    };
}

export function focusReader(reader) {
    reader.focus({ preventScroll: true });
}

export function showDialog(dialog) {
    dialog.showModal();
}

export function closeDialog(dialog) {
    dialog.close();
}
