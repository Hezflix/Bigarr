import { codecLabel, episodeRanges } from './mediaChecksModel'

/** Up to this many rows, the table mounts them all: it is quick, and the browser's find-in-page reaches every row. */
export const ALL_MOUNTED = 100

/** What a row will take before it is mounted: its height in pixels, and how wide its texts are, the ones that set a column's width. */
export type RowSize = { height: number; widths: readonly number[] }

/** The poster's cell is the least a row takes; a cell with several lines can take more. */
const rowHeight = (lines: number) => Math.max(101, 13 + lines * 26)

type SizedSeries = { title: string; year?: number | null; versionName: string }

/** How wide a text is, in digits: near enough to tell which of two is the wider, without laying them out. */
export function textWidth(text: string): number {
  let width = 0
  for (const letter of text) width += /[iljtfrI .,:;'|!()-]/.test(letter) ? 0.5 : /[mwMW]/.test(letter) ? 1.5 : /[A-Z]/.test(letter) ? 1.2 : 1
  return width
}

const titleWidth = (title: string, year?: number | null) => textWidth(year ? `${title} (${year})` : title)

const seriesWidth = (series: SizedSeries) => titleWidth(series.title, series.year) + textWidth(series.versionName)

const longest = (lines: readonly number[]) => lines.reduce((a, b) => Math.max(a, b), 0)

export const seasonMixSize = (item: { series: SizedSeries; seasonNumber: number; buckets: readonly { value: string | null; files: number; episodes: readonly number[] }[] }): RowSize => ({
  height: rowHeight(item.buckets.length),
  widths: [seriesWidth(item.series), textWidth(String(item.seasonNumber)), longest(item.buckets.map((b) => textWidth(`${codecLabel(b.value ?? '')}${b.files}${episodeRanges(b.episodes)}`)))],
})

export const seriesCodecSize = (item: { series: SizedSeries; seasons: readonly { codecs: readonly unknown[] }[] }): RowSize => ({
  height: rowHeight(1),
  widths: [seriesWidth(item.series), item.seasons.reduce((sum, s) => sum + s.codecs.length, 0)],
})

/** An episode's line can wrap between its title and "unmonitored": the title alone counts, and the whole line. */
export const seasonGapSize = (item: { series: SizedSeries; seasonNumber: number; missing: readonly { title: string | null; monitored: boolean }[]; present: readonly number[] }): RowSize => ({
  height: rowHeight(item.missing.length),
  widths: [seriesWidth(item.series), textWidth(String(item.seasonNumber)), longest(item.missing.map((e) => textWidth(e.title ?? ''))), longest(item.missing.map((e) => textWidth(e.title ?? '') + (e.monitored ? 0 : 12))), textWidth(episodeRanges(item.present))],
})

export const popularSize = (item: { title: string; year?: number | null; versionName: string; codec: string; quality?: string | null; releaseGroup?: string | null }): RowSize => ({
  height: rowHeight(1),
  widths: [titleWidth(item.title, item.year), textWidth(item.versionName), textWidth(item.codec), textWidth(item.quality ?? ''), textWidth(item.releaseGroup ?? '')],
})

export const seasonKey = (item: { series: { versionId: number }; seasonNumber: number }) => `${item.series.versionId}-${item.seasonNumber}`

export const seriesCodecKey = (item: { series: { versionId: number } }) => String(item.series.versionId)

export const popularKey = (item: { versionId: number }) => String(item.versionId)

/** For each of the widths, the index of the row with the widest text: the first one on a tie. */
export function widestRows(sizes: readonly RowSize[]): number[] {
  const widest: number[] = []
  sizes.forEach(({ widths }, index) => {
    widths.forEach((width, column) => {
      if (widest[column] === undefined || width > sizes[widest[column]].widths[column]) widest[column] = index
    })
  })
  return [...new Set(widest)]
}

/** The indexes of the last rows, about as many as a window shows. */
export const lastRows = (count: number) => Array.from({ length: Math.min(20, count) }, (_, i) => count - 1 - i)

/**
 * The indexes to mount, in order: the rows near the viewport, the `always` ones, and the rows in use with the row
 * before and after each, so that Tab goes on from one even after it was scrolled away.
 */
export function mountedRows(near: readonly number[], count: number, always: readonly number[], used: readonly number[]): number[] {
  if (count <= ALL_MOUNTED) return Array.from({ length: count }, (_, index) => index)
  const mounted = new Set([...near, ...always, ...used.flatMap((index) => [index - 1, index, index + 1])])
  return [...mounted].filter((index) => index >= 0 && index < count).sort((a, b) => a - b)
}
