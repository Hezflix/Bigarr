import type { Episode, Queue, QueueItem } from '@/api/client'

/**
 * Episode id → the download in the queue that covers it, for one version of one series. A season pack sits on each of
 * its episodes. When two downloads cover one episode (an upgrade grabbed while the first still runs), the latest wins.
 */
export function downloadsByEpisode(queue: Pick<Queue, 'items'> | undefined, seriesId: number, versionId: number): Map<number, QueueItem> {
  const byEpisode = new Map<number, QueueItem>()
  if (!queue) return byEpisode
  const items = queue.items
    .filter((item) => item.seriesId === seriesId && item.versionId === versionId)
    .sort((a, b) => Date.parse(a.addedAt) - Date.parse(b.addedAt))
  for (const item of items) for (const episode of item.episodes) byEpisode.set(episode.episodeId, item)
  return byEpisode
}

/** The downloads for a version of a series that cover at least one of `episodes`. */
export function downloadsCovering(queue: Queue, seriesId: number, versionId: number, episodes: Pick<Episode, 'id'>[]): QueueItem[] {
  const items = queue.items.filter((item) => item.seriesId === seriesId && item.versionId === versionId)
  if (items.length === 0) return items
  const ids = new Set(episodes.map((e) => e.id))
  return items.filter((item) => item.episodes.some((e) => ids.has(e.episodeId)))
}

/** Whether the queue holds anything for the series: the page then follows the progress more closely. */
export const seriesInQueue = (queue: Queue | undefined, seriesId: number) => queue?.items.some((item) => item.seriesId === seriesId) ?? false

/** What the row's badge says: the progress while it downloads, the grab's state once the client is done, the client's status otherwise. */
export function downloadLabel(item: QueueItem): { kind: 'progress'; percent: number } | { kind: 'state'; state: NonNullable<QueueItem['state']> } | { kind: 'status'; status: QueueItem['status'] } {
  if (item.state === 'importPending' || item.state === 'importing' || item.state === 'importFailed' || item.state === 'downloadFailed') return { kind: 'state', state: item.state }
  if (item.status === 'downloading') return { kind: 'progress', percent: Math.floor(item.progress * 100) }
  return { kind: 'status', status: item.status }
}
