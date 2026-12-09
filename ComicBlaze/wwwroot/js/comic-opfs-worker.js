let logLevel = 3;
let commandQueue = Promise.resolve();
let workerExports;
// Requests are serialized so a page buffer can be transferred without a JSON round trip.
let pageBytes;
let importStorageFailure;

// Separate workers in different tabs can reuse a directory name after deletion.
const libraryLock = "comic-blaze:library";
const lockedLibraryCommands = new Set(["AbortImport", "DeleteComic", "GetPage"]);
const importCommands = new Set(["BeginImport", "ExtractImportPage", "CompleteImport"]);

async function loadWorkerExports() {
    const { dotnet } = await import("../_framework/dotnet.js");
    const { getAssemblyExports, getConfig, setModuleImports } = await dotnet.create();
    setModuleImports("comic-worker", {
        async ensureDirectory(path) {
            await useImportStorage(() => getDirectory(path, true));
        },
        tryCreateDirectory: (path, name) => useImportStorage(() => tryCreateDirectory(path, name)),
        readText,
        writeText: (path, name, data) => useImportStorage(() => writeFile(path, name, data)),
        readPage,
        writeBytes: (path, name, data) => useImportStorage(() => writeFile(path, name, data)),
        listDirectories,
        removeDirectory,
        log,
        setPageBytes(bytes) {
            pageBytes = bytes;
        }
    });
    const exports = await getAssemblyExports(getConfig().mainAssemblyName);
    return exports.ComicBlaze.Workers.ComicWorkerExports;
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

async function getDirectory(path, create = false) {
    let directory = await navigator.storage.getDirectory();
    for (const name of path) {
        directory = await directory.getDirectoryHandle(name, { create });
    }
    return directory;
}

async function tryCreateDirectory(parentPath, name) {
    return navigator.locks.request(libraryLock, async () => {
        const parent = await getDirectory(parentPath, true);
        try {
            await parent.getDirectoryHandle(name);
            return false;
        } catch (error) {
            if (error.name === "TypeMismatchError") {
                return false;
            }
            if (error.name !== "NotFoundError") {
                throw error;
            }
        }

        await parent.getDirectoryHandle(name, { create: true });
        return true;
    });
}

async function readFile(path, name) {
    const directory = await getDirectory(path);
    const handle = await directory.getFileHandle(name);
    return await handle.getFile();
}

async function readText(path, name) {
    try {
        return await (await readFile(path, name)).text();
    } catch (error) {
        if (error.name === "NotFoundError") {
            return null;
        }
        throw error;
    }
}

async function readPage(path, name) {
    const file = await readFile(path, name);
    pageBytes = new Uint8Array(await file.arrayBuffer());
}

async function writeFile(path, name, data) {
    const directory = await getDirectory(path);
    const handle = await directory.getFileHandle(name, { create: true });
    const writable = await handle.createWritable();
    try {
        await writable.write(data);
        await writable.close();
    } catch (error) {
        await writable.abort().catch(() => {});
        throw error;
    }
}

async function useImportStorage(operation) {
    try {
        return await operation();
    } catch (error) {
        // Preserve OPFS context across the call into .NET, which only returns exception text.
        importStorageFailure = error.name === "QuotaExceededError" ? "quota" : "unavailable";
        throw error;
    }
}

async function listDirectories(path) {
    let directory;
    try {
        directory = await getDirectory(path);
    } catch (error) {
        if (error.name === "NotFoundError") {
            return "[]";
        }
        throw error;
    }

    const names = [];
    for await (const [name, handle] of directory.entries()) {
        if (handle.kind === "directory") {
            names.push(name);
        }
    }

    return JSON.stringify(names);
}

async function removeDirectory(parentPath, name, ignoreMissing) {
    try {
        const directory = await getDirectory(parentPath);
        await directory.removeEntry(name, { recursive: true });
    } catch (error) {
        if (!ignoreMissing || error.name !== "NotFoundError") {
            throw error;
        }
    }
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
        case "getDiagnostics":
            return await getDiagnostics();
        case "setLogLevel":
            logLevel = args[0];
            return null;
    }

    const exports = await (workerExports ??= loadWorkerExports());
    if (!Object.hasOwn(exports, command)) {
        throw new Error(`Unknown worker command: ${command}`);
    }

    const isImport = importCommands.has(command);
    try {
        const runCommand = () => exports[command](...args);
        const result = lockedLibraryCommands.has(command)
            ? await navigator.locks.request(libraryLock, runCommand)
            : await runCommand();
        const value = pageBytes ?? (typeof result === "string" ? JSON.parse(result) : null);
        return isImport ? { value } : value;
    } catch (error) {
        if (isImport && importStorageFailure) {
            log(4, `Library storage failed during ${command}.`, error);
            return { storageFailure: importStorageFailure, message: String(error) };
        }
        throw error;
    } finally {
        pageBytes = undefined;
        importStorageFailure = undefined;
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
