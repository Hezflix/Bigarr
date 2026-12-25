/** A read that got no whole answer: the network dropped it on the way out or on the way back. */
export class LostRequestError extends Error {}

/**
 * Waits before a lost read is sent again: 7.5 s in all, then the page shows its error. No wait is longer than 2 s, so
 * the page is right again soon after the network is.
 */
const lostReadDelaysMs = [500, 1_000, 2_000, 2_000, 2_000] as const

/** fetch rejects with a TypeError when no answer came, or when its body was cut. An ApiError is an answer, an AbortError was asked for. */
export const asLostRequest = (error: unknown) => (error instanceof TypeError ? new LostRequestError(error.message, { cause: error }) : error)

/** The app's `retry` for queries: only a lost read (`read` in client.ts) is sent again. */
export const retryLostRead = (failures: number, error: unknown) => error instanceof LostRequestError && failures < lostReadDelaysMs.length

export const lostReadDelay = (failures: number) => lostReadDelaysMs[Math.min(failures, lostReadDelaysMs.length - 1)] ?? 0
