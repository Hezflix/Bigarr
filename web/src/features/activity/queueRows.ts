import type { QueueEpisode, QueueItem } from '@/api/client'
import { type RowSize, textWidth } from '@/features/mediaChecks/checkRowsModel'
import i18n from '@/i18n'
import { episodeCode } from '@/lib/episodeCode'
import { bytesWidth, linesOf } from '@/lib/rowText'
import { formatEta } from './queueDisplay'

export const queueRowKey = (item: QueueItem) => `${item.downloadClientId}:${item.downloadId}`

export const code = (e: QueueEpisode) => episodeCode(e.seasonNumber, e.episodeNumber)

/** "S01E05", "S01E01–S01E07 (7)": what a grab covers, compact. */
export function episodesLabel(episodes: QueueEpisode[]) {
  if (episodes.length === 1) return code(episodes[0])
  return `${code(episodes[0])}–${code(episodes[episodes.length - 1])} (${episodes.length})`
}

/** The import verdict is the row's state: shown once, in red, with its reason under it rather than as a second badge. */
export function importFailure(item: QueueItem) {
  const failed = item.state === 'importFailed' ? item.statusMessages.find((m) => m.title === 'Import failed') : undefined
  return { failed, messages: failed ? item.statusMessages.filter((m) => m !== failed) : item.statusMessages }
}

/** The badge of a state, one text for many rows. */
const stateWidths = new Map<string, number>()
function stateWidth(item: QueueItem): number {
  const key = item.state ? `queue.states.${item.state}` as const : `queue.statuses.${item.status}` as const
  const width = stateWidths.get(key) ?? textWidth(i18n.t(key))
  stateWidths.set(key, width)
  return width
}

/** What a row of the queue takes before it is drawn: its height, and the texts that set the width of its columns. */
export function queueRowSize(item: QueueItem): RowSize {
  const title = item.seriesTitle ?? item.movieTitle ?? ''
  const { failed, messages } = importFailure(item)
  const reasons = (failed?.messages ?? []).map(textWidth)
  const release = textWidth(item.title)
  return {
    height: 17 + Math.max(
      20 + (item.episodes.length > 0 ? 20 : 0) + (item.versionName ? 24 : 0),
      20 * linesOf(release, 38) + 26,
      22 + 26 * messages.length + (failed ? 4 + reasons.reduce((sum, width) => sum + 16 * linesOf(width, 17) + 2, -2) : 0),
    ),
    widths: [
      textWidth(`${title}${item.seriesYear ?? item.movieYear ?? ''}`),
      item.episodes.length > 0 ? textWidth(episodesLabel(item.episodes)) : 0,
      textWidth(item.versionName ?? ''),
      release,
      stateWidth(item),
      Math.max(0, ...messages.map((m) => textWidth(m.title))),
      Math.max(0, ...reasons),
      textWidth(`${Math.round(item.progress * 100)}${formatEta(item.etaSeconds)}`) + (item.downloadRate > 0 ? bytesWidth(item.downloadRate) + 5 : 0),
      bytesWidth(item.size),
      item.status !== 'completed' && item.sizeLeft > 0 ? bytesWidth(item.sizeLeft) : 0,
      textWidth(item.downloadClient),
      // Two more buttons.
      item.state === 'importFailed' ? 1 : 0,
    ],
  }
}
