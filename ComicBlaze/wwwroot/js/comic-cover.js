const covers = new IntersectionObserver(entries => {
    for (const { target, isIntersecting } of entries) {
        if (isIntersecting && target.isConnected && !target.requested) {
            target.requested = true;
            covers.unobserve(target);
            target.dispatchEvent(new Event("load", { bubbles: true }));
        }
    }
}, { rootMargin: "300px" });

customElements.define("comic-cover", class extends HTMLElement {
    connectedCallback() {
        if (!this.requested) covers.observe(this);
    }

    disconnectedCallback() {
        covers.unobserve(this);
    }
});

window.drawComicCover = async (canvas, bytes, type) => {
    const image = await createImageBitmap(new Blob([bytes], { type }));
    try {
        const scale = Math.min(canvas.width / image.width, canvas.height / image.height);
        const width = image.width * scale;
        const height = image.height * scale;
        canvas.getContext("2d").drawImage(image,
            (canvas.width - width) / 2, (canvas.height - height) / 2, width, height);
    } finally {
        image.close();
    }
};
