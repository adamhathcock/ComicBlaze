const libraryLock = "comic-blaze:library";
let storageError;

async function loadWorkerExports() {
    const { dotnet } = await import("../_framework/dotnet.js");
    const { getAssemblyExports, getConfig, setModuleImports } = await dotnet.create();
    setModuleImports("comic-worker", {
        ensureDirectory: path => getDirectory(path, true).catch(storageFailed),
        tryCreateDirectory: (path, name) => navigator.locks.request(libraryLock,
            () => tryCreateDirectory(path, name)).catch(storageFailed),
        readText: (path, name) => readFile(path, name).then(file => file.text()).catch(ifMissing),
        asPageBuffer: bytes => bytes,
        async readPage(path, name) {
            const file = await readFile(path, name);
            return new Uint8Array(await file.arrayBuffer());
        },
        writeFile: (path, name, data) => writeFile(path, name, data).catch(storageFailed),
        listDirectories,
        async removeDirectory(path, name, ignoreMissing) {
            const remove = getDirectory(path).then(dir => dir.removeEntry(name, { recursive: true }));
            await (ignoreMissing ? remove.catch(ifMissing) : remove);
        },
        log: (method, message) => console[method](`[Comic Blaze storage worker] ${message}`)
    });
    const exports = await getAssemblyExports(getConfig().mainAssemblyName);
    return exports.ComicBlaze.Workers.ComicWorkerExports;
}

function ifMissing(error) {
    if (error.name !== "NotFoundError") throw error;
    return null;
}

function storageFailed(error) {
    // DOMException.name is lost when the exception crosses the .NET boundary.
    storageError = error.name;
    throw error;
}

async function getDirectory(path, create = false) {
    let directory = await navigator.storage.getDirectory();
    for (const name of path) {
        directory = await directory.getDirectoryHandle(name, { create });
    }
    return directory;
}

async function tryCreateDirectory(path, name) {
    const parent = await getDirectory(path, true);
    try {
        await parent.getDirectoryHandle(name);
        return false;
    } catch (error) {
        if (error.name === "TypeMismatchError") return false;
        ifMissing(error);
    }
    await parent.getDirectoryHandle(name, { create: true });
    return true;
}

async function readFile(path, name) {
    const directory = await getDirectory(path);
    const handle = await directory.getFileHandle(name);
    return handle.getFile();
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

async function listDirectories(path) {
    const directory = await getDirectory(path).catch(ifMissing);
    const names = [];
    if (directory) {
        for await (const handle of directory.values()) {
            if (handle.kind === "directory") names.push(handle.name);
        }
    }
    return JSON.stringify(names);
}

const ready = loadWorkerExports();
self.onmessage = async ({ data: { command, args, lockLibrary, logLevel } }) => {
    try {
        const exports = await ready;
        exports.SetLogLevel(logLevel);
        if (!Object.hasOwn(exports, command)) throw new Error(`Unknown worker command: ${command}`);
        const run = () => exports[command](...args);
        const result = await (lockLibrary ? navigator.locks.request(libraryLock, run) : run());
        const value = typeof result === "string" ? JSON.parse(result) : result;
        self.postMessage({ value }, value instanceof Uint8Array ? [value.buffer] : []);
    } catch (error) {
        self.postMessage({ error: error.message || String(error), storageError });
    } finally {
        storageError = undefined;
    }
};
