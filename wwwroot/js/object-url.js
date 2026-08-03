export function createObjectUrl(bytes, contentType) {
    return URL.createObjectURL(new Blob([bytes], { type: contentType }));
}

export function revokeObjectUrl(url) {
    URL.revokeObjectURL(url);
}
