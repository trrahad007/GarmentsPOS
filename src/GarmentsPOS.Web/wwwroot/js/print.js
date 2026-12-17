// Printable documents: the Print button, printing on load when the page asks for it (right after a sale),
// and a receipt page exactly as long as the receipt, so a roll printer doesn't feed blank paper.
(() => {
    "use strict";
    const MM = 96 / 25.4; // CSS pixels per millimetre

    function fitReceipt() {
        const receipt = document.querySelector(".gp-invoice--receipt");
        const sheet = [...document.styleSheets].find(s => s.ownerNode?.hasAttribute("data-gp-page-size"));
        if (!receipt || !sheet) { return; }
        const lengthMm = Math.ceil(receipt.getBoundingClientRect().height / MM) + 2;
        sheet.insertRule(`@page { size: 80mm ${lengthMm}mm; margin: 0; }`, sheet.cssRules.length);
    }

    const print = () => window.print();
    document.querySelectorAll("[data-gp-print]").forEach(button => button.addEventListener("click", print));
    window.addEventListener("load", () => {
        fitReceipt();
        if (document.body.classList.contains("gp-print-page--autoprint")) {
            setTimeout(print, 150);
        }
    }, { once: true });
})();
