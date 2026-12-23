let mermaidReadyPromise = null
let mermaidInstance = null
const asset = name => new URL(document.getElementById("site-assets").dataset[name], document.baseURI).href
const loadStyle = name => {
  if (document.querySelector(`link[data-style="${name}"]`)) return
  const link = document.createElement("link")
  link.rel = "stylesheet"
  link.dataset.style = name
  link.href = asset(name)
  link.onerror = () => link.remove()
  document.head.appendChild(link)
}
// Both libraries require resolved hex colors instead of CSS var() expressions.
const themeColor = name => getComputedStyle(document.documentElement).getPropertyValue("--color-" + name).trim()
const mermaidThemeConfig = () => ({
  startOnLoad: false,
  securityLevel: "strict",
  theme: "base",
  themeVariables: {
    darkMode: true,
    background: themeColor("background"),
    primaryColor: themeColor("surface-elevated"),
    primaryTextColor: themeColor("text-primary"),
    primaryBorderColor: themeColor("text-primary"),
    secondaryColor: themeColor("surface-soft"),
    secondaryTextColor: themeColor("text-primary"),
    secondaryBorderColor: themeColor("divider-strong"),
    tertiaryColor: themeColor("surface"),
    tertiaryTextColor: themeColor("text-primary"),
    tertiaryBorderColor: themeColor("divider"),
    lineColor: themeColor("text-secondary"),
    textColor: themeColor("text-primary"),
    mainBkg: themeColor("surface-elevated"),
    nodeBorder: themeColor("text-primary"),
    clusterBkg: themeColor("surface"),
    clusterBorder: themeColor("divider-strong"),
    noteBkgColor: themeColor("surface-soft"),
    noteTextColor: themeColor("text-primary"),
    noteBorderColor: themeColor("text-secondary"),
    edgeLabelBackground: themeColor("surface"),
    fontFamily: '"Familjen Grotesk", "Segoe UI", sans-serif',
  },
})

export const ensureMermaidReady = async () => {
  if (mermaidInstance) {
    return mermaidInstance
  }

  if (!mermaidReadyPromise) {
    mermaidReadyPromise = import(asset("diagram"))
      .then((module) => {
        mermaidInstance = module.default
        mermaidInstance.initialize(mermaidThemeConfig())
        return mermaidInstance
      })
      .catch((error) => {
        mermaidReadyPromise = null
        mermaidInstance = null
        throw error
      })
  }

  return mermaidReadyPromise
}

export const renderMermaidDiagram = async (containerId, definition) => {
  const container = document.getElementById(containerId)
  if (!container || !definition) {
    return false
  }

  try {
    const mermaid = await ensureMermaidReady()
    const renderId = `mermaid-svg-${containerId}-${Date.now()}`
    const result = await mermaid.render(renderId, definition)
    container.innerHTML = result.svg
    return true
  } catch (error) {
    console.error("Mermaid render error:", error)
    const fallback = document.createElement("pre")
    fallback.textContent = definition
    container.replaceChildren(fallback)
    throw error
  }
}

// Keep rendered SVG in the browser. Never round-trip markup through the circuit.
export const copyDiagram = (from, to) => {
  const svg = document.getElementById(from)?.querySelector("svg")
  if (svg) document.getElementById(to)?.replaceChildren(svg.cloneNode(true))
}

export const downloadDiagram = (id, filenamePrefix = "mermaid-diagram") => {
  const svgElement = document.getElementById(id)?.querySelector("svg")?.cloneNode(true)
  if (!svgElement) return

  if (!svgElement.getAttribute("xmlns")) {
    svgElement.setAttribute("xmlns", "http://www.w3.org/2000/svg")
  }

  if (!svgElement.getAttribute("xmlns:xlink")) {
    svgElement.setAttribute("xmlns:xlink", "http://www.w3.org/1999/xlink")
  }

  if (!svgElement.getAttribute("viewBox")) {
    const width = svgElement.getAttribute("width") || "800"
    const height = svgElement.getAttribute("height") || "600"
    svgElement.setAttribute("viewBox", `0 0 ${width} ${height}`)
  }

  const svgString = new XMLSerializer().serializeToString(svgElement)
  const blob = new Blob([svgString], { type: "image/svg+xml;charset=utf-8" })
  const url = URL.createObjectURL(blob)
  const timestamp = new Date().toISOString().slice(0, 19).replace(/[:.]/g, "-")
  const link = document.createElement("a")
  link.href = url
  link.download = `${filenamePrefix}-${timestamp}.svg`
  document.body.appendChild(link)
  link.click()
  document.body.removeChild(link)
  URL.revokeObjectURL(url)
}

let tocRailCleanup = null
let inlineTocCleanup = null

function scrollToContentHeading(id) {
  if (!id) return false

  const decodedId = decodeURIComponent(id)
  const heading = document.getElementById(id) || document.getElementById(decodedId)
  if (!heading) return false

  const headerHeight = document.querySelector(".site-header")?.getBoundingClientRect().height ?? 0
  const top = heading.getBoundingClientRect().top + window.scrollY - headerHeight - 24
  const reduceMotion = window.matchMedia("(prefers-reduced-motion: reduce)").matches

  window.scrollTo({
    top: Math.max(0, top),
    behavior: reduceMotion ? "auto" : "smooth",
  })
  window.history.pushState(null, "", `${window.location.pathname}${window.location.search}#${encodeURIComponent(decodedId)}`)
  return true
}

function initInlineToc() {
  const toc = document.querySelector(".toc")
  if (!toc) return

  const onClick = (event) => {
    const link = event.target.closest(".toc-link")
    if (!link || !toc.contains(link)) return

    event.preventDefault()
    event.stopPropagation()

    const id = link.dataset.tocTarget || link.getAttribute("href")?.replace(/^#/, "")
    scrollToContentHeading(id)
  }

  toc.addEventListener("click", onClick)
  inlineTocCleanup = () => toc.removeEventListener("click", onClick)
}

function initTocRail() {
  const rail = document.querySelector(".toc-rail")
  const items = Array.from(rail?.querySelectorAll(".toc-rail-item") ?? [])

  if (!rail || items.length === 0) return

  const headings = items.map((item) => ({ item, heading: document.getElementById(item.dataset.tocTarget) })).filter(({ heading }) => heading)

  let activeItem = null
  const setActive = (item) => {
    if (activeItem === item) return
    activeItem?.classList.remove("is-active")
    activeItem = item
    activeItem?.classList.add("is-active")
  }

  const updateActiveHeading = () => {
    const marker = Math.min(window.innerHeight * 0.33, 260)
    let current = headings[0]?.item ?? null

    for (const { item, heading } of headings) {
      if (heading.getBoundingClientRect().top <= marker) current = item
      else break
    }

    setActive(current)
  }

  let frame = 0
  const onScroll = () => {
    if (frame) return
    frame = requestAnimationFrame(() => {
      frame = 0
      updateActiveHeading()
    })
  }

  const onPointerMove = (event) => {
    for (const item of items) {
      const rect = item.getBoundingClientRect()
      const distance = Math.abs(event.clientY - (rect.top + rect.height / 2))
      const proximity = Math.max(0, 1 - distance / 80)
      item.style.setProperty("--toc-proximity", proximity.toFixed(3))
      item.style.setProperty("--toc-scale", (0.48 + proximity * 0.52).toFixed(3))
    }
  }

  const resetProximity = () => {
    items.forEach((item) => {
      item.style.removeProperty("--toc-proximity")
      item.style.removeProperty("--toc-scale")
    })
  }

  const onClick = (event) => {
    const item = event.target.closest(".toc-rail-item")
    if (!item) return

    event.preventDefault()
    const id = item.dataset.tocTarget
    const heading = document.getElementById(id)
    if (!heading) return

    heading.scrollIntoView({ behavior: "smooth", block: "start" })
    window.history.pushState(null, "", `${window.location.pathname}${window.location.search}#${encodeURIComponent(id)}`)
    setActive(item)
  }

  const preventLinkDrag = (event) => event.preventDefault()

  rail.addEventListener("pointermove", onPointerMove)
  rail.addEventListener("pointerleave", resetProximity)
  rail.addEventListener("dragstart", preventLinkDrag)
  rail.addEventListener("click", onClick)
  window.addEventListener("scroll", onScroll, { passive: true })
  window.addEventListener("resize", updateActiveHeading, { passive: true })
  updateActiveHeading()

  tocRailCleanup = () => {
    if (frame) cancelAnimationFrame(frame)
    rail.removeEventListener("pointermove", onPointerMove)
    rail.removeEventListener("pointerleave", resetProximity)
    rail.removeEventListener("dragstart", preventLinkDrag)
    rail.removeEventListener("click", onClick)
    window.removeEventListener("scroll", onScroll)
    window.removeEventListener("resize", updateActiveHeading)
  }
}

export const initContent = () => {
  initSnippets()
  tocRailCleanup?.()
  tocRailCleanup = null
  inlineTocCleanup?.()
  inlineTocCleanup = null
  initTocRail()
  initInlineToc()
}


const editors = new Map()
let editorImport
async function openEditor(frame, code, lang) {
  const host = frame.querySelector(".monaco-code-container")
  const source = frame.querySelector(".code-component-pre")
  const button = frame.querySelector("[data-source-editor]")
  const toggle = frame.querySelector("[data-source-toggle]")
  if (editors.has(host)) {
    disposeEditor(host)
    source.hidden = false
    host.hidden = true
    button.setAttribute("aria-pressed", "false")
    button.title = "Open interactive editor"
    toggle.disabled = false
    return
  }

  button.disabled = true
  try {
    loadStyle("editorCss")
    globalThis.MonacoEnvironment ??= { getWorker: () => new Worker(asset("worker"), { type: "module" }) }
    editorImport ??= import(asset("editor")).then(monaco => {
      monaco.editor.defineTheme("graphite", {
        base: "vs-dark", inherit: true, rules: [],
        colors: {
          "editor.background": themeColor("surface"),
          "editor.foreground": themeColor("text-primary"),
          "editorLineNumber.foreground": themeColor("text-secondary"),
          "focusBorder": themeColor("navigation"),
        },
      })
      return monaco
    })
    const monaco = await editorImport
    if (!frame.isConnected) return
    const language = monaco.languages.getLanguages().find(l =>
      l.id === lang || l.aliases?.some(a => a.toLowerCase() === lang) || l.extensions?.includes("." + lang))
    host.style.height = Math.min(800, Math.max(100, code.split("\n").length * 19 + 20)) + "px"
    host.hidden = false
    const editor = monaco.editor.create(host, {
      value: code, language: language?.id ?? "plaintext", readOnly: true, theme: "graphite",
      automaticLayout: true, minimap: { enabled: false }, scrollBeyondLastLine: false, fontSize: 14,
    })
    editors.set(host, editor)
    source.hidden = true
    toggle.disabled = true
    button.setAttribute("aria-pressed", "true")
    button.title = "Close interactive editor"
  } catch {
    editorImport = undefined
    host.hidden = true
    source.hidden = false
    button.title = "Retry interactive editor"
  } finally { button.disabled = false }
}

function disposeEditor(host) {
  const editor = editors.get(host)
  const model = editor?.getModel()
  editor?.dispose()
  model?.dispose()
  editors.delete(host)
}

const observer = new MutationObserver(() => {
  for (const host of editors.keys()) if (!host.isConnected) disposeEditor(host)
  if (!document.querySelector(".toc-rail")) {
    tocRailCleanup?.()
    tocRailCleanup = null
  }
})
observer.observe(document.body, { childList: true, subtree: true })

function initSnippets() {
  const frames = document.querySelectorAll(".code-component-container:not([data-ready])")
  if (!frames.length) return
  loadStyle("syntax")
  const highlighter = import(asset("highlight"))
  for (const frame of frames) {
    frame.dataset.ready = "true"
    const lang = frame.dataset.language.toLowerCase()
    const block = frame.querySelector("pre code")
    const code = block.textContent
    const toggle = frame.querySelector("[data-source-toggle]")
    const copy = frame.querySelector("[data-source-copy]")
    const fullscreen = frame.querySelector("[data-source-fullscreen]")
    frame.querySelector("[data-source-editor]").onclick = () => openEditor(frame, code, lang)
    fullscreen.hidden = !document.fullscreenEnabled
    fullscreen.onclick = () => document.fullscreenElement === frame ? document.exitFullscreen() : frame.requestFullscreen()
    frame.onfullscreenchange = () => { fullscreen.title = document.fullscreenElement === frame ? "Exit fullscreen" : "Fullscreen" }
    copy.onclick = async () => {
      try { await navigator.clipboard.writeText(code); copy.title = "Copied" }
      catch { copy.title = "Clipboard unavailable" }
      setTimeout(() => { copy.title = "Copy code" }, 1500)
    }
    frame.querySelector("[data-source-download]").onclick = () => {
      const ext = { typescript:"ts", javascript:"js", python:"py", csharp:"cs", bash:"sh", shell:"sh", markdown:"md" }[lang]
      const link = document.createElement("a")
      link.download = "snippet." + (ext ?? (/^[a-z0-9]{1,8}$/.test(lang) ? lang : "txt"))
      link.href = URL.createObjectURL(new Blob([code], {type:"text/plain;charset=utf-8"}))
      link.click()
      setTimeout(() => URL.revokeObjectURL(link.href), 1000)
    }
    toggle.disabled = true
    highlighter.then(({default: hljs}) => {
      if (!block.isConnected || !lang || !hljs.getLanguage(lang)) return
      const html = hljs.highlight(code, { language: lang, ignoreIllegals: true }).value
      block.innerHTML = html
      toggle.disabled = false
      toggle.onclick = () => {
        const plain = toggle.getAttribute("aria-pressed") !== "true"
        if (plain) block.textContent = code
        else block.innerHTML = html
        toggle.setAttribute("aria-pressed", String(plain))
        toggle.title = plain ? "Show highlighted code" : "Show plain text"
      }
    }).catch(() => { block.textContent = code })
  }
}
