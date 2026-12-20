// Dashboard charts (DSH-02). Each <canvas data-gp-chart="…json…"> describes one chart:
// { "type": "bar", "labels": [...], "series": [{ "label": "...", "data": [...], "tone": "blue" | "success" | "navy", "kind": "bar" | "line" }],
//   "money": true }. Colours come from tokens.css so charts follow the design system; no data is invented here.
(function () {
    "use strict";
    if (typeof window.Chart === "undefined") {
        return;
    }

    var styles = getComputedStyle(document.documentElement);
    function token(name, fallback) {
        var value = styles.getPropertyValue(name).trim();
        return value || fallback;
    }

    var tones = {
        blue: token("--gp-blue", "#2563eb"),
        success: token("--gp-success", "#15803d"),
        navy: token("--gp-navy", "#0f1f3d"),
        warning: token("--gp-warning", "#b45309")
    };
    var text = token("--gp-text-muted", "#64748b");
    var grid = token("--gp-border", "#e2e8f0");
    var money = new Intl.NumberFormat("en-IN", { maximumFractionDigits: 0 });

    document.querySelectorAll("canvas[data-gp-chart]").forEach(function (canvas) {
        var spec;
        try {
            spec = JSON.parse(canvas.getAttribute("data-gp-chart"));
        } catch (e) {
            return;
        }

        var format = function (value) {
            return spec.money ? "৳" + money.format(value) : money.format(value);
        };

        new window.Chart(canvas, {
            type: spec.type || "bar",
            data: {
                labels: spec.labels,
                datasets: spec.series.map(function (s) {
                    var colour = tones[s.tone] || tones.blue;
                    return {
                        type: s.kind || spec.type || "bar",
                        label: s.label,
                        data: s.data,
                        backgroundColor: s.kind === "line" ? colour : colour + "cc",
                        borderColor: colour,
                        borderWidth: s.kind === "line" ? 2 : 0,
                        borderRadius: 3,
                        pointRadius: s.kind === "line" ? 2 : 0,
                        tension: 0.25
                    };
                })
            },
            options: {
                responsive: true,
                maintainAspectRatio: false,
                animation: window.matchMedia("(prefers-reduced-motion: reduce)").matches ? false : { duration: 300 },
                interaction: { mode: "index", intersect: false },
                plugins: {
                    legend: { labels: { color: text, boxWidth: 12 } },
                    tooltip: { callbacks: { label: function (ctx) { return ctx.dataset.label + ": " + format(ctx.parsed.y); } } }
                },
                scales: {
                    x: { ticks: { color: text, maxRotation: 0, autoSkip: true }, grid: { display: false } },
                    y: { beginAtZero: true, ticks: { color: text, callback: format }, grid: { color: grid } }
                }
            }
        });
    });
})();
