// Point-of-sale screen (POS-03). The cart sent to the server holds variants, quantities, requested discounts, the
// customer and the tenders — never prices or totals. Every amount shown comes from the server's preview, and the
// sale itself is priced again at checkout. Data from the server is only ever written with textContent.
(() => {
    "use strict";
    const root = document.querySelector("[data-gp-pos]");
    if (!root) { return; }

    const $ = (selector, scope = root) => scope.querySelector(selector);
    const money = new Intl.NumberFormat("en-US", { minimumFractionDigits: 2, maximumFractionDigits: 2 });
    const taka = (value) => `৳${money.format(Number(value) || 0)}`;
    const el = (tag, attrs = {}, text) => {
        const node = document.createElement(tag);
        Object.entries(attrs).forEach(([key, value]) => {
            if (value === false || value === null || value === undefined) { return; }
            if (key === "class") { node.className = value; } else { node.setAttribute(key, value === true ? "" : value); }
        });
        if (text !== undefined) { node.textContent = text; }
        return node;
    };
    const debounce = (fn, wait) => {
        let timer;
        return (...args) => { clearTimeout(timer); timer = setTimeout(() => fn(...args), wait); };
    };
    const newKey = () => (crypto.randomUUID ? crypto.randomUUID() : `${Date.now()}-${Math.random()}`.replace(/[^0-9a-f]/gi, "").padEnd(32, "0")
        .replace(/^(.{8})(.{4})(.{4})(.{4})(.{12}).*$/, "$1-$2-$3-$4-$5"));

    const maySelfApprove = root.dataset.mayDiscount === "true";
    const state = { lines: new Map(), customer: null, key: newKey(), preview: null, busy: false };

    async function call(url, body) {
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
    }

    // ---- Finding items ----
    const results = $("[data-gp-pos-results]");
    const search = $("[data-gp-pos-q]");
    const category = $("[data-gp-pos-category]");

    function renderProducts(products) {
        results.replaceChildren();
        if (products.length === 0) {
            results.append(el("p", { class: "gp-muted" }, "No items match. Try another name, SKU or barcode."));
            return;
        }
        const grid = el("div", { class: "gp-pos__grid" });
        products.forEach((product) => {
            const card = el("article", { class: "gp-pos__product" });
            const head = el("div", { class: "gp-pos__product-head" });
            if (product.imageId) {
                head.append(el("img", {
                    class: "gp-pos__product-image", alt: "", loading: "lazy",
                    src: `${root.dataset.imageUrl}/${encodeURIComponent(product.imageId)}`,
                }));
            }
            const title = el("div");
            title.append(el("h3", { class: "gp-pos__product-name" }, product.name));
            title.append(el("p", { class: "gp-muted gp-pos__product-meta" }, `${product.styleCode} · ${product.categoryName}`));
            head.append(title);
            card.append(head);
            const chips = el("div", { class: "gp-pos__chips" });
            product.variants.forEach((variant) => {
                const out = variant.available <= 0;
                const chip = el("button", {
                    type: "button", class: "gp-pos__chip", disabled: out,
                    "aria-label": `${product.name}, ${variant.colorName} ${variant.sizeName}, ${taka(variant.price)}, ${out ? "out of stock" : `${variant.available} in stock`}`,
                });
                chip.append(el("span", { class: "gp-pos__chip-size" }, variant.sizeName));
                chip.append(el("span", { class: "gp-pos__chip-color" }, variant.colorName));
                chip.append(el("span", { class: "gp-pos__chip-stock" }, out ? "Out" : `${variant.available} left`));
                chip.addEventListener("click", () => addToCart(product, variant));
                chips.append(chip);
            });
            card.append(chips);
            const prices = [...new Set(product.variants.map((v) => v.price))];
            card.append(el("p", { class: "gp-pos__product-price" }, prices.length === 1 ? taka(prices[0]) : `${taka(Math.min(...prices))} – ${taka(Math.max(...prices))}`));
            grid.append(card);
        });
        results.append(grid);
    }

    const runSearch = debounce(async () => {
        const params = new URLSearchParams();
        if (search.value.trim()) { params.set("q", search.value.trim()); }
        if (category.value) { params.set("categoryId", category.value); }
        const result = await call(`${root.dataset.productsUrl}?${params}`);
        if (result.ok) { renderProducts(result.data); } else { results.replaceChildren(el("p", { class: "gp-muted" }, result.data?.detail ?? "Items couldn't be loaded.")); }
    }, 250);

    search.addEventListener("input", runSearch);
    category.addEventListener("change", runSearch);
    search.addEventListener("keydown", async (event) => {
        if (event.key !== "Enter") { return; }
        event.preventDefault();
        const code = search.value.trim();
        if (!code) { return; }
        // A scanner types the barcode and presses Enter: an exact barcode or SKU adds one unit straight away.
        const hit = await call(`${root.dataset.scanUrl}?code=${encodeURIComponent(code)}`);
        if (hit.ok) {
            addToCart(hit.data.product, hit.data.variant);
            search.value = "";
            runSearch();
        } else {
            gp.toast("info", `No item has the barcode or SKU “${code}”. Showing matches instead.`);
            runSearch();
        }
    });

    // ---- The cart ----
    const linesBox = $("[data-gp-pos-lines]");

    function addToCart(product, variant) {
        const line = state.lines.get(variant.id);
        if (line) {
            line.quantity += 1;
        } else {
            state.lines.set(variant.id, {
                variantId: variant.id, sku: variant.sku, name: product.name, color: variant.colorName, size: variant.sizeName,
                price: variant.price, available: variant.available, quantity: 1, discount: 0,
            });
        }
        if ((state.lines.get(variant.id).quantity) > variant.available) {
            gp.toast("info", `Only ${variant.available} of ${variant.sku} in stock here.`);
        }
        changed();
    }

    function renderLines() {
        linesBox.replaceChildren();
        if (state.lines.size === 0) {
            linesBox.append(el("p", { class: "gp-muted gp-pos__empty" }, "Scan or pick items to start a sale."));
            return;
        }
        const priced = new Map((state.preview?.lines ?? []).map((l) => [l.pricing.variantId, l]));
        state.lines.forEach((line) => {
            const row = el("div", { class: "gp-pos__line" });
            const info = el("div", { class: "gp-pos__line-info" });
            info.append(el("span", { class: "gp-pos__line-name" }, line.name));
            info.append(el("span", { class: "gp-muted gp-pos__line-meta" }, `${line.color} · ${line.size} · ${line.sku} · ${taka(line.price)}`));
            row.append(info);

            const qty = el("div", { class: "gp-pos__qty" });
            const minus = el("button", { type: "button", class: "gp-icon-button", "aria-label": `One fewer ${line.sku}` }, "−");
            const input = el("input", { class: "gp-input gp-pos__qty-input", type: "number", min: "1", step: "1", inputmode: "numeric", value: String(line.quantity), "aria-label": `Quantity of ${line.sku}` });
            const plus = el("button", { type: "button", class: "gp-icon-button", "aria-label": `One more ${line.sku}` }, "+");
            minus.addEventListener("click", () => { line.quantity -= 1; if (line.quantity <= 0) { state.lines.delete(line.variantId); } changed(); });
            plus.addEventListener("click", () => { line.quantity += 1; changed(); });
            input.addEventListener("change", () => { const q = parseInt(input.value, 10); if (q > 0) { line.quantity = q; } else { state.lines.delete(line.variantId); } changed(); });
            qty.append(minus, input, plus);
            row.append(qty);

            const discount = el("input", { class: "gp-input gp-pos__line-discount", type: "number", min: "0", step: "0.01", inputmode: "decimal", placeholder: "Disc ৳", value: line.discount ? String(line.discount) : "", "aria-label": `Discount in taka on ${line.sku}` });
            discount.addEventListener("change", () => { line.discount = Math.max(0, Number(discount.value) || 0); changed(); });
            row.append(discount);

            const total = priced.get(line.variantId);
            row.append(el("span", { class: "gp-pos__line-total" }, total ? taka(total.pricing.lineTotal) : taka(line.price * line.quantity)));
            const remove = el("button", { type: "button", class: "gp-icon-button gp-pos__line-remove", "aria-label": `Remove ${line.sku}` }, "×");
            remove.addEventListener("click", () => { state.lines.delete(line.variantId); changed(); });
            row.append(remove);
            if (total && line.quantity > total.available) {
                row.append(el("p", { class: "gp-pos__line-warning" }, `Only ${total.available} in stock here.`));
            }
            linesBox.append(row);
        });
    }

    function cartBody() {
        const invoiceValue = Number($("[data-gp-pos-inv-discount]").value) || 0;
        return {
            key: state.key,
            lines: [...state.lines.values()].map((l) => ({ variantId: l.variantId, quantity: l.quantity, discount: l.discount ? { kind: "amount", value: l.discount } : null })),
            invoiceDiscount: invoiceValue ? { kind: $("[data-gp-pos-inv-kind]").value, value: invoiceValue } : null,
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
    }, 200);

    function changed() {
        renderLines();
        renderTotals();
        refreshPreview();
    }

    // ---- Totals and payment ----
    const tenderBox = $("[data-gp-pos-tenders]");
    const tenderTemplate = $("[data-gp-pos-tender-template]");

    function addTender(amountHint) {
        const node = tenderTemplate.content.firstElementChild.cloneNode(true);
        const method = node.querySelector("[data-tender-method]");
        const reference = node.querySelector("[data-tender-ref]");
        const amount = node.querySelector("[data-tender-amount]");
        const index = tenderBox.children.length + 1;
        method.setAttribute("aria-label", `Payment ${index} method`);
        amount.setAttribute("aria-label", `Payment ${index} amount`);
        reference.setAttribute("aria-label", `Payment ${index} reference`);
        const sync = () => { reference.hidden = method.selectedOptions[0]?.dataset.ref !== "true"; renderTotals(); };
        method.addEventListener("change", sync);
        amount.addEventListener("input", renderTotals);
        node.querySelector("[data-tender-remove]").addEventListener("click", () => { node.remove(); renderTotals(); });
        if (amountHint) { amount.value = amountHint; }
        tenderBox.append(node);
        sync();
        return node;
    }

    function tenders() {
        return [...tenderBox.querySelectorAll("[data-tender]")]
            .map((node) => ({
                methodId: Number(node.querySelector("[data-tender-method]").value),
                amount: Number(node.querySelector("[data-tender-amount]").value) || 0,
                reference: node.querySelector("[data-tender-ref]").hidden ? null : node.querySelector("[data-tender-ref]").value.trim() || null,
                cash: node.querySelector("[data-tender-method]").selectedOptions[0]?.dataset.cash === "true",
            }))
            .filter((t) => t.amount > 0);
    }

    function renderTotals() {
        const sale = state.preview?.sale;
        const set = (name, value) => { const node = root.querySelector(`[data-total="${name}"]`); if (node) { node.textContent = value; } };
        set("subtotal", taka(sale?.subtotal));
        set("discount", taka((sale?.lineDiscountTotal ?? 0) + (sale?.invoiceDiscount ?? 0)));
        set("tax", taka(sale?.taxTotal));
        set("grand", taka(sale?.grandTotal));
        const grand = Number(sale?.grandTotal) || 0;
        const paid = tenders().reduce((sum, t) => sum + t.amount, 0);
        set("paid", taka(paid));
        const short = grand - paid;
        $("[data-change-label]").textContent = short > 0 ? (state.customer ? "Due (on credit)" : "Still to pay") : "Change";
        set("change", taka(Math.abs(short)));

        const needsManager = !!sale?.requiresDiscountOverride && !maySelfApprove;
        $("[data-gp-pos-override-note]").hidden = !needsManager;
        $("[data-gp-pos-override]").hidden = !needsManager;
        $("[data-gp-pos-complete]").disabled = state.busy || !sale || state.lines.size === 0 || (short > 0 && !state.customer);
    }

    $("[data-gp-pos-add-tender]").addEventListener("click", () => {
        const grand = Number(state.preview?.sale?.grandTotal) || 0;
        const remaining = grand - tenders().reduce((sum, t) => sum + t.amount, 0);
        addTender(remaining > 0 ? remaining.toFixed(2) : "").querySelector("[data-tender-amount]").focus();
    });
    $("[data-gp-pos-inv-discount]").addEventListener("change", changed);
    $("[data-gp-pos-inv-kind]").addEventListener("change", changed);

    // ---- Customer ----
    const customerInput = $("[data-gp-pos-customer]");
    const customerResults = $("[data-gp-pos-customer-results]");
    const customerNote = $("[data-gp-pos-customer-note]");
    const customerClear = $("[data-gp-pos-customer-clear]");

    function chooseCustomer(customer) {
        state.customer = customer;
        customerInput.value = customer ? `${customer.name} (${customer.code})` : "";
        customerInput.readOnly = !!customer;
        customerClear.hidden = !customer;
        customerResults.hidden = true;
        customerNote.textContent = !customer ? "Walk-in customers pay in full."
            : Number(customer.creditLimit) > 0 ? `Credit limit ${taka(customer.creditLimit)}: anything unpaid becomes their due.` : "No credit: must pay in full.";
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
            button.append(el("span", {}, customer.name), el("span", { class: "gp-muted" }, ` ${customer.phone ?? ""} · ${customer.code}`));
            button.addEventListener("click", () => chooseCustomer(customer));
            item.append(button);
            customerResults.append(item);
        });
        if (!customerResults.children.length) { customerResults.append(el("li", { class: "gp-muted gp-pos__suggestion" }, "No customer found.")); }
        customerResults.hidden = false;
    }, 250));
    customerClear.addEventListener("click", () => chooseCustomer(null));

    // ---- Completing the sale ----
    const done = $("[data-gp-pos-done]");

    async function complete() {
        if ($("[data-gp-pos-complete]").disabled) { return; }
        state.busy = true;
        renderTotals();
        const body = cartBody();
        const result = await call(root.dataset.checkoutUrl, body);
        state.busy = false;
        if (!result.ok) {
            showError(result.data?.message ?? result.data?.detail ?? "The sale couldn't be completed. Nothing was charged; try again.");
            renderTotals();
            return;
        }
        const sale = result.data;
        root.querySelector('[data-done="invoice"]').textContent = `Invoice ${sale.invoiceNumber}`;
        root.querySelector('[data-done="total"]').textContent = taka(sale.grandTotal);
        root.querySelector('[data-done="paid"]').textContent = taka(sale.paid);
        root.querySelector('[data-done="due"]').textContent = taka(sale.due);
        root.querySelector('[data-done="change"]').textContent = taka(sale.change);
        root.querySelector('[data-done="print"]').href = `${root.dataset.invoicesUrl}/${encodeURIComponent(sale.saleId)}/print?paper=Receipt&auto=true`;
        done.hidden = false;
        $("[data-gp-pos-new]").focus();
    }

    function newSale() {
        state.lines.clear();
        state.preview = null;
        state.key = newKey();
        chooseCustomer(null);
        $("[data-gp-pos-inv-discount]").value = "";
        $("[data-gp-pos-mgr]").value = "";
        $("[data-gp-pos-mgr-pass]").value = "";
        tenderBox.replaceChildren();
        addTender();
        showError("");
        done.hidden = true;
        changed();
        runSearch();
        search.focus();
    }

    // ---- Held sales (POS-08): park the cart, resume it later. Nothing is reserved; resuming prices it again. ----
    const holdForm = $("[data-gp-pos-hold-form]");
    const holdLabel = $("[data-gp-pos-hold-label]");
    const heldBox = $("[data-gp-pos-held]");
    const heldList = $("[data-gp-pos-held-list]");
    const heldToggle = $("[data-gp-pos-held-toggle]");
    const heldCount = $("[data-gp-pos-held-count]");

    async function loadHeld() {
        const result = await call(root.dataset.heldUrl);
        const rows = result.ok ? result.data : [];
        heldCount.textContent = String(rows.length);
        heldList.replaceChildren();
        if (rows.length === 0) {
            heldList.append(el("li", { class: "gp-muted" }, "No sales on hold."));
        }
        rows.forEach((row) => {
            const item = el("li", { class: "gp-pos__held-item" });
            const text = el("div");
            text.append(el("strong", {}, row.label || row.customerName || "Sale on hold"));
            const time = new Date(row.heldAtLocal);
            text.append(el("div", { class: "gp-muted" }, `${row.items} item${row.items === 1 ? "" : "s"}${row.label && row.customerName ? ` · ${row.customerName}` : ""} · held at ${time.toLocaleTimeString([], { hour: "numeric", minute: "2-digit" })}`));
            const actions = el("div", { class: "gp-pos__held-actions" });
            const resume = el("button", { type: "button", class: "gp-button gp-button--secondary" }, "Resume");
            const discard = el("button", { type: "button", class: "gp-button gp-button--ghost" }, "Discard");
            resume.addEventListener("click", () => resumeHeld(row.id));
            discard.addEventListener("click", async () => {
                const done = await call(`${root.dataset.heldUrl}/${encodeURIComponent(row.id)}/discard`, {});
                if (done.ok || done.status === 204 || done.status === 404) { loadHeld(); }
            });
            actions.append(resume, discard);
            item.append(text, actions);
            heldList.append(item);
        });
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
            variantId: l.variantId, sku: l.sku, name: l.productName, color: l.colorName, size: l.sizeName,
            price: l.price, available: l.available, quantity: l.quantity, discount: Number(l.lineDiscount) || 0,
        }));
        $("[data-gp-pos-inv-discount]").value = cart.invoiceDiscount ? String(cart.invoiceDiscount.value) : "";
        $("[data-gp-pos-inv-kind]").value = cart.invoiceDiscount && cart.invoiceDiscount.kind === 1 ? "percent" : "amount";
        chooseCustomer(cart.customer ? { id: cart.customer.id, code: cart.customer.code, name: cart.customer.name, phone: cart.customer.phone, creditLimit: cart.customer.creditLimit } : null);
        (cart.notices || []).forEach((notice) => gp.toast("info", notice));
        heldBox.hidden = true;
        heldToggle.setAttribute("aria-expanded", "false");
        state.key = newKey();
        changed();
        loadHeld();
    }

    $("[data-gp-pos-hold]").addEventListener("click", () => {
        if (state.lines.size === 0) { gp.toast("info", "Add items before holding a sale."); return; }
        holdForm.hidden = false;
        holdLabel.focus();
    });
    $("[data-gp-pos-hold-cancel]").addEventListener("click", () => { holdForm.hidden = true; holdLabel.value = ""; });
    $("[data-gp-pos-hold-confirm]").addEventListener("click", async () => {
        const body = cartBody();
        body.label = holdLabel.value.trim() || null;
        const result = await call(root.dataset.holdUrl, body);
        if (!result.ok) { showError(result.data?.message ?? "The sale couldn't be held."); return; }
        holdForm.hidden = true;
        holdLabel.value = "";
        gp.toast("success", "Sale on hold.");
        newSale();
        loadHeld();
    });
    heldToggle.addEventListener("click", () => {
        const open = heldBox.hidden;
        heldBox.hidden = !open;
        heldToggle.setAttribute("aria-expanded", open ? "true" : "false");
        if (open) { loadHeld(); }
    });

    $("[data-gp-pos-complete]").addEventListener("click", complete);
    $("[data-gp-pos-new]").addEventListener("click", newSale);
    $("[data-gp-pos-clear]").addEventListener("click", newSale);

    document.addEventListener("keydown", (event) => {
        const typing = event.target instanceof HTMLInputElement || event.target instanceof HTMLSelectElement;
        if (event.key === "F9") { event.preventDefault(); complete(); }
        else if (event.key === "/" && !typing) { event.preventDefault(); search.focus(); }
        else if (event.key === "Enter" && !done.hidden) { event.preventDefault(); newSale(); }
    });

    addTender();
    renderTotals();
    runSearch();
    loadHeld();
})();
