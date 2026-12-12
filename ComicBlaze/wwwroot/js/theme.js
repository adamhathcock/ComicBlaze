(() => {
    const storageKey = "comic-blaze.theme";
    const root = document.documentElement;
    const themeColor = document.querySelector('meta[name="theme-color"]');
    const systemDark = matchMedia("(prefers-color-scheme: dark)");

    function apply(theme) {
        root.dataset.theme = theme === "classic" ? "classic" : "eva";
        themeColor.content = root.dataset.theme === "classic"
            ? (systemDark.matches ? "#191615" : "#F8F6F3")
            : "#060405";
    }

    try {
        apply(localStorage.getItem(storageKey));
    } catch {
        // The default in index.html is also usable when browser storage is blocked.
    }

    systemDark.addEventListener("change", () => apply(root.dataset.theme));

    window.comicBlazeTheme = {
        get: () => root.dataset.theme,
        set(theme) {
            apply(theme);
            try {
                localStorage.setItem(storageKey, root.dataset.theme);
            } catch {
                // The theme still applies until the page is reloaded.
            }
        },
    };
})();
