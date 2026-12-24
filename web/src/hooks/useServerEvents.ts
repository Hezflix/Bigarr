import { useEffect } from 'react'
import { useQueryClient } from '@tanstack/react-query'
import { eventsUrl } from '@/api/client'
import { openEventStream } from './eventStream'
import { createInvalidationBatch } from './invalidationBatch'
import { type EventPayload, eventTypes, keysFor, type ServerEventType } from './serverEvents'

/**
 * One EventSource on the server's event stream for the whole app: whatever happens in the background (a grab from the
 * RSS loop, an import, a failed download, a request or an issue, for films and series alike) refreshes the pages that
 * show it. The browser reconnects on its own after a network drop; after an answer that is not a 200 it gives up, and
 * the stream is reopened here. Either way the queries on screen are refreshed once it is back. A burst of events
 * refreshes each query once, and a hidden tab waits until it is visible.
 */
export function useServerEvents() {
  const queryClient = useQueryClient()

  useEffect(() => {
    const batch = createInvalidationBatch({
      invalidate: (queryKey) => void queryClient.invalidateQueries({ queryKey }),
      invalidateAll: () => void queryClient.invalidateQueries(),
      isHidden: () => document.hidden,
    })
    document.addEventListener('visibilitychange', batch.resume)

    const closeStream = openEventStream({
      create: () => new EventSource(eventsUrl),
      types: eventTypes,
      onEvent: (type, data) => {
        let payload: EventPayload = {}
        try {
          payload = (JSON.parse(data) as EventPayload | null) ?? {}
        } catch {
          /* not JSON: nothing to target */
        }

        batch.add(keysFor(type as ServerEventType, payload))
      },
      // Events published while the stream was down are lost: refresh what is on screen.
      onReconnect: batch.addAll,
    })

    // StrictMode mounts effects twice in development; the cleanup closes the first stream before the second opens.
    return () => {
      closeStream()
      document.removeEventListener('visibilitychange', batch.resume)
      batch.stop()
    }
  }, [queryClient])
}
