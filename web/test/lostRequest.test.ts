import { afterEach, describe, expect, test } from 'bun:test'
import { QueryClient } from '@tanstack/react-query'
import { ApiError, discover, filesystem, library, manualImport, mediaManagement, movies, playback, queue, search, series, seriesFiles } from '../src/api/client'
import { LostRequestError, lostReadDelay, retryLostRead } from '../src/api/lostRequest'

const realFetch = globalThis.fetch
afterEach(() => {
  globalThis.fetch = realFetch
})

/** Each request takes the next answer; the last one repeats. Returns how many were sent. */
function answering(...answers: (() => Response | Promise<Response>)[]) {
  let sent = 0
  globalThis.fetch = (async () => {
    const answer = answers[Math.min(sent, answers.length - 1)]
    sent++
    return answer?.()
  }) as unknown as typeof fetch
  return () => sent
}

const lost = (): Response => {
  throw new TypeError('Failed to fetch')
}
const json = (body: unknown, status = 200) => () => Response.json(body, { status })
const cutShort = () => {
  const body = new ReadableStream({ start: (stream) => stream.error(new TypeError('network error')) })
  return new Response(body, { headers: { 'content-type': 'application/json' } })
}

/** The app's rule without its waits. */
const run = <T>(queryFn: () => Promise<T>) =>
  new QueryClient({ defaultOptions: { queries: { retry: retryLostRead, retryDelay: 0 } } }).fetchQuery({ queryKey: ['test'], queryFn })

const failure = (promise: Promise<unknown>) => promise.then(() => null, (error: unknown) => error)

describe('a lost read', () => {
  test('is sent again until it is answered', async () => {
    const sent = answering(lost, lost, json([{ id: 1 }]))
    expect(await run(movies.list)).toEqual([{ id: 1 }] as never)
    expect(sent()).toBe(3)
  })

  test('is sent again when the answer was cut on its way back', async () => {
    const sent = answering(cutShort, json([]))
    expect(await run(movies.list)).toEqual([])
    expect(sent()).toBe(2)
  })

  test('ends in an error after 7.5 s of waits, none longer than 2 s', async () => {
    const sent = answering(lost)
    expect(await failure(run(movies.list))).toBeInstanceOf(LostRequestError)
    expect(sent()).toBe(6)
    const waits = [0, 1, 2, 3, 4].map(lostReadDelay)
    expect(waits.reduce((sum, ms) => sum + ms, 0)).toBe(7_500)
    expect(Math.max(...waits)).toBe(2_000)
  })
})

describe('sent once only', () => {
  for (const status of [401, 404, 500, 503]) {
    test(`a read answered ${status}`, async () => {
      const sent = answering(json({ title: 'No' }, status))
      expect(await failure(run(movies.list))).toBeInstanceOf(ApiError)
      expect(sent()).toBe(1)
    })
  }

  test('a request cancelled on purpose', async () => {
    const sent = answering(() => {
      throw new DOMException('Cancelled', 'AbortError')
    })
    await failure(run(movies.list))
    expect(sent()).toBe(1)
  })

  test('a query whose own code fails', async () => {
    const sent = answering(json(null))
    expect(await failure(run(async () => (await movies.list()).map((m) => m.id)))).toBeInstanceOf(TypeError)
    expect(sent()).toBe(1)
  })

  // What each of these makes the server do again: ask indexers, TMDB or a download client, read media files, run a model.
  const costly: Record<string, () => Promise<unknown>> = {
    'film search': () => search.movie(1),
    'series search': () => search.series(1, { season: 1 }),
    'film lookup': () => movies.lookup('alien'),
    'series lookup': () => series.lookup('alien'),
    'series orders': () => series.orders(1),
    'discover home': discover.home,
    'discover row': () => discover.slider(1),
    'discover films': () => discover.movies({}),
    'discover series': () => discover.series({}),
    'discover search': () => discover.search('alien'),
    'discover film': () => discover.movie(1),
    'discover show': () => discover.show(1),
    'discover person': () => discover.person(1),
    'discover lookup': () => discover.lookup('studio', 'a24'),
    'link suggestions': () => playback.linkSuggestions(1),
    'sure matches': playback.sureMatches,
    'search by description': () => library.related('a thief who steals dreams'),
    'film probe': () => movies.probeFile(1, 1),
    'episode probe': () => seriesFiles.probe(1, 1),
    'folder listing': () => filesystem.browse('/'),
    'film manual import': () => manualImport.list({ path: '/' }),
    'series manual import': () => seriesFiles.list({ path: '/' }),
    'a change': () => queue.retryImport(1),
    'a preview sent as a POST': () => mediaManagement.preview('{title}', '{title}'),
  }
  for (const [name, call] of Object.entries(costly)) {
    test(name, async () => {
      const sent = answering(lost)
      expect(await failure(run(call))).toBeInstanceOf(TypeError)
      expect(sent()).toBe(1)
    })
  }
})
