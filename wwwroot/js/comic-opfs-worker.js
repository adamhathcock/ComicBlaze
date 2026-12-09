const storageDirectoryName = "comic-blaze";
const manifestFileName = "manifest.json";
const pagesDirectoryName = "pages";
let logLevel = 3;
let commandQueue = Promise.resolve();

// Matches Microsoft.Extensions.Logging.LogLevel: Trace=0 through None=6.
const noneLogLevel = 6;
const logNames = ["debug", "debug", "info", "warn", "error", "error"];

function log(level, message, details) {
    if (logLevel === noneLogLevel || level < logLevel) {
        return;
    }

    const logger = console[logNames[level]] || console.log;
    logger.call(console, `[Comic Blaze storage worker] ${message}`, details || "");
}

async function getComicRoot(create = true) {
    const root = await navigator.storage.getDirectory();
    return await root.getDirectoryHandle(storageDirectoryName, { create });
}

async function getComicDirectory(comicId, create = false) {
    const root = await getComicRoot(create);
    return await root.getDirectoryHandle(comicId, { create });
}

async function getPagesDirectory(comicDirectory, create = false) {
    return await comicDirectory.getDirectoryHandle(pagesDirectoryName, { create });
}

async function writeFile(directory, name, bytes) {
    const handle = await directory.getFileHandle(name, { create: true });
    const writable = await handle.createWritable();
    try {
        await writable.write(bytes);
    } finally {
        await writable.close();
    }
}

async function readFile(directory, name) {
    const handle = await directory.getFileHandle(name);
    const file = await handle.getFile();
    return new Uint8Array(await file.arrayBuffer());
}

async function writeManifest(comicDirectory, manifest) {
    await writeFile(comicDirectory, manifestFileName, new TextEncoder().encode(JSON.stringify(manifest)));
}

async function readManifest(comicDirectory) {
    return JSON.parse(new TextDecoder().decode(await readFile(comicDirectory, manifestFileName)));
}

function pageFileName(pageIndex) {
    return `${pageIndex}.page`;
}

async function beginImport(fileName, archiveBytes) {
    const comicId = crypto.randomUUID();
    const comicDirectory = await getComicDirectory(comicId, true);
    await getPagesDirectory(comicDirectory, true);
    log(2, `Preparing OPFS storage for ${fileName}.`);
    return comicId;
}

async function writePage(comicId, pageIndex, pageBytes) {
    const comicDirectory = await getComicDirectory(comicId);
    await writeFile(await getPagesDirectory(comicDirectory), pageFileName(pageIndex), pageBytes);
}

async function completeImport(manifest) {
    if (manifest.extractedPageCount !== manifest.pages.length) {
        throw new Error("Cannot commit an incomplete comic import.");
    }

    const comicDirectory = await getComicDirectory(manifest.id);
    await writeManifest(comicDirectory, manifest);
    log(2, `Stored ${manifest.extractedPageCount} extracted pages for ${manifest.name}.`);
}

async function abortImport(comicId) {
    try {
        await (await getComicRoot(false)).removeEntry(comicId, { recursive: true });
        log(2, `Removed incomplete import ${comicId}.`);
    } catch (error) {
        if (error.name !== "NotFoundError") {
            throw error;
        }
    }
}

async function openComic(comicId) {
    const manifest = await readManifest(await getComicDirectory(comicId));
    if (manifest.extractedPageCount !== manifest.pages.length) {
        throw new Error("This comic import is incomplete.");
    }

    return manifest;
}

async function getPage(comicId, pageIndex) {
    const comicDirectory = await getComicDirectory(comicId);
    return await readFile(await getPagesDirectory(comicDirectory), pageFileName(pageIndex));
}

async function listComics() {
    let root;
    try {
        root = await getComicRoot(false);
    } catch (error) {
        if (error.name === "NotFoundError") {
            return [];
        }

        throw error;
    }

    const comics = [];
    for await (const [, handle] of root.entries()) {
        if (handle.kind !== "directory") {
            continue;
        }

        try {
            const manifest = await readManifest(handle);
            if (manifest.extractedPageCount === manifest.pages.length) {
                comics.push(manifest);
            }
        } catch (error) {
            log(3, "Ignoring incomplete stored comic.", error);
        }
    }

    return comics.sort((left, right) => right.storedAt.localeCompare(left.storedAt));
}

async function deleteComic(comicId) {
    await (await getComicRoot(false)).removeEntry(comicId, { recursive: true });
    log(2, `Deleted stored comic ${comicId}.`);
}

async function getDiagnostics() {
    const estimate = await navigator.storage.estimate();
    return {
        isSupported: Boolean(navigator.storage?.getDirectory),
        isPersistent: await navigator.storage.persisted(),
        usageBytes: estimate.usage || 0,
        quotaBytes: estimate.quota || 0,
    };
}

async function dispatch(command, args) {
    switch (command) {
        case "initialize":
            logLevel = args[0];
            return await getDiagnostics();
        case "beginImport":
            return await beginImport(args[0], args[1]);
        case "writePage":
            await writePage(args[0], args[1], args[2]);
            return null;
        case "completeImport":
            await completeImport(args[0]);
            return null;
        case "abortImport":
            await abortImport(args[0]);
            return null;
        case "openComic":
            return await openComic(args[0]);
        case "getPage":
            return await getPage(args[0], args[1]);
        case "listComics":
            return await listComics();
        case "deleteComic":
            await deleteComic(args[0]);
            return null;
        case "getDiagnostics":
            return await getDiagnostics();
        case "setLogLevel":
            logLevel = args[0];
            return null;
        default:
            throw new Error(`Unknown worker command: ${command}`);
    }
}

self.addEventListener("message", event => {
    const { id, command, args } = event.data;
    commandQueue = commandQueue
        .then(() => dispatch(command, args))
        .then(result => {
            if (result instanceof Uint8Array) {
                self.postMessage({ id, result }, [result.buffer]);
            } else {
                self.postMessage({ id, result });
            }
        })
        .catch(error => {
            log(4, `Worker command ${command} failed.`, error);
            self.postMessage({ id, error: error instanceof Error ? error.message : String(error) });
        });
});
