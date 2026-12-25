import { describe, expect, test } from 'bun:test'
import { hiddenGraceMs, shownDelayMs, whileVisible } from '../src/hooks/whileVisible'

function setup(hidden = false) {
  const listeners = new Set<() => void>()
  const page = {
    hidden,
    addEventListener: (_type: string, listener: () => void) => void listeners.add(listener),
    removeEventListener: (_type: string, listener: () => void) => void listeners.delete(listener),
  }
  let now = 0
  let timers: { run: () => void; at: number }[] = []
  const opens: boolean[] = []
  let connections = 0
  const start = () =>
    whileVisible({
      open: (resumed) => {
        opens.push(resumed)
        connections++
        return () => {
          connections--
        }
      },
      page: page as unknown as Document,
      setTimer: (run, ms) => {
        const timer = { run, at: now + ms }
        timers.push(timer)
        return timer
      },
      clearTimer: (timer) => {
        timers = timers.filter((t) => t !== timer)
      },
    })
  return {
    start,
    opens,
    connections: () => connections,
    timers: () => timers.length,
    listeners: () => listeners.size,
    show: (visible: boolean) => {
      page.hidden = !visible
      for (const listener of listeners) listener()
    },
    wait: (ms: number) => {
      now += ms
      const due = timers.filter((t) => t.at <= now)
      timers = timers.filter((t) => t.at > now)
      for (const timer of due) timer.run()
    },
  }
}

describe('whileVisible', () => {
  test('a visible page opens at once, with nothing to catch up on', () => {
    const { start, opens, timers } = setup()
    start()
    expect(opens).toEqual([false])
    expect(timers()).toBe(0)
  })

  test('a hidden page gives its connection back after the grace, and catches up when shown', () => {
    const { start, opens, connections, show, wait } = setup()
    start()
    show(false)
    wait(hiddenGraceMs - 1)
    expect(connections()).toBe(1)
    wait(1)
    expect(connections()).toBe(0)

    show(true)
    expect(connections()).toBe(0)
    wait(shownDelayMs)
    expect(connections()).toBe(1)
    expect(opens).toEqual([false, true])
  })

  test('a page hidden for less than the grace keeps the same connection', () => {
    const { start, opens, connections, show, wait } = setup()
    start()
    for (let i = 0; i < 10; i++) {
      show(false)
      wait(hiddenGraceMs - 1)
      show(true)
      wait(60_000)
    }
    expect(opens).toEqual([false])
    expect(connections()).toBe(1)
  })

  test('a tab opened in the background connects when it is first shown, and catches up', () => {
    const { start, opens, show, wait } = setup(true)
    start()
    wait(60_000)
    expect(opens).toEqual([])
    show(true)
    wait(shownDelayMs)
    expect(opens).toEqual([true])
  })

  test('a tab passed over on the way to another does not connect', () => {
    const { start, opens, show, wait, timers } = setup(true)
    start()
    show(true)
    wait(shownDelayMs - 1)
    show(false)
    wait(60_000)
    expect(opens).toEqual([])
    expect(timers()).toBe(0)
  })

  test('StrictMode mounts twice: one connection and one listener stay, and stopping leaves none', () => {
    const { start, connections, listeners } = setup()
    start()()
    const stop = start()
    expect([connections(), listeners()]).toEqual([1, 1])
    stop()
    expect([connections(), listeners()]).toEqual([0, 0])
  })

  test('stopping cancels a pending close and a pending reopening', () => {
    for (const hidden of [false, true]) {
      const { start, connections, timers, show, wait } = setup(hidden)
      const stop = start()
      show(hidden)
      expect(timers()).toBe(1)
      stop()
      expect(timers()).toBe(0)
      wait(60_000)
      expect(connections()).toBe(0)
    }
  })
})
