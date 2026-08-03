import { dotnet } from "../_framework/dotnet.js";

const storageDirectoryName = "comic-blaze";
const manifestFileName = "manifest.json";
const archiveFileName = "archive";
const pagesDirectoryName = "pages";
let logLevel = 3;
let assemblyExports;

// Matches Microsoft.Extensions.Logging.LogLevel: Trace=0 through None=6.
const noneLogLevel = 6;
const logNames = ["debug", "debug", "info", "warn", "error", "error"];

function log(level, message, details) {
    if (logLevel === noneLogLevel || level < logLevel) {
        return;
    }

    const logger = console[logNames[level]] || console.log;
    logger.call(console, `[Comic Blaze worker] ${message}`, details || "");
}

async function getAssemblyExports() {
    if (assemblyExports) {
        return assemblyExports;
    }

    log(2, "Starting the .NET archive worker.");
    const { getAssemblyExports: getExports, getConfig } = await dotnet.create();
    const config = getConfig();
    assemblyExports = await getExports(config.mainAssemblyName);
    return assemblyExports;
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
    const bytes = new TextEncoder().encode(JSON.stringify(manifest));
    await writeFile(comicDirectory, manifestFileName, bytes);
}

async function readManifest(comicDirectory) {
    const bytes = await readFile(comicDirectory, manifestFileName);
    return JSON.parse(new TextDecoder().decode(bytes));
}

function pageFileName(pageIndex) {
    return `${pageIndex}.page`;
}

async function fileExists(directory, name) {
    try {
        await directory.getFileHandle(name);
        return true;
    } catch (error) {
        if (error.name === "NotFoundError") {
            return false;
        }

        throw error;
    }
}

async function extractAndStorePages(comicId, comicDirectory, manifest) {
    const pagesDirectory = await getPagesDirectory(comicDirectory, true);
    const exports = await getAssemblyExports();
    for (let index = 0; index < manifest.pages.length; index++) {
        const pageBytes = new Uint8Array(exports.ComicBlaze.Workers.ComicWorkerExports.GetPage(comicId, index));
        await writeFile(pagesDirectory, pageFileName(index), pageBytes);
        manifest.extractedPageCount = index + 1;

        if ((index + 1) % 8 === 0 || index + 1 === manifest.pages.length) {
            await writeManifest(comicDirectory, manifest);
        }
    }
}

async function importComic(fileName, archiveBytes) {
    const comicId = crypto.randomUUID();
    const comicDirectory = await getComicDirectory(comicId, true);
    const archive = new Uint8Array(archiveBytes);
    try {
        log(2, `Storing ${fileName} in OPFS.`);
        await writeFile(comicDirectory, archiveFileName, archive);

        const exports = await getAssemblyExports();
        const pages = JSON.parse(exports.ComicBlaze.Workers.ComicWorkerExports.OpenArchive(comicId, archive));
        const manifest = {
            id: comicId,
            name: fileName,
            archiveBytes: archive.byteLength,
            storedAt: new Date().toISOString(),
            pages,
            extractedPageCount: 0,
        };
        await writeManifest(comicDirectory, manifest);
        await extractAndStorePages(comicId, comicDirectory, manifest);
        log(2, `Stored ${manifest.extractedPageCount} extracted pages for ${fileName}.`);
        return manifest;
    } catch (error) {
        await closeComic(comicId);
        await (await getComicRoot()).removeEntry(comicId, { recursive: true });
        throw error;
    }
}

async function openComic(comicId) {
    const comicDirectory = await getComicDirectory(comicId);
    const manifest = await readManifest(comicDirectory);
    const archive = await readFile(comicDirectory, archiveFileName);
    const exports = await getAssemblyExports();
    exports.ComicBlaze.Workers.ComicWorkerExports.OpenArchive(comicId, archive);
    log(1, `Opened ${manifest.name} from OPFS.`);
    return manifest;
}

async function getPage(comicId, pageIndex) {
    const comicDirectory = await getComicDirectory(comicId);
    const pagesDirectory = await getPagesDirectory(comicDirectory);
    const pageName = pageFileName(pageIndex);
    if (await fileExists(pagesDirectory, pageName)) {
        return await readFile(pagesDirectory, pageName);
    }

    const exports = await getAssemblyExports();
    const pageBytes = new Uint8Array(exports.ComicBlaze.Workers.ComicWorkerExports.GetPage(comicId, pageIndex));
    await writeFile(pagesDirectory, pageName, pageBytes);

    const manifest = await readManifest(comicDirectory);
    manifest.extractedPageCount = Math.max(manifest.extractedPageCount || 0, pageIndex + 1);
    await writeManifest(comicDirectory, manifest);
    return pageBytes;
}

async function closeComic(comicId) {
    if (assemblyExports) {
        assemblyExports.ComicBlaze.Workers.ComicWorkerExports.CloseArchive(comicId);
    }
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
    for await (const [comicId, handle] of root.entries()) {
        if (handle.kind !== "directory") {
            continue;
        }

        try {
            const manifest = await readManifest(handle);
            comics.push(manifest);
        } catch (error) {
            log(3, `Ignoring unreadable stored comic ${comicId}.`, error);
        }
    }

    return comics.sort((left, right) => right.storedAt.localeCompare(left.storedAt));
}

async function deleteComic(comicId) {
    await closeComic(comicId);
    const root = await getComicRoot(false);
    await root.removeEntry(comicId, { recursive: true });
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
            await getAssemblyExports();
            return await getDiagnostics();
        case "importComic":
            return await importComic(args[0], args[1]);
        case "openComic":
            return await openComic(args[0]);
        case "getPage":
            return await getPage(args[0], args[1]);
        case "closeComic":
            await closeComic(args[0]);
            return null;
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

self.addEventListener("message", async event => {
    const { id, command, args } = event.data;
    try {
        const result = await dispatch(command, args);
        if (result instanceof Uint8Array) {
            const copy = new Uint8Array(result);
            self.postMessage({ id, result: copy }, [copy.buffer]);
        } else {
            self.postMessage({ id, result });
        }
    } catch (error) {
        log(4, `Worker command ${command} failed.`, error);
        self.postMessage({ id, error: error instanceof Error ? error.message : String(error) });
    }
});
