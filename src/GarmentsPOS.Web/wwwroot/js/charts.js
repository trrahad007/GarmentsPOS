// Dashboard charts (DSH-02). Each <canvas data-gp-chart="…json…"> describes one chart:
// { "type": "bar", "labels": [...], "series": [{ "label": "...", "data": [...], "tone": "blue" | "ink" | "success" | "navy", "kind": "bar" | "line" }],
//   "money": true }. Colours come from tokens.css so charts follow the design system; no data is invented here.
(function () {
    "use strict";
    if (typeof window.Chart === "undefined") {
        return;
    }

    function token(name, fallback) {
        var value = getComputedStyle(document.documentElement).getPropertyValue(name).trim();
        return value || fallback;
    }

    var money = new Intl.NumberFormat("en-IN", { maximumFractionDigits: 0 });

    // Colours are read again on every draw, so charts follow the light/dark theme (theme.js sends "gp:themechange").
    function draw() {
    // One accent per chart (the lead series); everything else is ink or a status colour that means something.
    var tones = {
        blue: token("--gp-accent", "#3e4a94"),
        ink: token("--gp-text", "#1d1c1a"),
        success: token("--gp-success", "#2f7a5b"),
        navy: token("--gp-navy", "#2e3566"),
        warning: token("--gp-warning", "#b06f14")
    };
    var text = token("--gp-text-muted", "#6b6760");
    var grid = token("--gp-border", "#e6e3de");
    var mono = token("--gp-font-mono", "monospace");
    var tickFont = { family: mono, size: 11 };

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

        var existing = window.Chart.getChart(canvas);
        if (existing) {
            existing.destroy();
        }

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
                        backgroundColor: colour,
                        borderColor: colour,
                        borderWidth: s.kind === "line" ? 1.5 : 0,
                        borderRadius: 4,
                        maxBarThickness: 28,
                        pointRadius: 0,
                        pointHoverRadius: s.kind === "line" ? 4 : 0,
                        tension: 0.35
                    };
                })
            },
            options: {
                responsive: true,
                maintainAspectRatio: false,
                animation: window.matchMedia("(prefers-reduced-motion: reduce)").matches ? false : { duration: 300 },
                interaction: { mode: "index", intersect: false },
                plugins: {
                    legend: { align: "end", labels: { color: text, usePointStyle: true, pointStyle: "rectRounded", boxWidth: 8, boxHeight: 8 } },
                    tooltip: { callbacks: { label: function (ctx) { return ctx.dataset.label + ": " + format(ctx.parsed.y); } } }
                },
                scales: {
                    x: { ticks: { color: text, font: tickFont, maxRotation: 0, autoSkip: true }, grid: { display: false }, border: { color: grid } },
                    y: { beginAtZero: true, ticks: { color: text, font: tickFont, callback: format, maxTicksLimit: 5 }, grid: { color: grid }, border: { display: false } }
                }
            }
        });
    });
    }

    draw();
    document.addEventListener("gp:themechange", draw);
})();
