import { installReconnectTheme } from "./reconnect-theme.js"

installReconnectTheme()

document.addEventListener("enhancednavigation", () => {
  window.scrollTo({ top: 0, behavior: "instant" })
})

document.addEventListener("submit", (event) => {
  const form = event.target
  if (!form.matches("form.site-lang-switch")) return
  form.elements.namedItem("returnUrl").value = location.pathname + location.search + location.hash
  try { sessionStorage.setItem("scroll-restore-y", String(window.scrollY)) } catch {}
})

try {
  const y = sessionStorage.getItem("scroll-restore-y")
  if (y !== null) {
    sessionStorage.removeItem("scroll-restore-y")
    window.scrollTo(0, Number(y) || 0)
  }
} catch {}
