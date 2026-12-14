// Apply the saved palette before Blazor starts to avoid a flash of the default theme.
const systemDark = matchMedia("(prefers-color-scheme: dark)");
function applyComicTheme(theme) {
    document.documentElement.dataset.theme = theme;
    document.querySelector('meta[name="theme-color"]').content = theme === "classic"
        ? (systemDark.matches ? "#191615" : "#F8F6F3")
        : "#060405";
}

try {
    if (localStorage.getItem("comic-blaze.theme") === "classic") applyComicTheme("classic");
} catch {
    // Keep the default when storage is blocked.
}
systemDark.addEventListener("change", () => applyComicTheme(document.documentElement.dataset.theme));
