import type { QueryClient, QueryKey } from '@tanstack/react-query'
import type { LibraryKind, LibrarySearchResult } from '@/api/client'
import { forgetRecent } from '@/features/palette/recent'

const listKeys: Record<LibraryKind, string[]> = { movie: ['movies'], series: ['series'] }
const detailKeys: Record<LibraryKind, string> = { movie: 'movie', series: 'seriesDetail' }
/** Every cached answer of the library search: the palette's, by title and by description, and the import's title picker. */
const searchKeys = [['librarySearch'], ['libraryRelated'], ['library', 'search']]

/**
 * Takes films or series the server has just deleted out of what is already loaded, so no page waits for the whole
 * library to load again to stop showing them. Only for a delete the server confirmed. The caller still reloads the list.
 */
export async function forgetDeleted(queryClient: QueryClient, kind: LibraryKind, deleted: readonly number[]): Promise<void> {
  if (deleted.length === 0) return
  const ids = new Set(deleted)
  const list = { queryKey: listKeys[kind], exact: true }
  const searches = searchKeys.map((queryKey) => ({ queryKey }))

  // An answer asked for before the delete would bring them back.
  await Promise.all([list, ...searches].map((filter) => queryClient.cancelQueries(filter)))
  const items = queryClient.getQueryData<{ id: number }[]>(list.queryKey)
  // Not setQueryData: every row after the deleted one has moved, and it would compare thousands of them in depth.
  if (items) queryClient.getQueryCache().find(list)?.setState({ data: items.filter((item) => !ids.has(item.id)) })
  for (const filter of searches) {
    queryClient.setQueriesData<{ items: LibrarySearchResult[] }>(filter, (found) => found && { ...found, items: found.items.filter((item) => item.kind !== kind || !ids.has(item.id)) })
  }
  forgetRecent(kind, ids)
  for (const filter of searches) void queryClient.invalidateQueries(filter)
  for (const id of deleted) forgetPage(queryClient, [detailKeys[kind], id])
}

/** Drops the loaded page of a deleted title: Back must not show it again. A page on screen stays until it is left. */
function forgetPage(queryClient: QueryClient, queryKey: QueryKey): void {
  const cache = queryClient.getQueryCache()
  const page = cache.find({ queryKey })
  if (!page) return
  if (page.getObserversCount() === 0) {
    cache.remove(page)
    return
  }
  const stop = cache.subscribe((event) => {
    if (event.query !== page || page.getObserversCount() > 0) return
    stop()
    cache.remove(page)
  })
}
