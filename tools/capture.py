"""Screenshots of the plan pages from the running local preview (see tools/capture.sh).

Logs in as the Development-only debug user (SPEC: Debug user), then captures the table, the table with
the detail panel open, the cost chart, and the chart with a segment's hover tooltip. Output goes to the
directory given as OUT, which must be outside the repository: the pages show local preview data.
"""
import os
import sys
from playwright.sync_api import sync_playwright

base = os.environ.get("BASE_URL", "http://127.0.0.1:8081")
out = os.environ.get("OUT", "/out")
email = os.environ.get("DEBUG_EMAIL", "debug@saksapp.test")
password = os.environ["DEBUG_PW"]
width = int(os.environ.get("WIDTH", "1500"))

with sync_playwright() as p:
    browser = p.chromium.launch()
    page = browser.new_page(viewport={"width": width, "height": 900})
    errors = []
    page.on("console", lambda m: errors.append(f"{page.url}: {m.text}") if m.type == "error" else None)
    page.on("pageerror", lambda e: errors.append(f"{page.url}: {e}"))

    page.goto(f"{base}/Identity/Account/Login")
    page.fill("input[name='Input.Email']", email)
    page.fill("input[name='Input.Password']", password)
    page.click("button[type=submit]")
    page.wait_for_load_state("networkidle")
    if "/Login" in page.url:
        sys.exit("login failed")

    page.goto(f"{base}/Plan")
    page.screenshot(path=f"{out}/plan-table.png", full_page=True)

    page.click("tr[data-plan-id] >> nth=0")  # row click loads the panel without leaving the page
    page.wait_for_selector("#plan-detail:not(.d-none) h2")
    page.screenshot(path=f"{out}/plan-table-detail.png", full_page=True)

    page.goto(f"{base}/Plan/Cost")
    page.screenshot(path=f"{out}/plan-cost.png", full_page=True)

    # Hover the tallest segment: the first in the DOM can be a sliver hidden under its neighbour.
    idx = page.evaluate("""() => {
        const hs = [...document.querySelectorAll('.plan-seg')].map(r => r.getBoundingClientRect().height);
        return hs.length ? hs.indexOf(Math.max(...hs)) : -1;
    }""")
    if idx >= 0:
        page.locator(".plan-seg").nth(idx).hover()
        page.wait_for_selector("#plan-tip:not(.d-none)")
        page.screenshot(path=f"{out}/plan-cost-hover.png", full_page=True)

    page.goto(f"{base}/Classification")
    page.screenshot(path=f"{out}/classification-lists.png", full_page=True)

    page.goto(f"{base}/CaseEvents")
    page.screenshot(path=f"{out}/events-log.png", full_page=True)

    # Edit page of the closed avvik (second avvik row): status, closing date, classification and the pair link
    page.locator("a:has-text('Rediger')").nth(1).click()
    page.wait_for_selector("text=Status")
    page.screenshot(path=f"{out}/event-edit-avvik.png", full_page=True)

    browser.close()

print("captured to", out)
if errors:
    print("browser console errors:")
    for e in errors:
        print(" ", e)
