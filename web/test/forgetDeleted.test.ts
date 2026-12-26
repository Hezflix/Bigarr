import { afterEach, describe, expect, test } from 'bun:test'
import { QueryClient, QueryObserver } from '@tanstack/react-query'
import { forgetDeleted } from '../src/features/library/forgetDeleted'
import { type RecentItem, withoutRecent } from '../src/features/palette/recent'

let cleanup: (() => void)[] = []
afterEach(() => {
  for (const stop of cleanup) stop()
  cleanup = []
})

const film = (id: number) => ({ id, title: `Film ${id}` })
const hit = (kind: 'movie' | 'series', id: number) => ({ kind, id, title: `${kind} ${id}` })

function setup() {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  cleanup.push(() => client.clear())
  client.setQueryData(['movies'], [film(1), film(2), film(3)])
  client.setQueryData(['series'], [film(2)])
  return client
}

const ids = (client: QueryClient, key: string) => client.getQueryData<{ id: number }[]>([key])?.map((item) => item.id)

/** A query on screen whose next answers are given by hand. */
function onScreen(client: QueryClient, queryKey: (string | number)[]) {
  const answers: ((data: unknown) => void)[] = []
  const observer = new QueryObserver(client, { queryKey, staleTime: Infinity, queryFn: () => new Promise<unknown>((resolve) => answers.push(resolve)) })
  cleanup.push(observer.subscribe(() => {}))
  return answers
}

describe('forgetDeleted', () => {
  test('takes the deleted films out of the list, and leaves the series with the same id', async () => {
    const client = setup()
    await forgetDeleted(client, 'movie', [1, 2])
    expect(ids(client, 'movies')).toEqual([3])
    expect(ids(client, 'series')).toEqual([2])
  })

  test('tells the library on screen at once', async () => {
    const client = setup()
    const shown: unknown[] = []
    const observer = new QueryObserver<{ id: number }[]>(client, { queryKey: ['movies'], staleTime: Infinity, queryFn: () => [] })
    cleanup.push(observer.subscribe((result) => shown.push(result.data?.map((item) => item.id))))
    await forgetDeleted(client, 'movie', [2])
    await Bun.sleep(1)
    expect(shown.at(-1)).toEqual([1, 3])
  })

  test('takes a series out of its own list only', async () => {
    const client = setup()
    await forgetDeleted(client, 'series', [2])
    expect(ids(client, 'series')).toEqual([])
    expect(ids(client, 'movies')).toEqual([1, 2, 3])
  })

  test('a list asked for before the delete does not bring the film back, the reload after it lands', async () => {
    const client = setup()
    const answers = onScreen(client, ['movies'])
    void client.refetchQueries({ queryKey: ['movies'] })
    expect(answers).toHaveLength(1)

    await forgetDeleted(client, 'movie', [2])
    answers[0]([film(1), film(2), film(3)])
    await Bun.sleep(1)
    expect(ids(client, 'movies')).toEqual([1, 3])

    const reload = client.invalidateQueries({ queryKey: ['movies'] })
    answers[1]([film(1), film(3), film(4)])
    await reload
    expect(ids(client, 'movies')).toEqual([1, 3, 4])
  })

  test('takes the film out of the cached searches, which are asked again when next shown', async () => {
    const client = setup()
    const keys = [['librarySearch', 'film', 'movie'], ['libraryRelated', 'a film about film'], ['library', 'search', 'movie', 'film']]
    for (const key of keys) client.setQueryData(key, { items: [hit('movie', 2), hit('series', 2), hit('movie', 3)] })
    await forgetDeleted(client, 'movie', [2])
    for (const key of keys) {
      expect(client.getQueryData<unknown>(key)).toEqual({ items: [hit('series', 2), hit('movie', 3)] })
      expect(client.getQueryState(key)?.isInvalidated).toBe(true)
    }
  })

  test('nothing deleted touches nothing', async () => {
    const client = setup()
    const before = client.getQueryData(['movies'])
    await forgetDeleted(client, 'movie', [])
    expect(client.getQueryData<unknown>(['movies'])).toBe(before)
  })

  test('a list that was never loaded stays unloaded', async () => {
    const client = new QueryClient()
    await forgetDeleted(client, 'movie', [1])
    expect(client.getQueryData(['movies'])).toBeUndefined()
  })
})

describe('the page of a deleted film', () => {
  test('is dropped at once when it is not on screen, and no other is', async () => {
    const client = setup()
    for (const id of [1, 2]) client.setQueryData(['movie', id], film(id))
    await forgetDeleted(client, 'movie', [1])
    expect(client.getQueryData(['movie', 1])).toBeUndefined()
    expect(client.getQueryData<unknown>(['movie', 2])).toEqual(film(2))
  })

  test('stays while it is on screen, and is dropped when it is left', async () => {
    const client = setup()
    client.setQueryData(['movie', 1], film(1))
    const leave = new QueryObserver(client, { queryKey: ['movie', 1], staleTime: Infinity, queryFn: () => film(1) }).subscribe(() => {})
    await forgetDeleted(client, 'movie', [1])
    await Bun.sleep(1)
    expect(client.getQueryData<unknown>(['movie', 1])).toEqual(film(1))
    leave()
    await Bun.sleep(1)
    expect(client.getQueryData(['movie', 1])).toBeUndefined()
  })
})

test('withoutRecent drops the deleted films, not the pages nor the series with the same id', () => {
  const list: RecentItem[] = [{ kind: 'movie', id: 1, title: 'A' }, { kind: 'page', to: '/movies' }, { kind: 'series', id: 1, title: 'B' }, { kind: 'movie', id: 2, title: 'C' }]
  expect(withoutRecent(list, 'movie', new Set([1]))).toEqual(list.slice(1))
})
