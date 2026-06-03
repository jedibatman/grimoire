// If you want to use Phoenix channels, run `mix help phx.gen.channel`
// to get started and then uncomment the line below.
// import "./user_socket.js"

// You can include dependencies in two ways.
//
// The simplest option is to put them in assets/vendor and
// import them using relative paths:
//
//     import "../vendor/some-package.js"
//
// Alternatively, you can `npm install some-package --prefix assets` and import
// them using a path starting with the package name:
//
//     import "some-package"
//
// If you have dependencies that try to import CSS, esbuild will generate a separate `app.css` file.
// To load it, simply add a second `<link>` to your `root.html.heex` file.

// Include phoenix_html to handle method=PUT/DELETE in forms and buttons.
import "phoenix_html"
// Establish Phoenix Socket and LiveView configuration.
import {Socket} from "phoenix"
import {LiveSocket} from "phoenix_live_view"
import {hooks as colocatedHooks} from "phoenix-colocated/grimoire"
import topbar from "../vendor/topbar"

const csrfToken = document.querySelector("meta[name='csrf-token']").getAttribute("content")

function viewportWidth() {
  return window.innerWidth || document.documentElement.clientWidth || 0
}

function classifyDevice() {
  const width = viewportWidth()

  if (!width) return "unknown"
  if (width < 640) return "mobile"
  if (width < 1024) return "tablet"
  return "desktop"
}

function syncDeviceClass() {
  document.documentElement.dataset.deviceClass = classifyDevice()
}

syncDeviceClass()
window.addEventListener("resize", syncDeviceClass)

const hooks = {
  DeckCanvas: {
    mounted() {
      this.closeContextMenu = () => this.pushEvent("close_card_context_menu", {})
      this.closeContextMenuOnEscape = (event) => {
        if (event.key === "Escape") this.closeContextMenu()
      }

      this.openContextMenu = (event) => {
        const card = event.target.closest("[data-deck-entry-id]")
        if (!card) return

        event.preventDefault()

        const menuWidth = 240
        const menuHeight = 230
        const x = Math.max(12, Math.min(event.clientX, window.innerWidth - menuWidth - 12))
        const y = Math.max(12, Math.min(event.clientY, window.innerHeight - menuHeight - 12))

        this.pushEvent("open_card_context_menu", {
          entry_id: card.dataset.deckEntryId,
          x,
          y,
        })
      }

      this.el.addEventListener("contextmenu", this.openContextMenu)
      window.addEventListener("keydown", this.closeContextMenuOnEscape)
    },
    destroyed() {
      this.el.removeEventListener("contextmenu", this.openContextMenu)
      window.removeEventListener("keydown", this.closeContextMenuOnEscape)
    },
  },
  InfiniteScroll: {
    mounted() {
      this.inFlight = false
      this.pendingPage = null
      this.observer = new IntersectionObserver((entries) => {
        const [entry] = entries
        const nextPage = this.el.dataset.nextPage

        if (!entry?.isIntersecting || this.inFlight) return
        if (this.el.dataset.hasMore !== "true" || this.el.dataset.loading === "true") return
        if (!nextPage || this.pendingPage === nextPage) return

        this.inFlight = true
        this.pendingPage = nextPage
        this.pushEvent("load_more", {}, () => {
          if (this.el.dataset.nextPage !== this.pendingPage || this.el.dataset.hasMore !== "true") {
            this.inFlight = false
          }
        })
      }, {rootMargin: "240px 0px"})

      this.observer.observe(this.el)
    },
    updated() {
      if (this.el.dataset.loading !== "true" && this.el.dataset.nextPage !== this.pendingPage) {
        this.inFlight = false
      }

      if (this.el.dataset.hasMore !== "true") {
        this.inFlight = false
      }
    },
    destroyed() {
      this.observer?.disconnect()
    },
  },
}

const liveSocket = new LiveSocket("/live", Socket, {
  longPollFallbackMs: 2500,
  params: () => ({
    _csrf_token: csrfToken,
    device_class: classifyDevice(),
    viewport_width: viewportWidth(),
  }),
  hooks: {...hooks, ...colocatedHooks},
})

// Show progress bar on live navigation and form submits
topbar.config({barColors: {0: "#29d"}, shadowColor: "rgba(0, 0, 0, .3)"})
window.addEventListener("phx:page-loading-start", _info => topbar.show(300))
window.addEventListener("phx:page-loading-stop", _info => topbar.hide())

// connect if there are any LiveViews on the page
liveSocket.connect()

// expose liveSocket on window for web console debug logs and latency simulation:
// >> liveSocket.enableDebug()
// >> liveSocket.enableLatencySim(1000)  // enabled for duration of browser session
// >> liveSocket.disableLatencySim()
window.liveSocket = liveSocket

// The lines below enable quality of life phoenix_live_reload
// development features:
//
//     1. stream server logs to the browser console
//     2. click on elements to jump to their definitions in your code editor
//
if (process.env.NODE_ENV === "development") {
  window.addEventListener("phx:live_reload:attached", ({detail: reloader}) => {
    // Enable server log streaming to client.
    // Disable with reloader.disableServerLogs()
    reloader.enableServerLogs()

    // Open configured PLUG_EDITOR at file:line of the clicked element's HEEx component
    //
    //   * click with "c" key pressed to open at caller location
    //   * click with "d" key pressed to open at function component definition location
    let keyDown
    window.addEventListener("keydown", e => keyDown = e.key)
    window.addEventListener("keyup", _e => keyDown = null)
    window.addEventListener("click", e => {
      if(keyDown === "c"){
        e.preventDefault()
        e.stopImmediatePropagation()
        reloader.openEditorAtCaller(e.target)
      } else if(keyDown === "d"){
        e.preventDefault()
        e.stopImmediatePropagation()
        reloader.openEditorAtDef(e.target)
      }
    }, true)

    window.liveReloader = reloader
  })
}
