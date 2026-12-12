importScripts("js/share-target.js", "service-worker-assets.js");

const prefix = `comicblaze:${self.registration.scope}:shell:`;
const cacheName = prefix + self.assetsManifest.version;
const assets = self.assetsManifest.assets
    .filter(asset => /\.(js|css|wasm|dat|json|png|webmanifest|woff2?|html)$/.test(asset.url))
    .filter(asset => !asset.url.startsWith("service-worker"))
    .map(asset => new Request(new URL(asset.url, self.registration.scope), {
        integrity: asset.hash, cache: "reload"
    }));

self.addEventListener("install", event => {
    event.waitUntil(caches.open(cacheName).then(cache => cache.addAll(assets)));
});

self.addEventListener("activate", event => {
    event.waitUntil(caches.keys().then(keys => Promise.all(keys
        .filter(key => key.startsWith(prefix) && key !== cacheName)
        .map(key => caches.delete(key)))));
});

self.addEventListener("fetch", event => {
    const request = event.request;
    if (request.method !== "GET" || !request.url.startsWith(self.registration.scope)) return;

    const key = request.mode === "navigate" ? new URL("index.html", self.registration.scope) : request;
    event.respondWith(caches.match(key, { cacheName, ignoreSearch: true })
        .then(response => response || fetch(request)));
});
