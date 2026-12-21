// Point-of-sale screen (POS-03, redesigned). The cart sent to the server holds variants, quantities, requested
// discounts, the customer and the tenders — never prices or totals. Every amount shown comes from the server's
// preview, and the sale itself is priced again at checkout. Data from the server is only written with textContent.
// Shortcuts: F2 scanner, / search, F9 charge (or confirm while paying), Esc closes a dialog, Enter starts the next sale.
(() => {
    "use strict";
    const root = document.querySelector("[data-gp-pos]");
    if (!root) { return; }

    const $ = (selector, scope = document) => scope.querySelector(selector);
    const $$ = (selector, scope = document) => [...scope.querySelectorAll(selector)];
    const money = new Intl.NumberFormat("en-US", { minimumFractionDigits: 2, maximumFractionDigits: 2 });
    const taka = (value) => `৳${money.format(Number(value) || 0)}`;
    const reduceMotion = window.matchMedia("(prefers-reduced-motion: reduce)").matches;
    const sprite = document.querySelector("[data-gp-toasts]")?.dataset.sprite ?? "/icons/sprite.svg";
    const el = (tag, attrs = {}, text) => {
        const node = document.createElement(tag);
        Object.entries(attrs).forEach(([key, value]) => {
            if (value === false || value === null || value === undefined) { return; }
            if (key === "class") { node.className = value; } else { node.setAttribute(key, value === true ? "" : value); }
        });
        if (text !== undefined) { node.textContent = text; }
        return node;
    };
    const icon = (name) => {
        const svg = document.createElementNS("http://www.w3.org/2000/svg", "svg");
        svg.setAttribute("class", "gp-icon");
        svg.setAttribute("aria-hidden", "true");
        const use = document.createElementNS("http://www.w3.org/2000/svg", "use");
        use.setAttribute("href", `${sprite}#${name}`);
        svg.append(use);
        return svg;
    };
    const debounce = (fn, wait) => {
        let timer;
        return (...args) => { clearTimeout(timer); timer = setTimeout(() => fn(...args), wait); };
    };
    const newKey = () => (crypto.randomUUID ? crypto.randomUUID() : `${Date.now()}-${Math.random()}`.replace(/[^0-9a-f]/gi, "").padEnd(32, "0")
        .replace(/^(.{8})(.{4})(.{4})(.{4})(.{12}).*$/, "$1-$2-$3-$4-$5"));
    const imageUrl = (id) => `${root.dataset.imageUrl}/${encodeURIComponent(id)}`;
    const initials = (name) => name.split(/\s+/).filter(Boolean).slice(0, 2).map((w) => w[0].toUpperCase()).join("");

    // Without a photo, an item shows its own colours as a small stack of folded cloth (UI-08); initials only when
    // no colour has a swatch.
    const swatches = (product) => product.variants
        ? [...new Set(product.variants.map((v) => v.colorHex).filter(Boolean))]
        : (product.colorHex ? [product.colorHex] : []);

    function photo(product, className) {
        const box = el("span", { class: className });
        if (product.imageId) {
            box.append(el("img", { src: imageUrl(product.imageId), alt: "", loading: "lazy", decoding: "async" }));
            return box;
        }
        box.classList.add(`${className}--empty`);
        const hexes = swatches(product).slice(0, 4);
        if (hexes.length === 0) {
            box.append(el("span", { "aria-hidden": "true" }, initials(product.name)));
            return box;
        }
        const stack = el("span", { class: "gp-folds", "aria-hidden": "true" });
        hexes.forEach((hex) => {
            const layer = el("span", { class: "gp-folds__layer" });
            layer.style.setProperty("--swatch", hex);
            stack.append(layer);
        });
        box.append(stack);
        return box;
    }

    const maySelfApprove = root.dataset.mayDiscount === "true";
    const state = {
        lines: new Map(), customer: null, key: newKey(), preview: null, busy: false,
        group: "", inStock: false, justAdded: null, invoiceKind: "amount", shownGrand: 0,
    };

    async function call(url, body) {
        try {
            const response = await fetch(url, {
                method: body ? "POST" : "GET",
                credentials: "same-origin",
                headers: body
                    ? { "Content-Type": "application/json", Accept: "application/json", RequestVerificationToken: root.dataset.token }
                    : { Accept: "application/json" },
                body: body ? JSON.stringify(body) : undefined,
            });
            if (response.status === 404) { return { ok: false, status: 404 }; }
            const data = await response.json().catch(() => ({}));
            return { ok: response.ok, status: response.status, data };
        } catch {
            return { ok: false, status: 0, data: { message: "The till can't reach the server. Check the connection and try again." } };
        }
    }

    // ---------------------------------------------------------------- Top bar: clock
    const clock = $("[data-gp-pos-clock]");
    const clockFormat = new Intl.DateTimeFormat("en-GB", { timeZone: "Asia/Dhaka", weekday: "short", day: "numeric", month: "short", hour: "2-digit", minute: "2-digit", hour12: true });
    const tick = () => { if (clock) { clock.textContent = clockFormat.format(new Date()); } };
    tick();
    setInterval(tick, 15000);

    // ---------------------------------------------------------------- Catalogue
    const results = $("[data-gp-pos-results]");
    const search = $("[data-gp-pos-q]");
    const scan = $("[data-gp-pos-scan]");
    const category = $("[data-gp-pos-category]");
    const pills = $("[data-gp-pos-pills]");
    const indicator = $("[data-gp-pos-pill-indicator]");
    const inStock = $("[data-gp-pos-instock]");
    let searchToken = 0;

    function moveIndicator() {
        const active = $(".gp-pos__pill.is-active", pills);
        if (!active || !indicator) { return; }
        indicator.style.setProperty("--x", `${active.offsetLeft}px`);
        indicator.style.setProperty("--w", `${active.offsetWidth}px`);
    }

    pills.addEventListener("click", (event) => {
        const pill = event.target.closest(".gp-pos__pill");
        if (!pill) { return; }
        $$(".gp-pos__pill", pills).forEach((p) => { p.classList.toggle("is-active", p === pill); p.setAttribute("aria-pressed", p === pill ? "true" : "false"); });
        state.group = pill.dataset.group;
        pill.scrollIntoView({ block: "nearest", inline: "nearest", behavior: reduceMotion ? "auto" : "smooth" });
        moveIndicator();
        runSearch();
    });
    window.addEventListener("resize", debounce(moveIndicator, 100));

    inStock.addEventListener("click", () => {
        state.inStock = !state.inStock;
        inStock.setAttribute("aria-pressed", state.inStock ? "true" : "false");
        runSearch();
    });

    function skeletons() {
        results.setAttribute("aria-busy", "true");
        results.replaceChildren(...Array.from({ length: 8 }, () => {
            const card = el("div", { class: "gp-pos__card gp-pos__card--skeleton", "aria-hidden": "true" });
            card.append(el("span", { class: "gp-skeleton gp-skeleton--photo" }), el("span", { class: "gp-skeleton gp-skeleton--line" }), el("span", { class: "gp-skeleton gp-skeleton--line gp-skeleton--short" }));
            return card;
        }));
    }

    function stockBadge(available) {
        if (available <= 0) { return el("span", { class: "gp-pos__stock gp-pos__stock--out" }, "Out of stock"); }
        if (available <= 5) { return el("span", { class: "gp-pos__stock gp-pos__stock--low" }, `${available} left`); }
        return el("span", { class: "gp-pos__stock" }, `${available} in stock`);
    }

    function priceText(variants) {
        const prices = variants.map((v) => Number(v.price));
        const low = Math.min(...prices);
        const high = Math.max(...prices);
        return low === high ? taka(low) : `${taka(low)} – ${taka(high)}`;
    }

    function renderProducts(products) {
        results.setAttribute("aria-busy", "false");
        if (products.length === 0) {
            const empty = el("div", { class: "gp-pos__no-results" });
            empty.append(icon("search"), el("p", {}, state.inStock ? "Nothing in stock matches. Try another name or turn off “In stock only”." : "No items match. Try another name, SKU or barcode."));
            results.replaceChildren(empty);
            return;
        }
        results.replaceChildren(...products.map((product) => {
            const available = product.variants.reduce((sum, v) => sum + Math.max(0, v.available), 0);
            const card = el("button", {
                type: "button", class: `gp-pos__card${available <= 0 ? " is-out" : ""}`,
                "aria-label": `${product.name}, ${priceText(product.variants)}, ${available <= 0 ? "out of stock" : `${available} in stock`}`,
            });
            card.append(photo(product, "gp-pos__card-photo"));
            const body = el("span", { class: "gp-pos__card-body" });
            body.append(el("span", { class: "gp-pos__card-name" }, product.name));
            body.append(el("span", { class: "gp-pos__card-code" }, product.styleCode));
            const colours = [...new Map(product.variants.map((v) => [v.colorName, v.colorHex])).entries()];
            const dots = el("span", { class: "gp-pos__dots", "aria-hidden": "true" });
            colours.slice(0, 6).forEach(([name, hex]) => {
                const dot = el("span", { class: "gp-pos__dot", title: name });
                if (hex) { dot.style.setProperty("--swatch", hex); }
                dots.append(dot);
            });
            if (colours.length > 6) { dots.append(el("span", { class: "gp-pos__dots-more" }, `+${colours.length - 6}`)); }
            body.append(dots);
            const foot = el("span", { class: "gp-pos__card-foot" });
            foot.append(el("span", { class: "gp-pos__card-price" }, priceText(product.variants)), stockBadge(available));
            body.append(foot);
            card.append(body);
            card.addEventListener("click", () => choose(product));
            return card;
        }));
    }

    const runSearch = debounce(async () => {
        const mine = ++searchToken;
        skeletons();
        const params = new URLSearchParams();
        if (search.value.trim()) { params.set("q", search.value.trim()); }
        if (category.value) { params.set("categoryId", category.value); }
        if (state.group) { params.set("itemGroupId", state.group); }
        if (state.inStock) { params.set("inStock", "true"); }
        const result = await call(`${root.dataset.productsUrl}?${params}`);
        if (mine !== searchToken) { return; } // a newer search is on its way
        if (result.ok) {
            renderProducts(result.data);
        } else {
            results.setAttribute("aria-busy", "false");
            results.replaceChildren(el("p", { class: "gp-pos__no-results" }, result.data?.detail ?? result.data?.message ?? "Items couldn't be loaded."));
        }
    }, 220);

    search.addEventListener("input", runSearch);
    category.addEventListener("change", runSearch);

    // A scanner types the code and presses Enter: an exact barcode or SKU adds one unit straight away.
    async function scanCode(input) {
        const code = input.value.trim();
        if (!code) { return; }
        const hit = await call(`${root.dataset.scanUrl}?code=${encodeURIComponent(code)}`);
        if (hit.ok) {
            addToCart(hit.data.product, hit.data.variant, 1);
            input.value = "";
        } else {
            gp.toast("info", `No item has the barcode or SKU “${code}”. Showing matching items instead.`);
            search.value = code;
            input.value = "";
            runSearch();
        }
    }
    scan.addEventListener("keydown", (event) => { if (event.key === "Enter") { event.preventDefault(); scanCode(scan); } });
    search.addEventListener("keydown", (event) => { if (event.key === "Enter") { event.preventDefault(); scanCode(search); } });

    // ---------------------------------------------------------------- Choosing size and colour
    const picker = $("[data-gp-pos-variant]");
    const pick = (name) => $(`[data-variant="${name}"]`, picker);
    const pickState = { product: null, colour: null, variant: null };

    function choose(product) {
        const sellable = product.variants.filter((v) => v.available > 0);
        if (product.variants.length === 1) {
            if (sellable.length === 0) { gp.toast("info", `${product.name} is out of stock here.`); return; }
            addToCart(product, product.variants[0], 1);
            return;
        }
        pickState.product = product;
        pickState.colour = (sellable[0] ?? product.variants[0]).colorName;
        pickState.variant = null;
        pick("photo").replaceChildren(photo(product, "gp-pos-variant__image"));
        pick("name").textContent = product.name;
        pick("meta").textContent = `${product.styleCode} · ${product.categoryName}`;
        pick("price").textContent = priceText(product.variants);
        pick("qty").value = "1";
        renderPicker();
        picker.showModal();
    }

    function renderPicker() {
        const { product } = pickState;
        const colours = [...new Map(product.variants.map((v) => [v.colorName, v])).values()];
        pick("colour-name").textContent = pickState.colour ?? "";
        pick("colours").replaceChildren(...colours.map((v) => {
            const left = product.variants.filter((x) => x.colorName === v.colorName).reduce((sum, x) => sum + Math.max(0, x.available), 0);
            const button = el("button", {
                type: "button", class: `gp-pos-variant__swatch${left <= 0 ? " is-out" : ""}`,
                "aria-pressed": v.colorName === pickState.colour ? "true" : "false", "aria-label": `${v.colorName}${left <= 0 ? ", out of stock" : ""}`, title: v.colorName,
            });
            const chip = el("span", { class: "gp-pos-variant__chip" });
            if (v.colorHex) { chip.style.setProperty("--swatch", v.colorHex); }
            button.append(chip, el("span", { class: "gp-pos-variant__swatch-name" }, v.colorName));
            button.addEventListener("click", () => { pickState.colour = v.colorName; pickState.variant = null; renderPicker(); });
            return button;
        }));
        const sizes = product.variants.filter((v) => v.colorName === pickState.colour);
        if (!pickState.variant) { pickState.variant = sizes.find((v) => v.available > 0) ?? null; }
        pick("sizes").replaceChildren(...sizes.map((v) => {
            const out = v.available <= 0;
            const button = el("button", {
                type: "button", class: "gp-pos-variant__size", disabled: out,
                "aria-pressed": pickState.variant?.id === v.id ? "true" : "false",
                "aria-label": `${v.sizeName}, ${taka(v.price)}, ${out ? "out of stock" : `${v.available} in stock`}`,
            });
            button.append(el("strong", {}, v.sizeName), el("span", {}, out ? "Out" : `${v.available} left`));
            button.addEventListener("click", () => { pickState.variant = v; renderPicker(); });
            return button;
        }));
        const chosen = pickState.variant;
        pick("add").disabled = !chosen;
        pick("add").textContent = chosen ? `Add ${chosen.sizeName} · ${taka(chosen.price)}` : "Choose a size";
        pick("price").textContent = chosen ? taka(chosen.price) : priceText(product.variants);
        const qty = pick("qty");
        qty.max = chosen ? String(chosen.available) : "";
    }

    const stepQty = (delta) => {
        const qty = pick("qty");
        const max = Number(qty.max) || Infinity;
        qty.value = String(Math.min(max, Math.max(1, (parseInt(qty.value, 10) || 1) + delta)));
    };
    pick("less").addEventListener("click", () => stepQty(-1));
    pick("more").addEventListener("click", () => stepQty(1));
    pick("add").addEventListener("click", () => {
        if (!pickState.variant) { return; }
        addToCart(pickState.product, pickState.variant, Math.max(1, parseInt(pick("qty").value, 10) || 1));
        picker.close();
    });

    // ---------------------------------------------------------------- Cart
    const linesBox = $("[data-gp-pos-lines]");

    function addToCart(product, variant, quantity) {
        const line = state.lines.get(variant.id);
        if (line) {
            line.quantity += quantity;
        } else {
            state.lines.set(variant.id, {
                variantId: variant.id, sku: variant.sku, name: product.name, color: variant.colorName, colorHex: variant.colorHex, size: variant.sizeName,
                price: variant.price, available: variant.available, quantity, discount: 0, imageId: product.imageId ?? null, showDiscount: false,
            });
        }
        state.justAdded = variant.id;
        const total = state.lines.get(variant.id).quantity;
        if (total > variant.available) { gp.toast("info", `Only ${variant.available} of ${variant.sku} in stock here.`); }
        changed();
    }

    function removeLine(line, row) {
        const finish = () => { state.lines.delete(line.variantId); changed(); };
        if (row && !reduceMotion) {
            row.classList.add("is-leaving");
            row.addEventListener("animationend", finish, { once: true });
        } else {
            finish();
        }
    }

    // Touch screens: swipe a line to the left to remove it.
    function swipeToRemove(row, line) {
        let startX = null;
        let dx = 0;
        row.addEventListener("pointerdown", (event) => {
            if (event.pointerType !== "touch" || event.target.closest("button, input")) { return; }
            startX = event.clientX;
            dx = 0;
        });
        row.addEventListener("pointermove", (event) => {
            if (startX === null) { return; }
            dx = Math.min(0, event.clientX - startX);
            row.style.setProperty("--swipe", `${dx}px`);
            row.classList.toggle("is-swiping", dx < -8);
        });
        const end = () => {
            if (startX === null) { return; }
            startX = null;
            row.classList.remove("is-swiping");
            if (dx < -90) { removeLine(line, row); } else { row.style.setProperty("--swipe", "0px"); }
        };
        row.addEventListener("pointerup", end);
        row.addEventListener("pointercancel", end);
    }

    function renderLines() {
        const priced = new Map((state.preview?.lines ?? []).map((l) => [l.pricing.variantId, l]));
        if (state.lines.size === 0) {
            const empty = el("div", { class: "gp-pos__empty" });
            empty.append(icon("shopping-cart"), el("p", {}, "Scan a barcode or tap a product to start a sale."));
            linesBox.replaceChildren(empty);
            return;
        }
        linesBox.replaceChildren(...[...state.lines.values()].map((line) => {
            const row = el("div", { class: `gp-pos__line${state.justAdded === line.variantId ? " is-new" : ""}` });
            row.append(photo({ name: line.name, imageId: line.imageId, colorHex: line.colorHex }, "gp-pos__line-photo"));

            const info = el("div", { class: "gp-pos__line-info" });
            info.append(el("span", { class: "gp-pos__line-name" }, line.name));
            const tags = el("span", { class: "gp-pos__line-tags" });
            const colour = el("span", { class: "gp-pos__tag" });
            const dot = el("span", { class: "gp-pos__dot gp-pos__dot--small", "aria-hidden": "true" });
            if (line.colorHex) { dot.style.setProperty("--swatch", line.colorHex); }
            colour.append(dot, document.createTextNode(line.color));
            tags.append(colour, el("span", { class: "gp-pos__tag gp-pos__tag--size" }, line.size));
            info.append(tags);
            info.append(el("span", { class: "gp-pos__line-unit" }, `${taka(line.price)} each · ${line.sku}`));
            row.append(info);

            const side = el("div", { class: "gp-pos__line-side" });
            const total = priced.get(line.variantId);
            const amount = el("span", { class: "gp-pos__line-total" }, total ? taka(total.pricing.lineTotal) : taka(line.price * line.quantity));
            side.append(amount);

            const stepper = el("div", { class: "gp-stepper gp-stepper--small", role: "group", "aria-label": `Quantity of ${line.sku}` });
            const minus = el("button", { type: "button", "aria-label": `One fewer ${line.sku}` });
            minus.append(icon("minus"));
            const input = el("input", { type: "number", min: "1", step: "1", inputmode: "numeric", value: String(line.quantity), "aria-label": `Quantity of ${line.sku}` });
            const plus = el("button", { type: "button", "aria-label": `One more ${line.sku}` });
            plus.append(icon("plus"));
            minus.addEventListener("click", () => { if (line.quantity <= 1) { removeLine(line, row); return; } line.quantity -= 1; state.justAdded = null; changed(); });
            plus.addEventListener("click", () => { line.quantity += 1; state.justAdded = null; changed(); });
            input.addEventListener("change", () => { const q = parseInt(input.value, 10); if (q > 0) { line.quantity = q; state.justAdded = null; changed(); } else { removeLine(line, row); } });
            stepper.append(minus, input, plus);
            side.append(stepper);

            const tools = el("div", { class: "gp-pos__line-tools" });
            const discountButton = el("button", { type: "button", class: `gp-pos__line-tool${line.discount ? " is-on" : ""}`, "aria-expanded": line.showDiscount ? "true" : "false", "aria-label": `Discount on ${line.sku}`, title: "Item discount" });
            discountButton.append(icon("tag"));
            if (line.discount) { discountButton.append(el("span", {}, `−${taka(line.discount)}`)); }
            discountButton.addEventListener("click", () => { line.showDiscount = !line.showDiscount; state.justAdded = null; renderLines(); if (line.showDiscount) { $(`[data-discount-for="${line.variantId}"]`, linesBox)?.focus(); } });
            const remove = el("button", { type: "button", class: "gp-pos__line-tool gp-pos__line-tool--remove", "aria-label": `Remove ${line.sku}`, title: "Remove" });
            remove.append(icon("trash-2"));
            remove.addEventListener("click", () => removeLine(line, row));
            tools.append(discountButton, remove);
            side.append(tools);
            row.append(side);

            if (line.showDiscount) {
                const box = el("label", { class: "gp-pos__line-discount" });
                box.append(el("span", {}, "Item discount ৳"));
                const field = el("input", { class: "gp-input", type: "number", min: "0", step: "0.01", inputmode: "decimal", placeholder: "0", value: line.discount ? String(line.discount) : "", "data-discount-for": String(line.variantId) });
                field.addEventListener("change", () => { line.discount = Math.max(0, Number(field.value) || 0); state.justAdded = null; changed(); });
                field.addEventListener("keydown", (event) => { if (event.key === "Enter") { event.preventDefault(); field.blur(); line.showDiscount = false; } });
                box.append(field);
                row.append(box);
            }
            if (total && line.quantity > total.available) {
                row.append(el("p", { class: "gp-pos__line-warning" }, `Only ${total.available} in stock here.`));
            }
            swipeToRemove(row, line);
            return row;
        }));
        if (state.justAdded) {
            // Only the cart list scrolls (wide screens); on phones the page must stay on the products.
            const added = $(".gp-pos__line.is-new", linesBox);
            if (added && linesBox.scrollHeight > linesBox.clientHeight) {
                linesBox.scrollTo({ top: added.offsetTop, behavior: reduceMotion ? "auto" : "smooth" });
            }
            state.justAdded = null;
        }
    }

    function cartBody() {
        const invoiceValue = Number($("[data-gp-pos-inv-discount]").value) || 0;
        return {
            key: state.key,
            lines: [...state.lines.values()].map((l) => ({ variantId: l.variantId, quantity: l.quantity, discount: l.discount ? { kind: "amount", value: l.discount } : null })),
            invoiceDiscount: invoiceValue ? { kind: state.invoiceKind, value: invoiceValue } : null,
            customerId: state.customer?.id ?? null,
            tenders: tenders(),
            overrideLogin: $("[data-gp-pos-mgr]").value || null,
            overridePassword: $("[data-gp-pos-mgr-pass]").value || null,
        };
    }

    const error = $("[data-gp-pos-error]");
    const showError = (message) => { error.textContent = message; error.hidden = !message; };

    const refreshPreview = debounce(async () => {
        if (state.lines.size === 0) { state.preview = null; renderLines(); renderTotals(); return; }
        const result = await call(root.dataset.previewUrl, cartBody());
        if (result.ok) {
            state.preview = result.data;
            showError("");
        } else {
            state.preview = null;
            showError(result.data?.message ?? "The total couldn't be worked out. Check the cart.");
        }
        renderLines();
        renderTotals();
    }, 180);

    function changed() {
        renderLines();
        renderTotals();
        refreshPreview();
    }

    // ---------------------------------------------------------------- Totals
    const grandBox = $('[data-total="grand"]');

    function countTo(target) {
        const from = state.shownGrand;
        state.shownGrand = target;
        const write = (value) => {
            ["grand", "charge", "jump"].forEach((name) => { const node = $(`[data-total="${name}"]`); if (node) { node.textContent = taka(value); } });
        };
        if (reduceMotion || from === target) { write(target); return; }
        grandBox.classList.remove("is-pulsing");
        void grandBox.offsetWidth; // restart the pulse
        grandBox.classList.add("is-pulsing");
        const started = performance.now();
        const step = (now) => {
            const t = Math.min(1, (now - started) / 320);
            const eased = 1 - Math.pow(1 - t, 3);
            write(from + (target - from) * eased);
            if (t < 1) { requestAnimationFrame(step); } else { write(target); }
        };
        requestAnimationFrame(step);
    }

    function renderTotals() {
        const sale = state.preview?.sale;
        const set = (name, value) => { const node = $(`[data-total="${name}"]`); if (node) { node.textContent = value; } };
        set("subtotal", taka(sale?.subtotal));
        set("discount", taka((sale?.lineDiscountTotal ?? 0) + (sale?.invoiceDiscount ?? 0)));
        set("tax", taka(sale?.taxTotal));
        countTo(Number(sale?.grandTotal) || 0);

        const units = [...state.lines.values()].reduce((sum, l) => sum + l.quantity, 0);
        $("[data-gp-pos-cart-count]").textContent = units ? `${units} item${units === 1 ? "" : "s"}` : "";
        $("[data-gp-pos-jump-count]").textContent = `${units} item${units === 1 ? "" : "s"}`;
        $("[data-gp-pos-cart-jump]").hidden = units === 0;

        const needsManager = !!sale?.requiresDiscountOverride && !maySelfApprove;
        $("[data-gp-pos-override-note]").hidden = !needsManager;
        $("[data-gp-pos-charge]").disabled = state.busy || !sale || state.lines.size === 0;
        if (payDialog.open) { renderPayment(); }
    }

    $("[data-gp-pos-inv-discount]").addEventListener("change", changed);
    $$("[data-gp-pos-inv-kind]").forEach((button) => button.addEventListener("click", () => {
        state.invoiceKind = button.dataset.gpPosInvKind;
        $$("[data-gp-pos-inv-kind]").forEach((b) => b.setAttribute("aria-pressed", b === button ? "true" : "false"));
        changed();
    }));

    // ---------------------------------------------------------------- Customer
    const customerInput = $("[data-gp-pos-customer]");
    const customerResults = $("[data-gp-pos-customer-results]");
    const customerNote = $("[data-gp-pos-customer-note]");
    const customerClear = $("[data-gp-pos-customer-clear]");
    const customerForm = $("[data-gp-pos-customer-form]");

    function chooseCustomer(customer) {
        state.customer = customer;
        customerInput.value = customer ? `${customer.name} · ${customer.code}` : "";
        customerInput.readOnly = !!customer;
        customerInput.classList.toggle("is-chosen", !!customer);
        customerClear.hidden = !customer;
        customerResults.hidden = true;
        customerNote.textContent = !customer ? "Walk-in customers pay in full."
            : Number(customer.creditLimit) > 0 ? `Credit limit ${taka(customer.creditLimit)}: anything unpaid becomes their due.` : "No credit: pays in full.";
        renderTotals();
    }

    customerInput.addEventListener("input", debounce(async () => {
        const term = customerInput.value.trim();
        if (term.length < 2 || state.customer) { customerResults.hidden = true; return; }
        const result = await call(`${root.dataset.customersUrl}?q=${encodeURIComponent(term)}`);
        customerResults.replaceChildren();
        (result.ok ? result.data : []).forEach((customer) => {
            const item = el("li");
            const button = el("button", { type: "button", class: "gp-pos__suggestion" });
            button.append(el("strong", {}, customer.name), el("span", {}, `${customer.phone ?? "No mobile"} · ${customer.code}`));
            button.addEventListener("click", () => chooseCustomer(customer));
            item.append(button);
            customerResults.append(item);
        });
        if (!customerResults.children.length) { customerResults.append(el("li", { class: "gp-pos__suggestion gp-pos__suggestion--none" }, "No customer found.")); }
        customerResults.hidden = false;
    }, 250));
    customerClear.addEventListener("click", () => { chooseCustomer(null); customerInput.focus(); });
    document.addEventListener("click", (event) => { if (!event.target.closest(".gp-pos__customer")) { customerResults.hidden = true; } });

    if (customerForm && root.dataset.customerAddUrl) {
        const name = $("[data-gp-pos-new-name]");
        const phone = $("[data-gp-pos-new-phone]");
        $("[data-gp-pos-customer-new]").addEventListener("click", () => {
            customerForm.hidden = !customerForm.hidden;
            if (!customerForm.hidden) {
                const typed = customerInput.readOnly ? "" : customerInput.value.trim();
                if (/^[+\d][\d\s-]{5,}$/.test(typed)) { phone.value = typed; } else if (typed) { name.value = typed; }
                name.focus();
            }
        });
        $("[data-gp-pos-customer-cancel]").addEventListener("click", () => { customerForm.hidden = true; });
        customerForm.addEventListener("submit", async (event) => {
            event.preventDefault();
            const result = await call(root.dataset.customerAddUrl, { name: name.value, phone: phone.value });
            if (!result.ok) { gp.toast("error", result.data?.message ?? "The customer couldn't be added."); return; }
            customerForm.hidden = true;
            name.value = "";
            phone.value = "";
            chooseCustomer(result.data);
            gp.toast("success", `${result.data.name} added as ${result.data.code}.`);
        });
    }

    // ---------------------------------------------------------------- Payment
    const payDialog = $("[data-gp-pos-pay]");
    const pay = (name) => $(`[data-pay="${name}"]`, payDialog);
    const tenderBox = pay("tenders");
    const tenderTemplate = $("[data-gp-pos-tender-template]");
    const methods = $$("[data-method]", payDialog);
    let activeTender = null;

    const grandTotal = () => Number(state.preview?.sale?.grandTotal) || 0;
    const methodOf = (node) => methods.find((m) => m.dataset.method === node.dataset.methodId);

    function tenders() {
        return $$("[data-tender]", tenderBox)
            .map((node) => ({
                methodId: Number(node.dataset.methodId),
                amount: Number($("[data-tender-amount]", node).value) || 0,
                reference: $("[data-tender-ref]", node).hidden ? null : $("[data-tender-ref]", node).value.trim() || null,
                cash: methodOf(node)?.dataset.cash === "true",
            }))
            .filter((t) => t.amount > 0);
    }

    const paidSoFar = (except) => $$("[data-tender]", tenderBox).filter((n) => n !== except).reduce((sum, n) => sum + (Number($("[data-tender-amount]", n).value) || 0), 0);

    function setMethod(node, method) {
        node.dataset.methodId = method.dataset.method;
        $("[data-tender-name]", node).replaceChildren(icon(method.dataset.icon || "wallet"), document.createTextNode($("span", method).textContent));
        const reference = $("[data-tender-ref]", node);
        reference.hidden = method.dataset.ref !== "true";
        if (!reference.hidden) { reference.setAttribute("aria-label", `${$("span", method).textContent} reference`); }
    }

    function addTender(method, amount) {
        const node = tenderTemplate.content.firstElementChild.cloneNode(true);
        setMethod(node, method);
        const input = $("[data-tender-amount]", node);
        input.value = amount > 0 ? amount.toFixed(2) : "";
        input.setAttribute("aria-label", "Amount");
        input.addEventListener("input", renderPayment);
        input.addEventListener("focus", () => { activeTender = node; renderPayment(); });
        $("[data-tender-remove]", node).addEventListener("click", () => {
            node.remove();
            if (activeTender === node) { activeTender = $$("[data-tender]", tenderBox).at(-1) ?? null; }
            if (!activeTender) { addTender(methods[0], Math.max(0, grandTotal() - paidSoFar())); }
            renderPayment();
        });
        tenderBox.append(node);
        activeTender = node;
        return node;
    }

    function quickAmounts(due) {
        if (due <= 0) { return []; }
        // Exact, then the notes a customer is likely to hand over (৳100, ৳500, ৳1000 steps above the amount).
        const up = (step) => Math.ceil(due / step) * step;
        const above = (step) => (up(step) === due ? due + step : up(step));
        return [...new Set([due, up(100), above(500), above(1000), above(1000) + 1000])].filter((v) => v >= due).sort((a, b) => a - b).slice(0, 5);
    }

    function renderPayment() {
        const grand = grandTotal();
        pay("due").textContent = taka(grand);
        pay("customer").textContent = state.customer
            ? `${state.customer.name} · ${Number(state.customer.creditLimit) > 0 ? `anything unpaid goes on credit (limit ${taka(state.customer.creditLimit)})` : "no credit, pays in full"}`
            : "Walk-in customer · pays in full";
        $$("[data-tender]", tenderBox).forEach((node) => {
            node.classList.toggle("is-active", node === activeTender);
            $("[data-tender-remove]", node).hidden = $$("[data-tender]", tenderBox).length === 1;
        });
        methods.forEach((m) => m.setAttribute("aria-pressed", activeTender && m.dataset.method === activeTender.dataset.methodId ? "true" : "false"));

        const quick = pay("quick");
        const activeIsCash = activeTender && methodOf(activeTender)?.dataset.cash === "true";
        quick.hidden = !activeIsCash;
        if (activeIsCash) {
            const due = Math.max(0, grand - paidSoFar(activeTender));
            quick.replaceChildren(...quickAmounts(due).map((value, index) => {
                const button = el("button", { type: "button", class: "gp-pos-pay__note" }, index === 0 ? `Exact ${taka(value)}` : taka(value));
                button.addEventListener("click", () => { $("[data-tender-amount]", activeTender).value = value.toFixed(2); renderPayment(); pay("confirm").focus(); });
                return button;
            }));
        }

        const paid = tenders().reduce((sum, t) => sum + t.amount, 0);
        pay("paid").textContent = taka(paid);
        const short = Math.round((grand - paid) * 100) / 100;
        pay("change-label").textContent = short > 0 ? (state.customer ? "Goes on credit" : "Still to pay") : "Change";
        pay("change").textContent = taka(Math.abs(short));
        pay("change").classList.toggle("is-short", short > 0 && !state.customer);

        const needsManager = !!state.preview?.sale?.requiresDiscountOverride && !maySelfApprove;
        pay("override").hidden = !needsManager;
        pay("confirm").disabled = state.busy || !state.preview?.sale || state.lines.size === 0 || (short > 0 && !state.customer);
    }

    methods.forEach((method) => method.addEventListener("click", () => {
        if (!activeTender) { addTender(method, Math.max(0, grandTotal() - paidSoFar())); } else { setMethod(activeTender, method); }
        renderPayment();
        const ref = $("[data-tender-ref]", activeTender);
        (ref.hidden ? $("[data-tender-amount]", activeTender) : ref).focus();
    }));
    pay("split").addEventListener("click", () => {
        const remaining = Math.max(0, grandTotal() - paidSoFar());
        const used = new Set($$("[data-tender]", tenderBox).map((n) => n.dataset.methodId));
        const node = addTender(methods.find((m) => !used.has(m.dataset.method)) ?? methods[0], remaining);
        renderPayment();
        $("[data-tender-amount]", node).focus();
    });

    function openPayment() {
        if ($("[data-gp-pos-charge]").disabled) {
            if (state.lines.size === 0) { gp.toast("info", "Add items before charging."); }
            return;
        }
        pay("taking").hidden = false;
        pay("done").hidden = true;
        pay("error").hidden = true;
        tenderBox.replaceChildren();
        addTender(methods[0], grandTotal());
        renderPayment();
        payDialog.showModal();
        $("[data-tender-amount]", activeTender).select();
    }

    async function complete() {
        if (pay("confirm").disabled || !payDialog.open || !pay("done").hidden) { return; }
        state.busy = true;
        renderPayment();
        pay("confirm").classList.add("is-busy");
        const result = await call(root.dataset.checkoutUrl, cartBody());
        state.busy = false;
        pay("confirm").classList.remove("is-busy");
        if (!result.ok) {
            pay("error").textContent = result.data?.message ?? result.data?.detail ?? "The sale couldn't be completed. Nothing was charged; try again.";
            pay("error").hidden = false;
            renderPayment();
            return;
        }
        const sale = result.data;
        $('[data-done="invoice"]', payDialog).textContent = `Invoice ${sale.invoiceNumber}`;
        $('[data-done="total"]', payDialog).textContent = taka(sale.grandTotal);
        $('[data-done="paid"]', payDialog).textContent = taka(sale.paid);
        $('[data-done="due"]', payDialog).textContent = taka(sale.due);
        $('[data-done="change"]', payDialog).textContent = taka(sale.change);
        $('[data-done="change-label"]', payDialog).textContent = Number(sale.change) > 0 ? "Change to give" : "No change to give";
        $('[data-done="print"]', payDialog).href = `${root.dataset.invoicesUrl}/${encodeURIComponent(sale.saleId)}/print?paper=Receipt&auto=true`;
        pay("taking").hidden = true;
        pay("done").hidden = false;
        $("[data-gp-pos-new]", payDialog).focus();
    }

    pay("confirm").addEventListener("click", complete);
    payDialog.addEventListener("keydown", (event) => {
        if (event.key === "Enter" && !pay("taking").hidden && !(event.target instanceof HTMLButtonElement)) { event.preventDefault(); complete(); }
    });
    payDialog.addEventListener("close", () => { if (!pay("done").hidden) { newSale(); } });
    $("[data-gp-pos-charge]").addEventListener("click", openPayment);

    function newSale() {
        state.lines.clear();
        state.preview = null;
        state.key = newKey();
        chooseCustomer(null);
        $("[data-gp-pos-inv-discount]").value = "";
        $("[data-gp-pos-mgr]").value = "";
        $("[data-gp-pos-mgr-pass]").value = "";
        tenderBox.replaceChildren();
        activeTender = null;
        showError("");
        if (payDialog.open) { pay("done").hidden = true; payDialog.close(); }
        changed();
        runSearch();
        scan.focus();
    }
    $("[data-gp-pos-new]").addEventListener("click", newSale);
    $("[data-gp-pos-clear]").addEventListener("click", async () => {
        if (state.lines.size === 0) { return; }
        if (await gp.confirm("Clear this sale? The items in the cart are removed.", "Clear sale")) { newSale(); }
    });

    // ---------------------------------------------------------------- Held sales (POS-08)
    const heldDialog = $("[data-gp-pos-held]");
    const heldList = $("[data-gp-pos-held-list]");
    const heldCount = $("[data-gp-pos-held-count]");
    const holdDialog = $("[data-gp-pos-hold-dialog]");
    const holdLabel = $("[data-gp-pos-hold-label]");

    async function loadHeld() {
        const result = await call(root.dataset.heldUrl);
        const rows = result.ok ? result.data : [];
        heldCount.textContent = String(rows.length);
        heldCount.classList.toggle("is-zero", rows.length === 0);
        if (rows.length === 0) {
            heldList.replaceChildren(el("li", { class: "gp-pos-held__empty" }, "No sales on hold."));
            return;
        }
        heldList.replaceChildren(...rows.map((row) => {
            const item = el("li", { class: "gp-pos-held__item" });
            const text = el("div");
            text.append(el("strong", {}, row.label || row.customerName || "Sale on hold"));
            const time = new Date(row.heldAtLocal);
            text.append(el("span", {}, `${row.items} item${row.items === 1 ? "" : "s"}${row.label && row.customerName ? ` · ${row.customerName}` : ""} · held at ${time.toLocaleTimeString([], { hour: "numeric", minute: "2-digit" })}`));
            const actions = el("div", { class: "gp-pos-held__actions" });
            const resume = el("button", { type: "button", class: "gp-button gp-button--primary" }, "Resume");
            const discard = el("button", { type: "button", class: "gp-button gp-button--ghost" }, "Discard");
            resume.addEventListener("click", () => resumeHeld(row.id));
            discard.addEventListener("click", async () => {
                if (!(await gp.confirm("Discard this held sale? Its items are not kept anywhere else.", "Discard"))) { return; }
                const done = await call(`${root.dataset.heldUrl}/${encodeURIComponent(row.id)}/discard`, {});
                if (done.ok || done.status === 204 || done.status === 404) { loadHeld(); }
            });
            actions.append(resume, discard);
            item.append(text, actions);
            return item;
        }));
    }

    async function resumeHeld(id) {
        if (state.lines.size > 0) {
            gp.toast("info", "Hold or clear the current sale before resuming another.");
            return;
        }
        const result = await call(`${root.dataset.heldUrl}/${encodeURIComponent(id)}/resume`, {});
        if (!result.ok) {
            gp.toast("error", result.status === 404 ? "That sale is no longer on hold." : (result.data?.detail ?? "The sale couldn't be resumed."));
            loadHeld();
            return;
        }
        const cart = result.data;
        state.lines.clear();
        cart.lines.forEach((l) => state.lines.set(l.variantId, {
            variantId: l.variantId, sku: l.sku, name: l.productName, color: l.colorName, colorHex: l.colorHex ?? null, size: l.sizeName,
            price: l.price, available: l.available, quantity: l.quantity, discount: Number(l.lineDiscount) || 0, imageId: l.imageId ?? null, showDiscount: false,
        }));
        $("[data-gp-pos-inv-discount]").value = cart.invoiceDiscount ? String(cart.invoiceDiscount.value) : "";
        state.invoiceKind = cart.invoiceDiscount && cart.invoiceDiscount.kind === 1 ? "percent" : "amount";
        $$("[data-gp-pos-inv-kind]").forEach((b) => b.setAttribute("aria-pressed", b.dataset.gpPosInvKind === state.invoiceKind ? "true" : "false"));
        chooseCustomer(cart.customer ? { id: cart.customer.id, code: cart.customer.code, name: cart.customer.name, phone: cart.customer.phone, creditLimit: cart.customer.creditLimit } : null);
        (cart.notices || []).forEach((notice) => gp.toast("info", notice));
        heldDialog.close();
        state.key = newKey();
        changed();
        loadHeld();
    }

    $("[data-gp-pos-held-open]").addEventListener("click", () => { loadHeld(); heldDialog.showModal(); });
    $("[data-gp-pos-hold]").addEventListener("click", () => {
        if (state.lines.size === 0) { gp.toast("info", "Add items before holding a sale."); return; }
        holdDialog.showModal();
        holdLabel.focus();
    });
    $("[data-gp-pos-hold-cancel]").addEventListener("click", () => { holdDialog.close(); holdLabel.value = ""; });
    $("[data-gp-pos-hold-form]").addEventListener("submit", async (event) => {
        event.preventDefault();
        const body = cartBody();
        body.label = holdLabel.value.trim() || null;
        const result = await call(root.dataset.holdUrl, body);
        if (!result.ok) { gp.toast("error", result.data?.message ?? "The sale couldn't be held."); return; }
        holdDialog.close();
        holdLabel.value = "";
        gp.toast("success", "Sale on hold.");
        newSale();
        loadHeld();
    });

    // Closing a dialog by clicking its backdrop.
    $$("dialog", root).forEach((dialog) => dialog.addEventListener("click", (event) => { if (event.target === dialog) { dialog.close(); } }));

    // ---------------------------------------------------------------- Keyboard
    document.addEventListener("keydown", (event) => {
        const typing = event.target instanceof HTMLInputElement || event.target instanceof HTMLSelectElement || event.target instanceof HTMLTextAreaElement;
        const anyDialog = $$("dialog[open]").length > 0;
        if (event.key === "F2") { event.preventDefault(); if (!anyDialog) { scan.focus(); scan.select(); } }
        else if (event.key === "F9") { event.preventDefault(); if (payDialog.open) { complete(); } else if (!anyDialog) { openPayment(); } }
        else if (event.key === "/" && !typing && !anyDialog) { event.preventDefault(); search.focus(); }
        else if (event.key === "Enter" && payDialog.open && !pay("done").hidden) { event.preventDefault(); newSale(); }
    });

    renderTotals();
    moveIndicator();
    runSearch();
    loadHeld();
})();
