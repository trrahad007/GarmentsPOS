#!/usr/bin/env python3
"""Responsive sweep (QA-05): opens every sidebar page for each development login at phone, tablet and desktop widths
and reports pages wider than the screen (horizontal overflow) and browser console errors.

Run against a Development instance with the demo data (README, "Signing in"):
    pip install playwright && playwright install chromium
    GARMENTS_DEV_PASSWORD='<the development password>' python3 tools/responsive-sweep.py http://localhost:5000

Logins default to the development users in the README; pass --users admin,manager,... to change them.
Content that scrolls inside its own box (tables in .table-responsive, the catalog tabs) is not counted.
Exit code 1 when anything is found, so it can run in a pipeline.
"""
import argparse
import os
import sys

from playwright.sync_api import sync_playwright

WIDTHS = [375, 768, 1280]
DEFAULT_USERS = ["admin", "manager", "sales1", "inventory", "supplier1"]
MEASURE = """() => {
  const vw = document.documentElement.clientWidth;
  const offenders = [];
  for (const el of document.querySelectorAll('body *')) {
    if (el.closest('.table-responsive, .gp-tabs, .gp-sidebar, [hidden]')) continue;
    const style = getComputedStyle(el);
    if (style.display === 'none' || style.position === 'fixed') continue;
    const r = el.getBoundingClientRect();
    if (r.width > 0 && (r.right > vw + 1 || r.left < -1)) offenders.push(el.tagName.toLowerCase() + '.' + String(el.className).split(' ')[0]);
  }
  return { width: document.documentElement.scrollWidth, viewport: vw, offenders: offenders.slice(0, 4) };
}"""


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("base_url")
    parser.add_argument("--users", default=",".join(DEFAULT_USERS))
    args = parser.parse_args()
    password = os.environ.get("GARMENTS_DEV_PASSWORD")
    if not password:
        print("Set GARMENTS_DEV_PASSWORD to the development password.", file=sys.stderr)
        return 2

    problems = []
    with sync_playwright() as p:
        browser = p.chromium.launch()
        for user in args.users.split(","):
            context = browser.new_context(viewport={"width": 1280, "height": 900})
            page = context.new_page()
            errors = []
            page.on("console", lambda m: errors.append(m.text) if m.type == "error" else None)
            page.goto(args.base_url + "/Account/Login")
            page.fill("#Login", user)
            page.fill("#Password", password)
            page.click("button[type=submit]")
            page.wait_for_load_state("networkidle")
            links = sorted(set(page.eval_on_selector_all(".gp-sidebar a[href^='/']", "els => els.map(e => e.getAttribute('href'))")))
            for width in WIDTHS:
                page.set_viewport_size({"width": width, "height": 900})
                for href in links:
                    page.goto(args.base_url + href)
                    page.wait_for_load_state("networkidle")
                    r = page.evaluate(MEASURE)
                    if r["width"] > r["viewport"] + 1 or r["offenders"]:
                        problems.append(f"{user} {width}px {href}: page {r['width']}px on a {r['viewport']}px screen {r['offenders']}")
            problems.extend(f"{user} console: {e}" for e in sorted(set(errors)))
            print(f"{user}: {len(links)} pages at {WIDTHS}")
            context.close()
        browser.close()

    print("\n".join(problems) if problems else "No overflow and no console errors.")
    return 1 if problems else 0


if __name__ == "__main__":
    sys.exit(main())
