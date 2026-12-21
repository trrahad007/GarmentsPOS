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
        let pendingSubmitter = null;
        let answer = null; // resolves gp.confirm(...) for buttons handled by script

        const prepare = (question, action, primary) => {
            text.textContent = question;
            ok.textContent = action || "Confirm";
            ok.classList.toggle("gp-button--primary", primary);
            ok.classList.toggle("gp-button--danger", !primary);
        };

        // Scripts ask with: if (await gp.confirm("Clear this sale?", "Clear sale")) { … }
        window.gp.confirm = (question, action, tone) => new Promise((resolve) => {
            pending = null;
            answer = resolve;
            prepare(question, action, tone === "primary");
            dialog.show();
        });

        document.addEventListener("submit", (event) => {
            const form = event.target;
            // The question can sit on the form or on the button pressed (forms with several actions, each with formaction).
            const source = event.submitter?.dataset.gpConfirm ? event.submitter : form;
            if (!(form instanceof HTMLFormElement) || !source.dataset.gpConfirm || form.dataset.gpConfirmed === "1") {
                return;
            }
            event.preventDefault();
            pending = form;
            pendingSubmitter = event.submitter ?? null;
            // Destructive by default; data-gp-confirm-tone="primary" for a positive action such as confirming an order.
            prepare(source.dataset.gpConfirm, source.dataset.gpConfirmAction, source.dataset.gpConfirmTone === "primary");
            dialog.show();
        });

        ok.addEventListener("click", () => {
            if (answer) {
                const resolve = answer;
                answer = null;
                dialog.hide();
                resolve(true);
                return;
            }
            if (!pending) { return; }
            pending.dataset.gpConfirmed = "1";
            dialog.hide();
            pending.requestSubmit(pendingSubmitter);
        });

        confirmElement.addEventListener("hidden.bs.modal", () => {
            if (pending && pending.dataset.gpConfirmed !== "1") { pending = null; }
            if (answer) { answer(false); answer = null; }
        });
    }

    // ---- Goods receiving: "Accept everything outstanding" fills each row's accepted box and clears rejections ----
    document.querySelectorAll("form[data-gp-grn]").forEach((form) => {
        const fill = form.querySelector("[data-gp-grn-fill]");
        if (!fill) { return; }
        fill.addEventListener("click", () => {
            form.querySelectorAll("[data-gp-grn-accepted]").forEach((box) => { box.value = box.dataset.outstanding; });
            form.querySelectorAll("[data-gp-grn-rejected]").forEach((box) => { box.value = ""; });
            toast("info", "Every outstanding item is marked accepted. Change any that were faulty or missing before posting.");
        });
    });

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

    // ---- Purchase order form: add a product's variants as lines, remove lines, live totals (server recomputes) ----
    document.querySelectorAll("form[data-gp-po]").forEach((form) => {
        const rows = form.querySelector("[data-gp-po-rows]");
        const product = form.querySelector("[data-gp-po-product]");
        const addButton = form.querySelector("[data-gp-po-add]");
        const empty = form.querySelector("[data-gp-po-empty]");
        const money = new Intl.NumberFormat("en-US", { minimumFractionDigits: 2, maximumFractionDigits: 2 });
        let nextKey = rows.querySelectorAll("[data-gp-po-row]").length;

        const recalc = () => {
            let units = 0;
            let grand = 0;
            rows.querySelectorAll("[data-gp-po-row]").forEach((row) => {
                const qty = parseInt(row.querySelector("[data-gp-po-qty]").value, 10) || 0;
                const cost = parseFloat(row.querySelector("[data-gp-po-cost]").value) || 0;
                const total = Math.round(qty * cost * 100) / 100;
                units += qty;
                grand += total;
                row.querySelector("[data-gp-po-total]").textContent = qty > 0 ? "৳" + money.format(total) : "—";
            });
            form.querySelector("[data-gp-po-units]").textContent = units.toLocaleString("en-US");
            form.querySelector("[data-gp-po-grand]").textContent = "৳" + money.format(grand);
            empty.hidden = rows.querySelector("[data-gp-po-row]") !== null;
        };

        const cell = (child) => {
            const td = document.createElement("td");
            if (child !== undefined) { td.append(child); }
            return td;
        };

        const input = (name, attrs) => {
            const el = document.createElement("input");
            el.name = name;
            Object.entries(attrs).forEach(([k, v]) => el.setAttribute(k, v));
            return el;
        };

        const addRow = (v) => {
            const key = "n" + (nextKey++);
            const row = document.createElement("tr");
            row.setAttribute("data-gp-po-row", "");
            row.dataset.variantId = String(v.variantId);

            const item = cell();
            item.append(input("Lines.Index", { type: "hidden", value: key }));
            item.append(input(`Lines[${key}].VariantId`, { type: "hidden", value: String(v.variantId) }));
            const code = document.createElement("code");
            code.textContent = v.sku;
            const name = document.createElement("div");
            name.className = "gp-muted gp-cell-note";
            name.textContent = v.productName;
            item.append(code, name);

            const qty = input(`Lines[${key}].Quantity`, { type: "number", min: "0", max: "100000", step: "1", inputmode: "numeric", class: "gp-input gp-input--cell", "aria-label": `Quantity of ${v.sku}`, "data-gp-po-qty": "" });
            const cost = input(`Lines[${key}].UnitCost`, { type: "number", min: "0", step: "any", inputmode: "decimal", class: "gp-input gp-input--cell", "aria-label": `Unit cost of ${v.sku}`, "data-gp-po-cost": "" });
            if (v.suggestedCost > 0) { cost.value = String(v.suggestedCost); }

            const total = cell("—");
            total.className = "gp-num";
            total.setAttribute("data-gp-po-total", "");

            const remove = document.createElement("button");
            remove.type = "button";
            remove.className = "gp-button gp-button--ghost gp-button--small";
            remove.textContent = "Remove";
            remove.setAttribute("aria-label", `Remove ${v.sku}`);
            remove.setAttribute("data-gp-po-remove", "");
            const actions = cell(remove);
            actions.className = "gp-row-actions";

            row.append(item, cell(v.colorName), cell(v.sizeName), cell(qty), cell(cost), total, actions);
            rows.append(row);
        };

        addButton.addEventListener("click", async () => {
            if (!product.value) { product.focus(); return; }
            addButton.disabled = true;
            try {
                const url = `${form.dataset.gpPoVariantsUrl}?productId=${encodeURIComponent(product.value)}`;
                const response = await fetch(url, { headers: { Accept: "application/json" }, credentials: "same-origin" });
                if (!response.ok) { throw new Error(String(response.status)); }
                const variants = await response.json();
                const present = new Set([...rows.querySelectorAll("[data-gp-po-row]")].map((r) => r.dataset.variantId));
                const fresh = variants.filter((v) => !present.has(String(v.variantId)));
                fresh.forEach(addRow);
                recalc();
                if (fresh.length === 0) {
                    gp.toast("info", variants.length === 0 ? "That product has no active sizes and colours." : "That product's items are already on the order.");
                } else {
                    rows.querySelector(`[data-variant-id="${fresh[0].variantId}"] [data-gp-po-qty]`).focus();
                    product.value = "";
                }
            } catch {
                gp.toast("error", "Couldn't load that product's items. Check your connection and try again.");
            } finally {
                addButton.disabled = false;
            }
        });

        rows.addEventListener("click", (event) => {
            const button = event.target.closest("[data-gp-po-remove]");
            if (button) { button.closest("[data-gp-po-row]").remove(); recalc(); }
        });
        rows.addEventListener("input", recalc);
        recalc();
    });

    // ---- Notification bell: refresh the unread count every minute while the page is visible ----
    document.querySelectorAll("[data-gp-bell]").forEach((bell) => {
        const count = bell.querySelector("[data-gp-bell-count]");
        const button = bell.querySelector("[data-gp-bell-button]");
        const refresh = async () => {
            if (document.hidden) { return; }
            try {
                const response = await fetch(bell.dataset.gpBellUrl, { headers: { Accept: "application/json" }, credentials: "same-origin" });
                if (!response.ok || !(response.headers.get("content-type") || "").includes("json")) { return; }
                const { unread } = await response.json();
                count.textContent = unread > 99 ? "99+" : String(unread);
                count.hidden = unread === 0;
                button.setAttribute("aria-label", unread === 0 ? "Notifications" : `Notifications, ${unread} unread`);
            } catch {
                // Offline or signed out: keep the last count; the next page load shows the truth.
            }
        };
        window.setInterval(refresh, 60000);
        document.addEventListener("visibilitychange", refresh);
    });

    // Report pages: "Print" prints the page as it is (print styles in app.css hide the app chrome and filters).
    document.querySelectorAll("[data-gp-print]").forEach((button) => button.addEventListener("click", () => window.print()));
})();
