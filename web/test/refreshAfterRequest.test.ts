import { afterEach, expect, test } from 'bun:test'
import { InfiniteQueryObserver, QueryClient, QueryObserver } from '@tanstack/react-query'
import { refreshAfterRequest } from '../src/features/requests/refreshAfterRequest'

let cleanup: (() => void)[] = []
afterEach(() => {
  for (const stop of cleanup) stop()
  cleanup = []
})

/** The screen behind the request dialog: a Discover list, the title and the quota, all loaded and on display. */
async function screen(fail = false) {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false, staleTime: Infinity } } })
  const calls: string[] = []
  let refreshing = false
  let release = () => {}
  const gate = new Promise<void>((resolve) => {
    release = resolve
  })
  const answer = async (name: string) => {
    calls.push(name)
    if (refreshing && fail) throw new Error('down')
    return name
  }
  const list = new InfiniteQueryObserver(client, {
    queryKey: ['discover', 'movies', {}],
    queryFn: async ({ pageParam }) => {
      if (refreshing) await gate
      return answer(`page ${pageParam}`)
    },
    initialPageParam: 1,
    getNextPageParam: (_last, pages) => (pages.length < 3 ? pages.length + 1 : undefined),
  })
  cleanup.push(list.subscribe(() => {}), () => client.clear())
  await list.refetch()
  await list.fetchNextPage()
  await list.fetchNextPage()
  for (const queryKey of [['discover', 'movie', '7'], ['requests', 'quota']]) {
    const observer = new QueryObserver(client, { queryKey, queryFn: () => answer(queryKey.join(' ')) })
    cleanup.push(observer.subscribe(() => {}))
    await observer.refetch({ cancelRefetch: false })
  }
  calls.length = 0
  refreshing = true
  return { client, calls, release, listIdle: () => client.isFetching({ queryKey: ['discover'] }) === 0 }
}

test('waits for the title, fetched once, and the requests, not for the Discover list', async () => {
  const { client, calls, release, listIdle } = await screen()
  await refreshAfterRequest(client, 'movie', 7)
  expect(calls.toSorted()).toEqual(['discover movie 7', 'requests quota'])
  expect(listIdle()).toBe(false)

  release()
  while (!listIdle()) await Bun.sleep(1)
  expect(calls.filter((c) => c.startsWith('page'))).toEqual(['page 1', 'page 2', 'page 3'])
})

test('a failed refetch does not reject, so the dialog still closes', async () => {
  const { client, release, listIdle } = await screen(true)
  release()
  await refreshAfterRequest(client, 'movie', 7)
  while (!listIdle()) await Bun.sleep(1)
})
