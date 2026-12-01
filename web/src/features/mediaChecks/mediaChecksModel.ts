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

/** The columns the popular films table sorts on. */
export const POPULAR_SORT_KEYS = ['title', 'version', 'codec', 'quality', 'group', 'size', 'votes', 'rating'] as const

export type PopularSortKey = (typeof POPULAR_SORT_KEYS)[number]

export type PopularSort = { key: PopularSortKey; direction: 'asc' | 'desc' }

/** The API's order: the most voted first. */
export const POPULAR_DEFAULT_SORT: PopularSort = { key: 'votes', direction: 'desc' }

/** What the popular films sort reads from a row. */
export type PopularSortable = {
  title: string
  year?: number | null
  versionName: string
  codec: string
  quality?: string | null
  releaseGroup?: string | null
  size: number
  tmdbVotes: number
  tmdbRating: number
}

const descendingFirst: ReadonlySet<PopularSortKey> = new Set(['quality', 'size', 'votes', 'rating'])

/** A click on a header: the sorted column flips, another starts on its natural way (the biggest first for numbers and quality, A to Z for text). */
export function nextPopularSort(sort: PopularSort, key: PopularSortKey): PopularSort {
  if (sort.key === key) return { key, direction: sort.direction === 'asc' ? 'desc' : 'asc' }
  return { key, direction: descendingFirst.has(key) ? 'desc' : 'asc' }
}

/** A quality's resolution, from its name ("Bluray-1080p" gives 1080); 0 when the name has none. */
function resolution(quality: string): number {
  const match = /(\d{3,4})p\b/i.exec(quality)
  return match ? Number(match[1]) : 0
}

const text = (a: string, b: string) => a.localeCompare(b, undefined, { sensitivity: 'base', numeric: true })

/**
 * The popular films in the given order. A row without the sorted value (no quality, no release group) goes last
 * either way; ties keep the API's order. Quality sorts on the resolution, then on the name from A to Z either way.
 */
export function sortPopular<T extends PopularSortable>(items: readonly T[], sort: PopularSort): T[] {
  const value = (item: T): string | number | null => {
    switch (sort.key) {
      case 'title':
        return item.title
      case 'version':
        return item.versionName
      case 'codec':
        return item.codec
      case 'quality':
        return item.quality ?? null
      case 'group':
        return item.releaseGroup ?? null
      case 'size':
        return item.size
      case 'votes':
        return item.tmdbVotes
      case 'rating':
        return item.tmdbRating
    }
  }
  const sign = sort.direction === 'asc' ? 1 : -1
  const compare = (a: T, b: T): number => {
    const x = value(a)
    const y = value(b)
    if (x === null || y === null) return x === y ? 0 : x === null ? 1 : -1
    if (typeof x === 'number' && typeof y === 'number') return sign * (x - y)
    if (sort.key === 'quality') return sign * (resolution(String(x)) - resolution(String(y))) || text(String(x), String(y))
    if (sort.key === 'title') return sign * (text(String(x), String(y)) || (a.year ?? 0) - (b.year ?? 0))
    return sign * text(String(x), String(y))
  }
  return [...items].sort(compare)
}
