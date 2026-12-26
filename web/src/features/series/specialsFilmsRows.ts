import type { SeriesFilmFileInfo, SeriesFilmReviewRow } from '@/api/client'
import { type RowSize, textWidth } from '@/features/mediaChecks/checkRowsModel'
import { linesOf } from '@/lib/rowText'

export const specialRowKey = (row: SeriesFilmReviewRow) => String(row.episodeId)

/**
 * A row of the table: its texts are cut to one line, so only the state's column has several heights, and only the
 * states and their buttons set a width: one row of each kind stays drawn.
 */
export const specialRowSize = (row: SeriesFilmReviewRow): RowSize => ({
  height: 17 + Math.max(38, 22 + (row.confidence ? 20 : 0) + (row.linkError ? 20 : 0)),
  widths: [row.state === 'suggested', row.state === 'dismissed', row.state === 'linked', row.confidence === 'flagged', row.confidence === 'likely', row.linkError !== null].map(Number),
})

/** A file's facts, on a card: one line, or two for the long ones. */
const fileLines = (file: SeriesFilmFileInfo | null | undefined) => (file ? linesOf(textWidth(`${file.quality ?? ''}1920×1080${file.videoCodec ?? ''}${file.dynamicRange ?? ''}00.00 GB${file.releaseGroup ?? ''}`), 34) : 1)

/** A card, on a phone: its texts wrap. The plan unfolds in a card in use, which stays drawn. */
export const specialCardSize = (row: SeriesFilmReviewRow): RowSize => ({
  height:
    113 +
    20 * linesOf(textWidth(`${row.label} ${row.title}`), 25) +
    16 * linesOf(textWidth(row.seriesTitle), 30) +
    (row.placementLabel || row.runtime ? 16 : 0) +
    20 * linesOf(textWidth(row.filmTitle ?? ''), 34) +
    16 * (fileLines(row.specialFiles[0]) + fileLines(row.filmFile)),
  widths: [],
})
