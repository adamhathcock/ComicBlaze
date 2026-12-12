importScripts("js/share-target.js", "service-worker-assets.js");

const prefix = `comicblaze:${self.registration.scope}:shell:`;
const cacheName = prefix + "v2:" + self.assetsManifest.version;
// Cloudflare Pages redirects index.html to the scope root. Safari rejects
// cached responses with a redirect history for navigation requests.
const appRoot = self.registration.scope;
const assets = self.assetsManifest.assets
    .filter(asset => /\.(js|css|wasm|dat|json|png|webmanifest|woff2?|html)$/.test(asset.url))
    .filter(asset => !asset.url.startsWith("service-worker"))
    .map(asset => new Request(new URL(asset.url === "index.html" ? "./" : asset.url, appRoot), {
        integrity: asset.hash, cache: "reload", redirect: "error"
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

    const key = request.mode === "navigate" ? appRoot : request;
    event.respondWith(caches.match(key, { cacheName, ignoreSearch: true })
        .then(response => response || fetch(request)));
});
