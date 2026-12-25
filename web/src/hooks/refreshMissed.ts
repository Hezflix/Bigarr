import type { QueryClient } from '@tanstack/react-query'
import { eventTypes, keysFor } from './serverEvents'

/** The first part of every query key an event can refresh, except a film's search results (see below). */
const refreshedByEvents = new Set(eventTypes.flatMap((type) => keysFor(type, { movie: { id: 0 }, series: { id: 0 } }).map(([root]) => root)))
refreshedByEvents.delete('search')

/**
 * Refreshes what is on screen after a time without the event stream: everything the missed events could have touched.
 * A film's search results ask every indexer again, so they are only refreshed when the film did change meanwhile.
 */
export async function refreshMissed(queryClient: QueryClient) {
  const searched = queryClient
    .getQueryCache()
    .findAll({ queryKey: ['search'], type: 'active' })
    .map((query) => ['movie', query.queryKey[1]])
  const before = searched.map((key) => queryClient.getQueryData(key))

  await queryClient.invalidateQueries({ predicate: (query) => refreshedByEvents.has(query.queryKey[0] as string) })

  // An unchanged answer keeps its identity (structural sharing).
  for (const [i, key] of searched.entries()) {
    if (queryClient.getQueryData(key) !== before[i]) void queryClient.invalidateQueries({ queryKey: ['search', key[1]] })
  }
}
