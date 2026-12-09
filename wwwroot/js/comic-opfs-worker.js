const storageDirectoryName = "comic-blaze";
const manifestFileName = "manifest.json";
const pagesDirectoryName = "pages";
let logLevel = 3;
let commandQueue = Promise.resolve();
let archiveExports;
// A serialized request receives the page through JS interop because JS exports cannot return Task<byte[]>.
let archivePage;

async function loadArchiveExports() {
    const { dotnet } = await import("../_framework/dotnet.js");
    const { getAssemblyExports, getConfig, setModuleImports } = await dotnet.create();
    setModuleImports("comic-worker", {
        writePage,
        setArchivePage(bytes) {
            archivePage = bytes;
        },
    });
    const exports = await getAssemblyExports(getConfig().mainAssemblyName);
    return exports.ComicBlaze.Workers.ComicWorkerExports;
}

function getArchiveExports() {
    return archiveExports ??= loadArchiveExports();
}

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
    const exports = await getArchiveExports();
    try {
        await exports.OpenImport(comicId, fileName, archiveBytes);
        const comicDirectory = await getComicDirectory(comicId, true);
        await getPagesDirectory(comicDirectory, true);
        log(2, `Preparing OPFS storage for ${fileName}.`);
        return comicId;
    } catch (error) {
        try {
            await abortImport(comicId);
        } catch (cleanupError) {
            log(3, "Unable to remove an incomplete import.", cleanupError);
        }
        throw error;
    }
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
        const exports = await getArchiveExports();
        await exports.CloseImport(comicId);
    } finally {
        try {
            await (await getComicRoot(false)).removeEntry(comicId, { recursive: true });
        } catch (error) {
            if (error.name !== "NotFoundError") {
                throw error;
            }
        }
    }
}

async function openArchive(id, fileName, archiveBytes) {
    const exports = await getArchiveExports();
    return JSON.parse(await exports.OpenArchive(id, fileName, archiveBytes));
}

async function getArchivePage(id, index) {
    const exports = await getArchiveExports();
    try {
        await exports.GetArchivePage(id, index);
        return archivePage;
    } finally {
        archivePage = undefined;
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
        case "openArchive":
            return await openArchive(...args);
        case "getArchivePage":
            return await getArchivePage(...args);
        case "closeArchive":
            await (await getArchiveExports()).CloseArchive(args[0]);
            return null;
        case "initialize":
            logLevel = args[0];
            return await getDiagnostics();
        case "beginImport":
            return await beginImport(args[0], args[1]);
        case "extractImportPage": {
            const page = await (await getArchiveExports()).ExtractImportPage(args[0]);
            return page === null ? null : JSON.parse(page);
        }
        case "completeArchiveImport": {
            const exports = await getArchiveExports();
            try {
                return JSON.parse(exports.CompleteImport(args[0]));
            } finally {
                await exports.CloseImport(args[0]);
            }
        }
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
