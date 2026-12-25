import { describe, expect, test } from 'bun:test'
import { QueryClient, QueryObserver } from '@tanstack/react-query'
import type { Release, SearchJudgement, SearchResult } from '../src/api/client'
import { filmResults, verdictsQuery, withVerdicts } from '../src/features/search/filmVerdicts'
import { keysFor } from '../src/hooks/serverEvents'

const release = (guid: string) => ({ guid, indexerId: 1, title: guid, matchesMovie: true, versions: [] }) as unknown as Release
const settle = () => new Promise((resolve) => setTimeout(resolve, 5))

/** The film page's two queries, as InteractiveSearch wires them, with their calls counted. */
function filmPage(client: QueryClient) {
  const calls = { searches: 0, judgements: 0 }
  const waiting: ((order: number[]) => void)[] = []
  const page = { calls, waiting, hold: false }
  const search = async () => {
    calls.searches++
    return { movieId: 7, searchedAt: `search ${calls.searches}`, releases: [release(`a${calls.searches}`), release(`b${calls.searches}`)] } as SearchResult
  }
  const judgement = (order: number[]) => ({ movieId: 7, rows: order.map((row) => ({ row, matchesMovie: false })) }) as unknown as SearchJudgement
  const judge = async () => {
    calls.judgements++
    return judgement(page.hold ? await new Promise<number[]>((resolve) => waiting.push(resolve)) : [1, 0])
  }
  const open = () => {
    const { keyPrefix, staleTime } = filmResults(7)
    const results = new QueryObserver<SearchResult>(client, { queryKey: [...keyPrefix, '', 'all'], queryFn: search, staleTime, retry: false })
    const verdicts = new QueryObserver(client, verdictsQuery(7, results.getCurrentResult().data, judge))
    const stops = [results.subscribe(({ data }) => verdicts.setOptions(verdictsQuery(7, data, judge))), verdicts.subscribe(() => {})]
    return { results, shown: () => verdicts.getCurrentResult().data?.map((r) => r.guid), close: () => stops.forEach((stop) => void stop()) }
  }
  return { calls, waiting, page, open }
}

describe('film search verdicts', () => {
  test('a grab, an import, an edit, a reconnect and a return to the page judge again and never search', async () => {
    const client = new QueryClient()
    const { calls, open } = filmPage(client)
    let view = open()
    await settle()
    expect(calls.searches).toBe(1)
    expect(view.shown()).toEqual(['b1', 'a1'])

    const refreshes = [
      ...(['grabbed', 'imported', 'versionUpdated'] as const).map((type) => () => {
        for (const queryKey of keysFor(type, { movie: { id: 7 } })) void client.invalidateQueries({ queryKey })
      }),
      () => void client.invalidateQueries(), // the event stream is back
      () => {
        view.close()
        void client.invalidateQueries()
        view = open()
      },
    ]
    for (const refresh of refreshes) {
      const before = calls.judgements
      refresh()
      await settle()
      expect(calls.judgements).toBeGreaterThan(before)
      expect(calls.searches).toBe(1)
    }

    // A click on Search: one search, whatever happened before.
    await view.results.refetch()
    await settle()
    expect(calls.searches).toBe(2)
    expect(view.shown()).toEqual(['b2', 'a2'])
    view.close()
    client.clear()
  })

  test('a judgement that comes back late does not replace a newer search', async () => {
    const client = new QueryClient()
    const { page, waiting, open } = filmPage(client)
    page.hold = true
    const view = open()
    await settle()
    expect(view.shown()).toEqual(['a1', 'b1']) // the search's own verdicts, until the judgement lands

    await view.results.refetch()
    await settle()
    waiting[1]?.([1, 0])
    await settle()
    waiting[0]?.([0])
    await settle()
    expect(view.shown()).toEqual(['b2', 'a2'])
    view.close()
    client.clear()
  })

  test('a judged row keeps what the search said of it', () => {
    const [first] = withVerdicts([release('a'), { ...release('b'), downloadUrl: 'https://x' }], { movieId: 7, rows: [{ row: 1, matchesMovie: false }] } as unknown as SearchJudgement)
    expect(first).toMatchObject({ guid: 'b', downloadUrl: 'https://x', matchesMovie: false })
  })
})
