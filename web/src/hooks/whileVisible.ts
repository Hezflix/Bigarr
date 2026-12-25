type Page = Pick<Document, 'hidden' | 'addEventListener' | 'removeEventListener'>

interface WhileVisibleOptions {
  /** Opens the connection and returns what closes it. `resumed`: the page was hidden without one, so it may have missed something. */
  open: (resumed: boolean) => () => void
  page?: Page
  setTimer?: (run: () => void, ms: number) => unknown
  clearTimer?: (timer: unknown) => void
}

/** A page hidden for less than this keeps its connection: flicking through tabs neither reopens nor refreshes anything. */
export const hiddenGraceMs = 2_000
/** A page without a connection reopens it once it has been visible for this long: a tab passed over on the way to another costs nothing. */
export const shownDelayMs = 300

/**
 * Holds a connection only while the page is visible. Over HTTP/1.1 a browser opens six connections per host for all its
 * tabs together: with one event stream in each, the seventh tab does not load and the others stop answering.
 * Returns the function that closes it for good.
 */
export function whileVisible(options: WhileVisibleOptions): () => void {
  const {
    open,
    page = document,
    setTimer = (run, ms) => setTimeout(run, ms),
    clearTimer = (timer) => clearTimeout(timer as ReturnType<typeof setTimeout>),
  } = options

  let close: (() => void) | null = null
  let timer: unknown = null
  let resumed = false

  const cancelTimer = () => {
    if (timer !== null) clearTimer(timer)
    timer = null
  }

  const release = () => {
    timer = null
    close?.()
    close = null
    resumed = true
  }

  const connect = () => {
    timer = null
    close = open(resumed)
  }

  const sync = () => {
    cancelTimer()
    if (page.hidden) {
      if (close) timer = setTimer(release, hiddenGraceMs)
      else resumed = true
    } else if (!close) {
      if (resumed) timer = setTimer(connect, shownDelayMs)
      else connect()
    }
  }

  page.addEventListener('visibilitychange', sync)
  sync()

  return () => {
    page.removeEventListener('visibilitychange', sync)
    cancelTimer()
    close?.()
    close = null
  }
}
