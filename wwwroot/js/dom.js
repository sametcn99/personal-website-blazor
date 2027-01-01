const archiveSearchDialogs = new WeakSet()
const registeredCustomSelects = new Map()
let customSelectListenersAttached = false
let bodyScrollLockCount = 0

export const focusElementById = (elementId) => {
  document.getElementById(elementId)?.focus()
}

export const clickElementById = (elementId) => {
  document.getElementById(elementId)?.click()
}

export const scrollIntoViewById = (elementId) => {
  document.getElementById(elementId)?.scrollIntoView({ block: "nearest" })
}

export const initDiaryHelp = (root) => {
  const trigger = root.querySelector(".desktop-help")
  const tip = root.querySelector('[role="tooltip"]')
  const dialog = root.querySelector("dialog")

  const show = () => {
    if (tip.matches(":popover-open")) return
    tip.showPopover({ source: trigger })
    const rect = trigger.getBoundingClientRect()
    const above = rect.bottom + tip.offsetHeight > innerHeight && rect.top >= tip.offsetHeight
    tip.style.top = Math.max(0, above ? rect.top - tip.offsetHeight : rect.bottom) + "px"
    tip.style.left = Math.max(12, Math.min(rect.left - 16, innerWidth - tip.offsetWidth - 12)) + "px"
  }
  trigger.onpointerenter = show
  trigger.onfocus = show
  trigger.onclick = show
  trigger.onblur = () => tip.hidePopover()
  root.onpointerleave = () => {
    if (!trigger.matches(":focus-visible")) tip.hidePopover()
  }
  root.querySelector(".mobile-help").onclick = () => dialog.showModal()
  dialog.onclick = (event) => {
    if (event.target === dialog) dialog.close()
  }
}

export const openArchiveSearch = () => {
  const dialog = document.getElementById("archive-search-dialog")
  if (!dialog) {
    window.location.href = "/#search"
    return
  }

  if (!dialog.open) {
    dialog.showModal()
    lockBodyScroll()
  }

  if (!archiveSearchDialogs.has(dialog)) {
    archiveSearchDialogs.add(dialog)
    dialog.addEventListener("close", unlockBodyScroll)
    dialog.addEventListener("click", (event) => {
      if (event.target === dialog) dialog.close()
    })
  }

  requestAnimationFrame(() => document.getElementById("home-search-input")?.focus())
}

export const closeArchiveSearch = () => {
  const dialog = document.getElementById("archive-search-dialog")
  if (dialog?.open) dialog.close()
}

const closeCustomSelect = (id, dotNetRef) => {
  const root = document.getElementById(id)
  if (!root?.classList.contains("custom-select-open")) return
  dotNetRef?.invokeMethodAsync("CloseAsync").catch(() => {})
}

const closeCustomSelectsOutside = (target) => {
  const activeSelect = target instanceof Element ? target.closest(".custom-select") : null
  registeredCustomSelects.forEach((dotNetRef, id) => {
    if (activeSelect?.id === id) return
    closeCustomSelect(id, dotNetRef)
  })
}

const handleCustomSelectKeyDown = (event) => {
  if (event.key !== "Escape") return
  registeredCustomSelects.forEach((dotNetRef, id) => {
    closeCustomSelect(id, dotNetRef)
  })
}

export const registerCustomSelect = (selectId, dotNetRef) => {
  registeredCustomSelects.set(selectId, dotNetRef)
  if (customSelectListenersAttached) return

  customSelectListenersAttached = true
  document.addEventListener("pointerdown", (event) => closeCustomSelectsOutside(event.target), true)
  document.addEventListener("focusin", (event) => closeCustomSelectsOutside(event.target), true)
  document.addEventListener("keydown", handleCustomSelectKeyDown)
}

export const unregisterCustomSelect = (selectId) => {
  registeredCustomSelects.delete(selectId)
}

export const closeOtherCustomSelects = (activeId) => {
  registeredCustomSelects.forEach((dotNetRef, id) => {
    if (id === activeId) return
    closeCustomSelect(id, dotNetRef)
  })
}

export const scrollToElementId = (elementId) => {
  const element = document.getElementById(elementId) || document.getElementById(decodeURIComponent(elementId))
  if (!element) return

  const headerHeight = document.querySelector(".site-header")?.getBoundingClientRect().height ?? 0
  const top = element.getBoundingClientRect().top + window.scrollY - headerHeight - 24
  const reduceMotion = window.matchMedia("(prefers-reduced-motion: reduce)").matches
  window.scrollTo({ top: Math.max(0, top), behavior: reduceMotion ? "auto" : "smooth" })
  window.history.pushState(null, "", `${window.location.pathname}${window.location.search}#${encodeURIComponent(elementId)}`)
}

export const lockBodyScroll = () => {
  bodyScrollLockCount += 1
  if (bodyScrollLockCount === 1) {
    document.body.style.overflow = "hidden"
    document.documentElement.style.overflow = "hidden"
  }
}

export const unlockBodyScroll = () => {
  bodyScrollLockCount = Math.max(0, bodyScrollLockCount - 1)
  if (bodyScrollLockCount === 0) {
    document.body.style.overflow = ""
    document.documentElement.style.overflow = ""
  }
}

export const downloadFile = (url, fileName) => {
  const link = document.createElement("a")
  link.href = url
  link.download = fileName
  document.body.appendChild(link)
  link.click()
  link.remove()
}

export const copyToClipboard = async (text) => {
  if (navigator.clipboard?.writeText) {
    await navigator.clipboard.writeText(text)
    return "copied"
  }

  const textarea = document.createElement("textarea")
  textarea.value = text
  textarea.style.position = "fixed"
  textarea.style.opacity = "0"
  document.body.appendChild(textarea)
  textarea.select()
  const copied = document.execCommand("copy")
  textarea.remove()
  return copied ? "copied" : "failed"
}

export const shareCurrentPage = async (title, text) => {
  const url = window.location.href
  if (typeof navigator.share === "function") {
    try {
      await navigator.share({ title, text, url })
      return "shared"
    } catch (error) {
      if (error?.name === "AbortError") return "cancelled"
      return "failed"
    }
  }

  try {
    return await copyToClipboard(url)
  } catch {
    return "failed"
  }
}

export const openListDetails = (dialog) => {
  if (!dialog?.isConnected) return
  dialog.showModal()
  dialog.onclick = event => {
    if (event.target === dialog) dialog.close()
  }
}
