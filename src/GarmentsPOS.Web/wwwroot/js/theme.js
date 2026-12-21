// Light/dark theme. Loaded in <head> without defer so the page never flashes the wrong colours.
// The choice is a per-browser convenience kept in localStorage; without one the system setting decides.
// Buttons marked [data-gp-theme-toggle] switch it; pages listening for "gp:themechange" (charts) redraw.
(function () {
    "use strict";
    var key = "gp-theme";
    var root = document.documentElement;

    function stored() {
        try {
            var value = window.localStorage.getItem(key);
            return value === "dark" || value === "light" ? value : null;
        } catch (e) {
            return null;
        }
    }

    function system() {
        return window.matchMedia && window.matchMedia("(prefers-color-scheme: dark)").matches ? "dark" : "light";
    }

    function apply(theme) {
        root.setAttribute("data-theme", theme);
        root.setAttribute("data-bs-theme", theme);
        document.querySelectorAll("[data-gp-theme-toggle]").forEach(function (button) {
            button.setAttribute("aria-pressed", theme === "dark" ? "true" : "false");
            button.setAttribute("aria-label", theme === "dark" ? "Switch to light mode" : "Switch to dark mode");
            button.setAttribute("title", theme === "dark" ? "Light mode" : "Dark mode");
        });
    }

    apply(stored() || system());

    if (window.matchMedia) {
        window.matchMedia("(prefers-color-scheme: dark)").addEventListener("change", function () {
            if (!stored()) {
                apply(system());
                document.dispatchEvent(new CustomEvent("gp:themechange"));
            }
        });
    }

    document.addEventListener("DOMContentLoaded", function () {
        apply(root.getAttribute("data-theme"));
        document.addEventListener("click", function (event) {
            var button = event.target.closest ? event.target.closest("[data-gp-theme-toggle]") : null;
            if (!button) {
                return;
            }
            var next = root.getAttribute("data-theme") === "dark" ? "light" : "dark";
            try {
                window.localStorage.setItem(key, next);
            } catch (e) {
                // Storage can be unavailable (private mode); the switch still works for this page.
            }
            apply(next);
            document.dispatchEvent(new CustomEvent("gp:themechange"));
        });
    });
})();
