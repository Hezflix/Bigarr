import { describe, expect, test } from 'bun:test'
import { QueryClient, QueryObserver } from '@tanstack/react-query'
import { refreshMissed } from '../src/hooks/refreshMissed'
import { eventTypes, keysFor } from '../src/hooks/serverEvents'

/** Queries on screen: each key with its answers, the last one repeating. Returns what each fetches after `refreshMissed`. */
async function refreshed(onScreen: [readonly unknown[], ...unknown[]][]) {
  const client = new QueryClient()
  const fetched: string[] = []
  const stops = onScreen.map(([queryKey, first, ...next]) => {
    client.setQueryData(queryKey, first)
    const queryFn = async () => {
      fetched.push(queryKey.join('/'))
      return next.length > 1 ? next.shift() : (next[0] ?? first)
    }
    return new QueryObserver(client, { queryKey, queryFn, staleTime: Number.POSITIVE_INFINITY }).subscribe(() => {})
  })
  await refreshMissed(client)
  await Bun.sleep(0)
  for (const stop of stops) stop()
  client.clear()
  return fetched
}

describe('refreshMissed', () => {
  test('every list and page an event can touch is refreshed once', async () => {
    const keys = eventTypes.flatMap((type) => keysFor(type, { movie: { id: 3 }, series: { id: 4 } }))
    const distinct = [...new Map(keys.map((key) => [key.join('/'), key])).values()].filter(([root]) => root !== 'search')
    const fetched = await refreshed(distinct.map((key) => [key, 1]))
    expect(fetched.sort()).toEqual(distinct.map((key) => key.join('/')).sort())
  })

  test('what no event touches is left alone: settings, a file probe, a series search', async () => {
    expect(await refreshed([[['indexers'], 1], [['probe', 3], 1], [['seriesSearch', 4, 'all'], 1]])).toEqual([])
  })

  test('search results ask the indexers again only when their film changed', async () => {
    const film = { id: 3, versions: [{ status: 'missing' }] }
    const search: [readonly unknown[], unknown] = [['search', 3, '', 'all'], []]
    expect(await refreshed([[['movie', 3], film, structuredClone(film)], search])).toEqual(['movie/3'])
    expect(await refreshed([[['movie', 3], film, { id: 3, versions: [{ status: 'downloading' }] }], search])).toEqual(['movie/3', 'search/3//all'])
  })
})
