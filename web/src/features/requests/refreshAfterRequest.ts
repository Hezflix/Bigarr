import type { QueryClient } from '@tanstack/react-query'
import type { RequestMediaType } from '@/api/client'

/**
 * Refetches what a new request changes. It resolves once this title and the requests are fresh: a scrolled Discover
 * list refetches its pages one after another, so the rest of Discover finishes in the background.
 */
export async function refreshAfterRequest(queryClient: QueryClient, mediaType: RequestMediaType, tmdbId: number): Promise<void> {
  void queryClient.invalidateQueries({ queryKey: ['discover'] })
  const title = ['discover', mediaType === 'movie' ? 'movie' : 'tv', String(tmdbId)]
  // cancelRefetch: false waits for the title fetch the line above started, instead of starting a second one.
  await Promise.all([queryClient.invalidateQueries({ queryKey: title }, { cancelRefetch: false }), queryClient.invalidateQueries({ queryKey: ['requests'] })])
}
