/** The checks of the series media checks page, in tab order. The films' page has a single one. */
export const SERIES_MEDIA_CHECKS = ['seasonCodecs', 'seasonGroups', 'seriesCodecs', 'seasonGaps'] as const

export type SeriesMediaCheck = (typeof SERIES_MEDIA_CHECKS)[number]

export const isSeriesMediaCheck = (value: unknown): value is SeriesMediaCheck => typeof value === 'string' && (SERIES_MEDIA_CHECKS as readonly string[]).includes(value)

export const MIN_VOTES_CHOICES = [250, 500, 1000, 2000, 5000, 10000] as const

export const YEARS_CHOICES = [3, 5, 10, 15, 20] as const

/** The API's codec families as people say them: h264 is H.264, h265 is HEVC; anything else reads as it is. */
export function codecLabel(codec: string): string {
  if (codec === 'h264') return 'H.264'
  if (codec === 'h265') return 'HEVC'
  return codec
}

/** `[1, 2, 3, 5]` gives `E01–E03, E05`: runs of following episodes fold into a range. */
export function episodeRanges(episodes: readonly number[]): string {
  const sorted = [...new Set(episodes)].sort((a, b) => a - b)
  const code = (n: number) => `E${String(n).padStart(2, '0')}`
  const parts: string[] = []
  for (let i = 0; i < sorted.length; i++) {
    const start = sorted[i]
    while (i + 1 < sorted.length && sorted[i + 1] === sorted[i] + 1) i++
    parts.push(sorted[i] === start ? code(start) : `${code(start)}–${code(sorted[i])}`)
  }
  return parts.join(', ')
}
