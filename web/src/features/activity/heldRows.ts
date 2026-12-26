import type { HeldRelease } from '@/api/client'
import { type RowSize, textWidth } from '@/features/mediaChecks/checkRowsModel'
import { ageWidth, bytesWidth, linesOf } from '@/lib/rowText'

export const heldRowKey = (release: HeldRelease) => String(release.id)

/** What a row takes in the table of one show, before it is drawn: its height, and the texts that set the width of its columns. */
export function heldRowSizeInSeries(release: HeldRelease): RowSize {
  const title = textWidth(release.title)
  const reason = textWidth(release.reason)
  return {
    height: 17 + Math.max(20 * linesOf(title, 38) + 26, 20 * linesOf(reason, 32) + 16, 36),
    widths: [
      textWidth(release.episodes),
      textWidth(release.versionName),
      title,
      textWidth(`${release.quality ?? ''}${release.indexer ?? ''}${release.seeders ?? ''}`) + bytesWidth(release.size),
      reason,
      ageWidth(release.heldAt),
    ],
  }
}

/** The page of every show has the show's poster too. */
export function heldRowSize(release: HeldRelease): RowSize {
  const { height, widths } = heldRowSizeInSeries(release)
  return { height: Math.max(101, height), widths: [textWidth(`${release.seriesTitle}${release.seriesYear ?? ''}`), ...widths] }
}
