// The share POST and the library page run in different contexts. Keep the
// multipart body locally until Blazor's file input is ready.
if (typeof window === "undefined") {
    const scope = self.registration.scope;
    self.addEventListener("fetch", event => {
        const request = event.request;
        if (request.method === "POST" && request.url === new URL("share", scope).href) {
            event.respondWith(receiveShare(request, scope));
        }
    });
}

async function receiveShare(request, scope) {
    const destination = new URL(scope);
    try {
        const cache = await caches.open(`comicblaze:${scope}:shares`);
        for (const key of await cache.keys()) {
            const timestamp = Number(new URL(key.url).searchParams.get("shared"));
            if (timestamp < Date.now() - 3600000) await cache.delete(key);
        }
        destination.searchParams.set("shared", Date.now());
        destination.searchParams.set("id", crypto.randomUUID());
        await cache.put(destination, new Response(request.body, {
            headers: { "Content-Type": request.headers.get("Content-Type") }
        }));
    } catch {
        destination.search = "?shared=failed";
    }
    return Response.redirect(destination, 303);
}

async function importSharedComics(input) {
    const url = new URL(location.href);
    history.replaceState(history.state, "", document.baseURI);
    const cache = await caches.open(`comicblaze:${document.baseURI}:shares`);
    const response = await cache.match(url);
    if (!response) throw new Error("Shared files unavailable");
    try {
        const data = await response.formData();
        const transfer = new DataTransfer();
        for (const file of data.getAll("comics")) {
            if (file instanceof File) transfer.items.add(file);
        }
        if (!transfer.files.length) throw new Error("No comic files shared");
        input.files = transfer.files;
        input.dispatchEvent(new Event("change", { bubbles: true }));
    } finally {
        await cache.delete(url);
    }
}
