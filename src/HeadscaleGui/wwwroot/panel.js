const root = document.documentElement;
const storedTheme = localStorage.getItem("headscale-theme");
if (storedTheme === "light" || storedTheme === "dark") root.dataset.theme = storedTheme;

window.headscalePanel = {
    theme() {
        const dark = root.dataset.theme !== "light";
        root.dataset.theme = dark ? "light" : "dark";
        localStorage.setItem("headscale-theme", root.dataset.theme);
    },
    copy(text) {
        return navigator.clipboard.writeText(text);
    }
};

document.addEventListener("keydown", event => {
    if ((event.ctrlKey || event.metaKey) && event.key.toLowerCase() === "k") {
        const search = document.getElementById("global-search");
        if (search) {
            event.preventDefault();
            search.focus();
        }
    }
});
