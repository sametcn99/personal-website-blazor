// Run with Node and Playwright against a locally published Release instance.
const { chromium } = require("playwright")
const assert = require("node:assert/strict")
const base = new URL(process.argv[2] || "http://localhost:5000").origin
const guide = "/gist/git-hooks-guide"
const article = "/blog/the-frontend-architecture-i-use-every-day"

async function verify(browser, path) {
  const page = await browser.newPage({ viewport: { width: 1300, height: 800 }, permissions: ["clipboard-read", "clipboard-write"] })
  page.setDefaultTimeout(8000)
  const errors = []
  const requests = []
  let maximum = 0
  let closed = 0
  page.on("websocket", socket => {
    socket.on("framesent", ({payload}) => { maximum = Math.max(maximum, Buffer.byteLength(payload)) })
    socket.on("close", () => closed++)
  })
  page.on("console", message => {
    if (message.type() === "error" && !message.text().includes("Failed to load resource"))
      errors.push(message.text().slice(0, 200))
  })
  page.on("pageerror", error => errors.push(error.message))
  await page.route("**/*", route => {
    const url = new URL(route.request().url())
    if (url.origin !== base || url.pathname.startsWith("/umami/")) return route.abort()
    requests.push(url.pathname)
    return route.continue()
  })
  const search = page.locator("#home-search-input")
  try {
    const connected = page.waitForEvent("websocket")
    await page.goto(base + path, { waitUntil: "domcontentloaded", timeout: 15000 })
    await connected
    await page.waitForFunction(() => document.querySelector(".code-component-container[data-ready]") ||
      (location.pathname === "/" && document.querySelector("#archive-search-dialog") && window.Blazor))
    if (path === "/") {
      const cards = page.locator(".project-card")
      const count = await cards.count()
      await page.waitForFunction(() => window.Blazor?.navigateTo)
      await page.locator('[data-umami-event="home-projects-show-more-click"]').click()
      await page.locator(".project-card").nth(count).waitFor()
      assert(!requests.some(p => /\/(highlight|editor|diagram|worker)\.min\./.test(p)))
      await page.keyboard.press("g")
      await search.waitFor()
    } else {
      if (path === article) {
        await page.waitForFunction(() => {
          const hosts = [...document.querySelectorAll(".mermaid-diagram-host")]
          return hosts.length > 0 && hosts.every(host => host.querySelector("svg"))
        })
      }
      const snippet = page.locator(".code-component-container:has([data-source-toggle]:enabled)").first()
      const code = snippet.locator("pre code")
      await code.waitFor()
      const source = await code.textContent()
      await snippet.locator("[data-source-toggle]").click()
      assert.equal(await code.locator("span").count(), 0)
      await snippet.locator("[data-source-toggle]").click()
      assert.equal(await code.textContent(), source)
      await snippet.locator("[data-source-copy]").click()
      await snippet.locator('[title="Copied"]').waitFor()
      assert.equal(await page.evaluate(() => navigator.clipboard.readText()), source)
      const download = page.waitForEvent("download")
      await snippet.locator("[data-source-download]").click()
      assert.equal(require("node:fs").readFileSync(await (await download).path(), "utf8"), source)
      const editor = snippet.locator("[data-source-editor]")
      await editor.click()
      await page.locator(".monaco-editor").first().waitFor()
      await page.locator('[data-source-editor][aria-pressed="true"]').click()
      assert.equal(await page.evaluate(async () => (await import(new URL(
        document.getElementById("site-assets").dataset.editor, document.baseURI).href)).editor.getModels().length), 0)
      if (path === guide) {
        for (let step = 0; step < 10; step++) {
          console.log("transition", step, page.url())
          await page.locator(".code-component-container[data-ready] [data-source-editor]").first().click()
          await page.locator(".monaco-editor").first().waitFor()
          const next = step % 2 ? guide : article
          const previous = await page.locator(".code-component-container[data-ready]").first().elementHandle()
          await page.evaluate(path => window.Blazor.navigateTo(path), next)
          await page.waitForURL(base + next)
          await page.waitForFunction(previous => !previous.isConnected, previous)
          await page.locator(".code-component-container[data-ready]").first().waitFor()
          await page.waitForFunction(async () => (await import(new URL(
            document.getElementById("site-assets").dataset.editor, document.baseURI).href)).editor.getModels().length === 0)
        }
      }
      await page.locator(".site-search-link").first().click()
      await search.waitFor()
    }
    assert.equal(closed, 0)
    assert(maximum > 0 && maximum < 65536)
    const target = path === guide ? article : guide
    await search.fill(target === guide ? "Git Hooks" : "frontend architecture")
    await page.locator('#archive-search-dialog a[href="' + target + '"]').first().click()
    await page.waitForURL(base + target)
    await page.locator(".code-component-container[data-ready]").first().waitFor()
    await page.goBack()
    await page.waitForURL(base + path)
    if (path === "/") {
      await page.locator('.site-lang-switch [value="tr"]').first().click()
      await page.locator('html[lang="tr"]').waitFor()
      await page.locator('[data-umami-event="home-search-open-click"]').click()
      await search.waitFor()
      await page.keyboard.press("Escape")
      await search.waitFor({ state: "hidden" })

      // Navigate again before the contact layout finishes importing its search modules.
      await page.setViewportSize({ width: 390, height: 844 })
      await page.locator(".site-menu-toggle").click()
      await page.locator('.site-nav-links a[href="/contact"]').click()
      await page.locator(".contact-profiles").click()
      await page.waitForURL(base + "/link")
      await page.locator(".profiles input").fill("vsce")
      await page.waitForFunction(() => document.querySelectorAll(".profiles li").length === 1)
      await page.locator('.profiles li a[href="/link/vscode-extensions"]').waitFor()
      assert.equal(await page.locator("#blazor-error-ui").isVisible(), false)
    }
    assert.deepEqual(errors, [])
    console.log("OK", path, "max client frame", maximum)
  } finally {
    if (errors.length) console.error(errors.slice(0, 3))
    await page.close()
  }
}

;(async () => {
  const browser = await chromium.launch({executablePath: process.env.CHROMIUM_PATH, args: ["--disable-gpu", "--renderer-process-limit=1"]})
  try {
    for (const path of [guide, article, "/"]) await verify(browser, path)
  } finally { await browser.close() }
})().catch(error => { console.error(error); process.exitCode = 1 })
