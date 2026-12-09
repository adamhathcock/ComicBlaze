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
        const error = new Error(event.message || "The comic worker stopped unexpectedly.");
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
        try {
            worker.postMessage({ id, command, args }, transferables);
        } catch (error) {
            pendingRequests.delete(id);
            reject(error);
        }
    });
}

export async function initialize(logLevel) {
    if (!navigator.storage?.getDirectory) {
        return { isSupported: false, isPersistent: false, usageBytes: 0, quotaBytes: 0 };
    }

    return await request("initialize", [logLevel]);
}

export async function beginImport(fileName, archiveBytes) {
    return await requestWithArchive("beginImport", [fileName], archiveBytes);
}

function requestWithArchive(command, args, archiveBytes) {
    // JS interop can expose a view over the WASM heap, whose buffer is not transferable.
    const transferableBytes = new Uint8Array(archiveBytes);
    return request(command, [...args, transferableBytes], [transferableBytes.buffer]);
}

export async function openArchive(id, fileName, archiveBytes) {
    return await requestWithArchive("openArchive", [id, fileName], archiveBytes);
}

export async function getArchivePage(id, index) {
    return await request("getArchivePage", [id, index]);
}

export async function closeArchive(id) {
    if (worker) {
        await request("closeArchive", [id]);
    }
}

export async function extractImportPage(comicId) {
    return await request("extractImportPage", [comicId]);
}

export async function completeArchiveImport(comicId) {
    return await request("completeArchiveImport", [comicId]);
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
