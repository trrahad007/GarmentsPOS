// GarmentsPOS application shell: sidebar collapse, mobile navigation and toasts.
// Loaded on every back-office page. No inline scripts (the CSP forbids them).
(() => {
    "use strict";

    const COLLAPSED_KEY = "gp.sidebar.collapsed";
    const shell = document.querySelector("[data-gp-shell]");

    const storage = {
        get(key) {
            try { return window.localStorage.getItem(key); } catch { return null; }
        },
        set(key, value) {
            try { window.localStorage.setItem(key, value); } catch { /* storage unavailable: keep the default */ }
        },
    };

    // ---- Sidebar (desktop collapse, remembered per browser) ----
    if (shell) {
        const collapseButton = shell.querySelector("[data-gp-collapse]");
        const applyCollapsed = (collapsed) => {
            shell.classList.toggle("is-collapsed", collapsed);
            if (collapseButton) {
                collapseButton.setAttribute("aria-expanded", String(!collapsed));
                collapseButton.setAttribute("aria-label", collapsed ? "Expand menu" : "Collapse menu");
                const use = collapseButton.querySelector("use");
                const href = use?.getAttribute("href");
                if (use && href) {
                    use.setAttribute("href", href.replace(/#.*$/, collapsed ? "#panel-left-open" : "#panel-left-close"));
                }
            }
        };
        applyCollapsed(storage.get(COLLAPSED_KEY) === "1");
        collapseButton?.addEventListener("click", () => {
            const collapsed = !shell.classList.contains("is-collapsed");
            applyCollapsed(collapsed);
            storage.set(COLLAPSED_KEY, collapsed ? "1" : "0");
        });

        // ---- Mobile navigation ----
        const openButton = shell.querySelector("[data-gp-menu-open]");
        const setOpen = (open) => {
            shell.classList.toggle("is-nav-open", open);
            openButton?.setAttribute("aria-expanded", String(open));
            if (open) {
                shell.querySelector(".gp-nav-link")?.focus();
            }
        };
        openButton?.addEventListener("click", () => setOpen(true));
        shell.querySelector("[data-gp-scrim]")?.addEventListener("click", () => setOpen(false));
        document.addEventListener("keydown", (event) => {
            if (event.key === "Escape" && shell.classList.contains("is-nav-open")) {
                setOpen(false);
                openButton?.focus();
            }
        });
    }

    // ---- Toasts ----
    const region = document.querySelector("[data-gp-toasts]");
    const AUTO_HIDE_MS = 6000;

    const dismiss = (toast) => toast.remove();

    const arm = (toast) => {
        toast.querySelector("[data-gp-dismiss]")?.addEventListener("click", () => dismiss(toast));
        // Errors stay until dismissed; other messages fade away on their own.
        if (toast.dataset.kind !== "error") {
            window.setTimeout(() => dismiss(toast), AUTO_HIDE_MS);
        }
    };

    region?.querySelectorAll(".gp-toast").forEach(arm);

    const iconFor = { success: "circle-check", error: "triangle-alert", info: "info" };
    const spriteUrl = region?.dataset.sprite ?? "/icons/sprite.svg";

    /** Shows a toast from script code: gp.toast("success", "Saved."). */
    const toast = (kind, message) => {
        if (!region) { return; }
        const safeKind = iconFor[kind] ? kind : "info";
        const element = document.createElement("div");
        element.className = `gp-toast gp-toast--${safeKind}`;
        element.dataset.kind = safeKind;
        element.setAttribute("role", safeKind === "error" ? "alert" : "status");
        element.innerHTML =
            `<svg class="gp-icon" aria-hidden="true"><use href="${spriteUrl}#${iconFor[safeKind]}"></use></svg>` +
            `<div class="gp-toast__message"></div>` +
            `<button type="button" class="gp-icon-button" data-gp-dismiss aria-label="Dismiss">` +
            `<svg class="gp-icon" aria-hidden="true"><use href="${spriteUrl}#x"></use></svg></button>`;
        element.querySelector(".gp-toast__message").textContent = message;
        region.append(element);
        arm(element);
    };

    window.gp = Object.assign(window.gp ?? {}, { toast });

    // ---- Confirmation before destructive or important form submissions ----
    const confirmElement = document.getElementById("gp-confirm");
    if (confirmElement && window.bootstrap) {
        const dialog = window.bootstrap.Modal.getOrCreateInstance(confirmElement);
        const text = confirmElement.querySelector("[data-gp-confirm-text]");
        const ok = confirmElement.querySelector("[data-gp-confirm-ok]");
        let pending = null;

        document.addEventListener("submit", (event) => {
            const form = event.target;
            if (!(form instanceof HTMLFormElement) || !form.dataset.gpConfirm || form.dataset.gpConfirmed === "1") {
                return;
            }
            event.preventDefault();
            pending = form;
            text.textContent = form.dataset.gpConfirm;
            ok.textContent = form.dataset.gpConfirmAction || "Confirm";
            dialog.show();
        });

        ok.addEventListener("click", () => {
            if (!pending) { return; }
            pending.dataset.gpConfirmed = "1";
            dialog.hide();
            pending.requestSubmit();
        });

        confirmElement.addEventListener("hidden.bs.modal", () => {
            if (pending && pending.dataset.gpConfirmed !== "1") { pending = null; }
        });
    }

    // ---- Variant generator: live count of the size × colour combinations that will be created ----
    document.querySelectorAll("form[data-gp-matrix]").forEach((form) => {
        const existing = new Set((form.dataset.gpExisting || "").split(",").filter(Boolean));
        const summary = form.querySelector("[data-gp-matrix-summary]");
        const submit = form.querySelector("[data-gp-matrix-submit]");
        const initial = summary.textContent;
        const checked = (selector) => [...form.querySelectorAll(selector)].filter((box) => box.checked).map((box) => box.value);
        const update = () => {
            const sizes = checked("[data-gp-matrix-size]");
            const colors = checked("[data-gp-matrix-color]");
            if (sizes.length === 0 || colors.length === 0) {
                summary.textContent = initial;
                submit.textContent = "Create variants";
                return;
            }
            let fresh = 0;
            sizes.forEach((s) => colors.forEach((c) => { if (!existing.has(`${s}:${c}`)) { fresh += 1; } }));
            const skipped = sizes.length * colors.length - fresh;
            submit.textContent = fresh === 1 ? "Create 1 variant" : `Create ${fresh} variants`;
            summary.textContent = `${colors.length} colour${colors.length === 1 ? "" : "s"} × ${sizes.length} size${sizes.length === 1 ? "" : "s"}` +
                (skipped > 0 ? `, ${skipped} already exist${skipped === 1 ? "s" : ""} and will be skipped.` : ".");
        };
        form.addEventListener("change", update);
    });
})();
