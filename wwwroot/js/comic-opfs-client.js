let worker;
let nextRequestId = 0;
const pendingRequests = new Map();

function createWorker() {
    if (worker) {
        return;
    }

    worker = new Worker(new URL("./comic-opfs-worker.js", import.meta.url), { type: "module" });
    worker.addEventListener("message", event => {
        const { id, result, error } = event.data;
        const request = pendingRequests.get(id);
        if (!request) {
            return;
        }

        pendingRequests.delete(id);
        if (error) {
            request.reject(new Error(error));
        } else {
            request.resolve(result);
        }
    });
    worker.addEventListener("error", event => {
        const error = new Error(event.message || "The comic storage worker stopped unexpectedly.");
        for (const request of pendingRequests.values()) {
            request.reject(error);
        }

        pendingRequests.clear();
        worker?.terminate();
        worker = undefined;
    });
}

function request(command, args = [], transferables = []) {
    createWorker();
    const id = ++nextRequestId;
    return new Promise((resolve, reject) => {
        pendingRequests.set(id, { resolve, reject });
        worker.postMessage({ id, command, args }, transferables);
    });
}

export async function initialize(logLevel) {
    if (!navigator.storage?.getDirectory) {
        return { isSupported: false, isPersistent: false, usageBytes: 0, quotaBytes: 0 };
    }

    return await request("initialize", [logLevel]);
}

export async function beginImport(fileName, archiveBytes) {
    return await request("beginImport", [fileName, archiveBytes]);
}

export async function writePage(comicId, pageIndex, pageBytes) {
    // JS interop can expose a view over the WASM heap, whose buffer is not transferable.
    const transferableBytes = new Uint8Array(pageBytes);
    await request("writePage", [comicId, pageIndex, transferableBytes], [transferableBytes.buffer]);
}

export async function completeImport(manifest) {
    await request("completeImport", [manifest]);
}

export async function abortImport(comicId) {
    await request("abortImport", [comicId]);
}

export async function openComic(comicId) {
    return await request("openComic", [comicId]);
}

export async function getPage(comicId, pageIndex) {
    return await request("getPage", [comicId, pageIndex]);
}

export async function listComics() {
    return await request("listComics");
}

export async function deleteComic(comicId) {
    await request("deleteComic", [comicId]);
}

export async function getDiagnostics() {
    return await request("getDiagnostics");
}

export async function requestPersistentStorage() {
    return await navigator.storage.persist();
}

export async function setLogLevel(logLevel) {
    await request("setLogLevel", [logLevel]);
}

export function dispose() {
    worker?.terminate();
    worker = undefined;
    const error = new Error("The comic storage worker was disposed.");
    for (const request of pendingRequests.values()) {
        request.reject(error);
    }

    pendingRequests.clear();
}
