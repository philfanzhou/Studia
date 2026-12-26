"""Run with Python Playwright and Chromium. All requests use local synthetic fixtures."""
from pathlib import Path
from urllib.parse import urlsplit, parse_qs

from playwright.sync_api import expect, sync_playwright

assets = Path(__file__).resolve().parents[3] / "src/Host/Admin"
student = "f5053794-1a40-407e-8ac6-52162fd18574"
chat = "089ef08e-e6be-404e-bd34-bb8a3b8d015f"
catalog = f"/admin/students/{student}/tutoring/conversations"
time = "2026-12-26T02:00:00Z"
title = "<b>Test</b>"
changes = []


def respond(route):
    request = route.request
    url = urlsplit(request.url)
    path = url.path
    params = parse_qs(url.query)
    if url.netloc != "studia.invalid":
        return route.abort()
    if path == "/admin":
        return route.fulfill(path=assets / "Keys.html", content_type="text/html; charset=utf-8")
    if path == "/admin/keys/app.js":
        return route.fulfill(path=assets / "Keys.js", content_type="text/javascript; charset=utf-8")
    if path == "/admin/keys/session":
        return route.fulfill(json={"token": "fixture", "name": "Admin", "subjects": []})
    if path == "/admin/keys":
        return route.fulfill(json={"items": [], "names": {}, "hasMore": False})
    if path == "/admin/keys/students" and params["q"] == ["Test"]:
        return route.fulfill(json={"items": [{"id": student, "grade": 7, "name": "Test"}]})
    if path == catalog:
        deleted = len(changes) == 2
        row = dict(id=chat, title=title, updatedAt=time)
        if deleted:
            row.update(deletedAt=time, deletedBy="Admin", deleteReason=changes[-1][1])
        visible = params["deleted"] == [str(deleted).lower()]
        more = visible and not deleted and params["page"] == ["1"]
        return route.fulfill(json={"items": [row] if visible and not more else [], "hasMore": more})
    if path in (catalog + "/" + chat, catalog + "/" + chat + "/restore"):
        assert request.headers["x-studia-csrf"] == "fixture"
        assert request.method == ("POST" if path.endswith("/restore") else "DELETE")
        changes.append((request.method, request.post_data_json["reason"]))
        return route.fulfill(status=409 if len(changes) == 1 else 204)
    route.abort()


with sync_playwright() as driver:
    browser = driver.chromium.launch()
    page = browser.new_page(viewport={"width": 390, "height": 844})
    page.route("**/*", respond)
    page.goto("https://studia.invalid/admin")

    def click(label):
        page.get_by_role("button", name=label, exact=True).click(timeout=5000)

    click("答疑会话")
    page.locator("#studentQuery").fill("Test")
    click("搜索")
    page.locator("#matches button").click(timeout=5000)
    click("下一页")
    expect(page.locator("#chats h2")).to_have_text(title)
    click("软删除")
    click("取消")
    assert not changes
    click("软删除")
    page.locator("#reason").fill(" <test> ")
    click("确认软删除")
    expect(page.locator("#changeError")).to_contain_text("正在答疑")
    click("确认软删除")
    expect(page.locator("#chats")).to_contain_text("没有正常会话")
    page.locator("#visibility").select_option("deleted")
    expect(page.locator("#chats")).to_contain_text("删除原因：<test>")
    click("恢复")
    expect(page.locator("#reason")).to_have_value("")
    click("确认恢复")
    expect(page.locator("#chats")).to_contain_text("没有已删除的会话")
    page.locator("#visibility").select_option("active")
    click("下一页")
    expect(page.locator("#chats")).to_contain_text(chat)
    assert changes == [("DELETE", "<test>"), ("DELETE", "<test>"), ("POST", "")]
    assert page.evaluate("document.documentElement.scrollWidth <= innerWidth")
    page.locator("#studentQuery").fill("Another")
    expect(page.locator("#catalog")).to_be_hidden()
    click("访问密钥")
    expect(page.locator("#new")).to_be_enabled()
    browser.close()
    print("Tutoring admin browser checks passed.")
