export function attach(reader, component) {
    const listeners = new AbortController();
    const options = { signal: listeners.signal };
    const content = reader.querySelector(".reader-content");
    const viewport = window.visualViewport;
    let pointer;
    let pair = false;

    function applyZoom(change) {
        if (!change) return;
        const bounds = content.getBoundingClientRect();
        const { scale, ratio, fromX, fromY, toX, toY } = change;
        const left = (content.scrollLeft + fromX - bounds.left) * ratio - (toX - bounds.left);
        const top = (content.scrollTop + fromY - bounds.top) * ratio - (toY - bounds.top);
        content.style.setProperty("--page-zoom", scale);
        content.scrollTo(left, top);
    }

    function resetPage(scale) {
        pointer = undefined;
        pair = false;
        content.style.setProperty("--page-zoom", scale);
        content.scrollTo(0, 0);
        if (scale === 1) return;

        // Skip enlarged margins around centered pages once the image has layout.
        const image = content.querySelector(".reader-page");
        if (!image) return;
        const align = () => {
            if (!content.contains(image) || content.style.getPropertyValue("--page-zoom") !== String(scale)) return;
            const page = image.getBoundingClientRect();
            const bounds = content.getBoundingClientRect();
            const insetX = image.closest(".page-spread") ? 0 : Math.max(0, (bounds.width - page.width) / 2);
            const insetY = Math.max(0, (bounds.height - page.height) / 2);
            content.scrollBy(page.left - bounds.left - insetX, page.top - bounds.top - insetY);
        };
        if (image.complete) align();
        else image.addEventListener("load", align, { ...options, once: true });
    }

    // Document shortcuts need synchronous preventDefault, even with focus outside the reader.
    document.addEventListener("keydown", event => {
        if (!reader.isConnected || event.defaultPrevented || document.querySelector("dialog[open]")
            || event.altKey || event.ctrlKey || event.metaKey || event.shiftKey
            || event.target.closest("input, textarea, select, [contenteditable]")) return;

        const button = reader.querySelector(`[data-reader-key="${CSS.escape(event.key)}"]`);
        if (button) {
            event.preventDefault();
            button.click();
        }
    }, options);

    function cancelGesture() {
        pointer = undefined;
        component.invokeMethod("CancelGesture");
    }

    document.addEventListener("pointerdown", event => {
        if (!reader.contains(event.target) || event.target.closest(".reader-menu")) {
            cancelGesture();
            return;
        }
        const onPage = !!event.target.closest(".reader-pages") && event.isPrimary && event.button === 0;
        const canPan = viewport?.scale > 1 || content.scrollWidth > content.clientWidth;
        const active = component.invokeMethod("StartGesture", onPage, event.clientX, event.clientY,
            event.timeStamp, event.pointerType === "touch", canPan);
        pointer = active ? event : undefined;
    }, options);
    document.addEventListener("pointermove", event => {
        if (pointer?.pointerId === event.pointerId) component.invokeMethod("MoveGesture", event.clientX, event.clientY);
    }, options);
    function finishGesture(point, time) {
        pointer = undefined;
        const { left, width } = viewport?.scale > 1
            ? { left: viewport.offsetLeft, width: viewport.width }
            : reader.getBoundingClientRect();
        component.invokeMethodAsync("FinishGesture", point.clientX, point.clientY, time, left, width).catch(console.error);
    }
    document.addEventListener("pointerup", event => {
        if (pointer?.pointerId === event.pointerId) finishGesture(event, event.timeStamp);
    }, options);
    // Native panning cancels pointer events. touchend still reports a swipe if nothing scrolled.
    document.addEventListener("pointercancel", () => {
        if (pointer?.pointerType === "touch") component.invokeMethod("MarkPan");
        else cancelGesture();
    }, options);

    // Only intercept two fingers; leave one-finger scrolling and momentum to the browser.
    const multiTouch = { ...options, passive: false };
    content.addEventListener("touchstart", event => {
        pair = event.touches.length === 2 && !!event.target.closest(".reader-pages");
        if (!pair) return;
        if (event.cancelable) event.preventDefault();
        pointer = undefined;
        const [a, b] = event.touches;
        component.invokeMethod("StartPair", a.clientX, a.clientY, b.clientX, b.clientY, event.timeStamp);
    }, multiTouch);
    content.addEventListener("touchmove", event => {
        if (!pair || event.touches.length !== 2) return;
        if (event.cancelable) event.preventDefault();
        const [a, b] = event.touches;
        applyZoom(component.invokeMethod("MovePair", a.clientX, a.clientY, b.clientX, b.clientY));
    }, multiTouch);
    document.addEventListener("touchend", event => {
        if (pair) {
            pair = false;
            component.invokeMethodAsync("FinishPair", event.timeStamp).catch(console.error);
        } else if (pointer?.pointerType === "touch") {
            finishGesture(event.changedTouches[0], event.timeStamp);
        }
    }, { ...options, passive: true });
    document.addEventListener("touchcancel", () => {
        pair = false;
        cancelGesture();
    }, options);
    document.addEventListener("scroll", cancelGesture, { ...options, capture: true });
    viewport?.addEventListener("scroll", cancelGesture, options);
    viewport?.addEventListener("resize", cancelGesture, options);

    return {
        fullscreenSupported: Boolean(document.fullscreenEnabled && reader.requestFullscreen),
        applyZoom,
        resetPage,
        detach: () => listeners.abort()
    };
}

export function toggleFullscreen(reader) {
    return document.fullscreenElement ? document.exitFullscreen() : reader.requestFullscreen();
}

export function showDialog(dialog) {
    dialog.showModal();
}

export function closeDialog(dialog) {
    dialog.close();
}
