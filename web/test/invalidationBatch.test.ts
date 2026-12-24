import { describe, expect, test } from 'bun:test'
import { QueryClient, QueryObserver } from '@tanstack/react-query'
import { createInvalidationBatch } from '../src/hooks/invalidationBatch'
import { keysFor } from '../src/hooks/serverEvents'

/** A clock moved by hand: timers run in order of their due time. */
function fakeClock() {
  let now = 0
  let timers: { run: () => void; at: number }[] = []
  return {
    setTimer: (run: () => void, ms: number) => {
      const timer = { run, at: now + ms }
      timers.push(timer)
      return timer
    },
    clearTimer: (timer: unknown) => {
      timers = timers.filter((t) => t !== timer)
    },
    advanceTo(time: number) {
      for (;;) {
        const next = timers.filter((t) => t.at <= time).sort((a, b) => a.at - b.at)[0]
        if (!next) break
        timers = timers.filter((t) => t !== next)
        now = next.at
        next.run()
      }
      now = time
    },
    waiting: () => timers.length,
  }
}

function setup() {
  const clock = fakeClock()
  const page = { hidden: false }
  const refreshed: string[] = []
  const batch = createInvalidationBatch({
    invalidate: (key) => refreshed.push(key.join('/')),
    invalidateAll: () => refreshed.push('*'),
    isHidden: () => page.hidden,
    setTimer: clock.setTimer,
    clearTimer: clock.clearTimer,
  })
  return { clock, page, refreshed, batch }
}

describe('createInvalidationBatch', () => {
  test('a burst refreshes each key once, 500 ms after its last event', () => {
    const { clock, refreshed, batch } = setup()
    batch.add([['movies'], ['movie', 1]])
    clock.advanceTo(300)
    batch.add([['movies'], ['movie', 2]])
    clock.advanceTo(799)
    expect(refreshed).toEqual([])
    clock.advanceTo(800)
    expect(refreshed).toEqual(['movies', 'movie/1', 'movie/2'])
    expect(clock.waiting()).toBe(0)
  })

  test('events that never pause still refresh every 2 s', () => {
    const { clock, refreshed, batch } = setup()
    const at: number[] = []
    for (let time = 0; time <= 6_000; time += 100) {
      const before = refreshed.length
      clock.advanceTo(time)
      if (refreshed.length > before) at.push(time)
      batch.add([['movies']])
    }
    expect(at).toEqual([2_000, 4_000, 6_000])
  })

  test('a hidden page holds its keys and refreshes them at once when visible', () => {
    const { clock, page, refreshed, batch } = setup()
    batch.add([['movies']])
    page.hidden = true
    batch.add([['queue']])
    batch.resume() // visibilitychange also fires when the page is hidden
    clock.advanceTo(60_000)
    batch.add([['queue']])
    expect(refreshed).toEqual([])
    expect(clock.waiting()).toBe(0)

    page.hidden = false
    batch.resume()
    expect(refreshed).toEqual(['movies', 'queue'])
    batch.resume()
    expect(refreshed).toHaveLength(2)
  })

  test('a reconnection refreshes everything at once instead of the pending keys', () => {
    const { clock, refreshed, batch } = setup()
    batch.add([['movies']])
    batch.addAll()
    clock.advanceTo(5_000)
    expect(refreshed).toEqual(['*'])
  })

  test('a reconnection while hidden refreshes everything once when visible', () => {
    const { page, refreshed, batch } = setup()
    page.hidden = true
    batch.addAll()
    batch.add([['movies']])
    expect(refreshed).toEqual([])
    page.hidden = false
    batch.resume()
    expect(refreshed).toEqual(['*'])
  })

  test('stopping drops the pending keys and their timers', () => {
    const { clock, refreshed, batch } = setup()
    batch.add([['movies']])
    batch.stop()
    expect(clock.waiting()).toBe(0)
    batch.resume()
    expect(refreshed).toEqual([])
  })

  test('a bulk edit of 200 films fetches the film list twice at most', async () => {
    const clock = fakeClock()
    const client = new QueryClient()
    let fetches = 0
    const queryFn = async () => ++fetches
    client.setQueryData(['movies'], 0)
    const unsubscribe = new QueryObserver(client, { queryKey: ['movies'], queryFn, staleTime: Number.POSITIVE_INFINITY }).subscribe(
      () => {},
    )
    const batch = createInvalidationBatch({
      invalidate: (queryKey) => void client.invalidateQueries({ queryKey }),
      invalidateAll: () => void client.invalidateQueries(),
      isHidden: () => false,
      setTimer: clock.setTimer,
      clearTimer: clock.clearTimer,
    })
    for (let i = 0; i < 200; i++) {
      clock.advanceTo(i * 8.75)
      batch.add(keysFor('versionUpdated', { movie: { id: i } }))
    }
    clock.advanceTo(10_000)
    await Bun.sleep(0)
    unsubscribe()
    client.clear()
    expect(fetches).toBeGreaterThan(0)
    expect(fetches).toBeLessThanOrEqual(2)
  })
})
