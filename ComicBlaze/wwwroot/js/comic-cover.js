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

window.comicCoverContext = canvas => canvas.getContext("2d");
