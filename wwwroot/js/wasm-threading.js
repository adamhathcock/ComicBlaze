export function assertAvailable() {
    if (!crossOriginIsolated || typeof SharedArrayBuffer === "undefined") {
        throw new Error("Comic Blaze requires a cross-origin-isolated browser context to process archives off the UI thread.");
    }
}
