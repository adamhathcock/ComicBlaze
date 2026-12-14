let worker;
let rejectRequest;

export function supportsOpfs() {
    return Boolean(navigator.storage?.getDirectory);
}

// ComicOpfsStorage sends one request at a time, including during cancellation.
export async function request(command, args, lockLibrary, logLevel) {
    worker ??= new Worker(new URL("./comic-opfs-worker.js", import.meta.url), { type: "module" });
    try {
        return await new Promise((resolve, reject) => {
            rejectRequest = reject;
            worker.onmessage = event => resolve(event.data);
            worker.onerror = event => dispose(event.message);
            worker.onmessageerror = () => dispose("Unable to receive the worker response.");

            // A view over the WASM heap cannot itself be transferred.
            const transfers = [];
            const values = args.map(arg => {
                if (!(arg instanceof Uint8Array)) return arg;
                const copy = new Uint8Array(arg);
                transfers.push(copy.buffer);
                return copy;
            });
            worker.postMessage({ command, args: values, lockLibrary, logLevel }, transfers);
        });
    } finally {
        rejectRequest = undefined;
    }
}

export function dispose(message) {
    worker?.terminate();
    worker = undefined;
    rejectRequest?.(new Error(message || "The comic storage worker stopped."));
}
