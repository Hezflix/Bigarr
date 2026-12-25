import type { QueryKey } from '@tanstack/react-query'

interface InvalidationBatchOptions {
  invalidate: (key: QueryKey) => void
  invalidateAll: () => void
  /** While true nothing is refreshed: the keys wait for `resume`. */
  isHidden: () => boolean
  setTimer?: (run: () => void, ms: number) => unknown
  clearTimer?: (timer: unknown) => void
}

/** A refresh waits for this long without an event. */
const quietMs = 500
/** But never longer than this after the first event: an import can publish events for minutes. */
const maxWaitMs = 2_000

/**
 * Collects the query keys to refresh and refreshes each once per burst of events. Every invalidation restarts the
 * fetch of the queries on screen, so one per event would ask for the same list again and again.
 */
export function createInvalidationBatch(options: InvalidationBatchOptions) {
  const {
    invalidate,
    invalidateAll,
    isHidden,
    setTimer = (run, ms) => setTimeout(run, ms),
    clearTimer = (timer) => clearTimeout(timer as ReturnType<typeof setTimeout>),
  } = options

  const pending = new Map<string, QueryKey>()
  let everything = false
  let quietTimer: unknown = null
  let maxTimer: unknown = null

  const clearTimers = () => {
    if (quietTimer !== null) clearTimer(quietTimer)
    if (maxTimer !== null) clearTimer(maxTimer)
    quietTimer = null
    maxTimer = null
  }

  const flush = () => {
    clearTimers()
    if (isHidden()) return
    const keys = [...pending.values()]
    const all = everything
    pending.clear()
    everything = false
    if (all) invalidateAll()
    else for (const key of keys) invalidate(key)
  }

  return {
    add(keys: readonly QueryKey[]) {
      for (const key of keys) pending.set(JSON.stringify(key), key)
      if (isHidden()) return
      if (quietTimer !== null) clearTimer(quietTimer)
      quietTimer = setTimer(flush, quietMs)
      maxTimer ??= setTimer(flush, maxWaitMs)
    },
    /** Refreshes everything now, or once the page is visible again. */
    addAll() {
      pending.clear()
      everything = true
      flush()
    },
    /** The page is visible again: refreshes at once what was held. */
    resume: flush,
    /** Drops what is pending. */
    stop() {
      clearTimers()
      pending.clear()
      everything = false
    },
  }
}
