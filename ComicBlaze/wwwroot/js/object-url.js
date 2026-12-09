export async function createObjectUrl(bytes, contentType) {
    const url = URL.createObjectURL(new Blob([bytes], { type: contentType }));
    const image = new Image();
    image.src = url;
    try {
        await image.decode();
        return url;
    } catch (error) {
        URL.revokeObjectURL(url);
        throw error;
    }
}

export function revokeObjectUrl(url) {
    URL.revokeObjectURL(url);
}
