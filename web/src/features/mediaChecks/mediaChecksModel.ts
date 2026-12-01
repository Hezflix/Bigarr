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

/** A table's order: a column and its direction. */
export type Sort<K extends string> = { key: K; direction: 'asc' | 'desc' }

/**
 * A click on a header: the sorted column flips, another starts on its natural way (`descendingFirst`: the biggest
 * first, for numbers; the others A to Z). With no order yet (the API's), the column starts on its natural way too.
 */
export function nextSort<K extends string>(sort: Sort<K> | null, key: K, descendingFirst: ReadonlySet<K>): Sort<K> {
  if (sort?.key === key) return { key, direction: sort.direction === 'asc' ? 'desc' : 'asc' }
  return { key, direction: descendingFirst.has(key) ? 'desc' : 'asc' }
}

type SortValue = string | number | null

/** What a row sorts on for a column: one value, or a value and the tie-breakers after it. */
export type SortValues = SortValue | readonly [SortValue, ...SortValue[]]

const text = (a: string, b: string) => a.localeCompare(b, undefined, { sensitivity: 'base', numeric: true })

const compareValues = (x: SortValue, y: SortValue): number => {
  if (typeof x === 'number' && typeof y === 'number') return x - y
  return text(String(x), String(y))
}

/**
 * The rows in the given order; null keeps the API's. The first value follows the direction; the tie-breakers after it
 * always go up, A to Z. A row without the first value (a null) goes last either way; full ties keep the API's order.
 */
export function sortRows<T, K extends string>(items: readonly T[], sort: Sort<K> | null, values: (item: T, key: K) => SortValues): T[] {
  if (!sort) return [...items]
  const sign = sort.direction === 'asc' ? 1 : -1
  const list = (item: T): readonly SortValue[] => {
    const v = values(item, sort.key)
    return Array.isArray(v) ? v : [v as SortValue]
  }
  return [...items].sort((a, b) => {
    const [x, ...xs] = list(a)
    const [y, ...ys] = list(b)
    if (x === null || y === null) {
      if (x !== y) return x === null ? 1 : -1
    } else {
      const first = sign * compareValues(x, y)
      if (first) return first
    }
    for (let i = 0; i < Math.min(xs.length, ys.length); i++) {
      const [p, q] = [xs[i], ys[i]]
      if (p === null || q === null) {
        if (p !== q) return p === null ? 1 : -1
        continue
      }
      const next = compareValues(p, q)
      if (next) return next
    }
    return 0
  })
}

/** The columns the popular films table sorts on. */
export const POPULAR_SORT_KEYS = ['title', 'version', 'codec', 'quality', 'group', 'size', 'votes', 'rating'] as const

export type PopularSortKey = (typeof POPULAR_SORT_KEYS)[number]

export type PopularSort = Sort<PopularSortKey>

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

const popularDescendingFirst: ReadonlySet<PopularSortKey> = new Set(['quality', 'size', 'votes', 'rating'])

export const nextPopularSort = (sort: PopularSort, key: PopularSortKey): PopularSort => nextSort(sort, key, popularDescendingFirst)

/** A quality's resolution, from its name ("Bluray-1080p" gives 1080); 0 when the name has none. */
function resolution(quality: string): number {
  const match = /(\d{3,4})p\b/i.exec(quality)
  return match ? Number(match[1]) : 0
}

/** The popular films in the given order. Quality sorts on the resolution, then on the name; a title, then on its year. */
export function sortPopular<T extends PopularSortable>(items: readonly T[], sort: PopularSort): T[] {
  return sortRows(items, sort, (item, key): SortValues => {
    switch (key) {
      case 'title':
        return [item.title, item.year ?? 0]
      case 'version':
        return item.versionName
      case 'codec':
        return item.codec
      case 'quality':
        return item.quality ? [resolution(item.quality), item.quality] : null
      case 'group':
        return item.releaseGroup ?? null
      case 'size':
        return item.size
      case 'votes':
        return item.tmdbVotes
      case 'rating':
        return item.tmdbRating
    }
  })
}

/** What the series sorts read of a line's series version. */
type SortableSeries = { title: string; year?: number | null; versionName: string }

const seriesValues = (series: SortableSeries): [string, number, string] => [series.title, series.year ?? 0, series.versionName]

/** The columns of the two "a season mixes values" tables (codecs, release groups). */
export type SeasonMixSortKey = 'series' | 'season' | 'split'

const seasonMixDescendingFirst: ReadonlySet<SeasonMixSortKey> = new Set(['split'])

export const nextSeasonMixSort = (sort: Sort<SeasonMixSortKey> | null, key: SeasonMixSortKey) => nextSort(sort, key, seasonMixDescendingFirst)

/** The files outside a season's main value (its first bucket): the ones to replace. */
export const oddFiles = (buckets: readonly { files: number }[]): number => buckets.slice(1).reduce((sum, b) => sum + b.files, 0)

/** Seasons mixing values; "split" sorts on the files outside the main value. */
export function sortSeasonMixes<T extends { series: SortableSeries; seasonNumber: number; buckets: readonly { files: number }[] }>(items: readonly T[], sort: Sort<SeasonMixSortKey> | null): T[] {
  return sortRows(items, sort, (item, key): SortValues => {
    switch (key) {
      case 'series':
        return [...seriesValues(item.series), item.seasonNumber]
      case 'season':
        return [item.seasonNumber, ...seriesValues(item.series)]
      case 'split':
        return [oddFiles(item.buckets), ...seriesValues(item.series), item.seasonNumber]
    }
  })
}

/** The columns of the "a series' seasons are in different codecs" table. */
export type SeriesCodecSortKey = 'series' | 'seasons'

const seriesCodecDescendingFirst: ReadonlySet<SeriesCodecSortKey> = new Set(['seasons'])

export const nextSeriesCodecSort = (sort: Sort<SeriesCodecSortKey> | null, key: SeriesCodecSortKey) => nextSort(sort, key, seriesCodecDescendingFirst)

type SeasonCodecs = { codecs: readonly { value?: string | null }[] }

/** A series' main codec: the one most of its seasons are mainly in. */
export function mainCodec(seasons: readonly SeasonCodecs[]): string {
  const counts = new Map<string, number>()
  for (const season of seasons) counts.set(season.codecs[0].value ?? '', (counts.get(season.codecs[0].value ?? '') ?? 0) + 1)
  return [...counts.entries()].sort((a, b) => b[1] - a[1])[0][0]
}

/** The seasons mainly in another codec than the series' main one. */
export const oddSeasons = (seasons: readonly SeasonCodecs[]): number => {
  const main = mainCodec(seasons)
  return seasons.filter((s) => (s.codecs[0].value ?? '') !== main).length
}

/** Series mixing codecs; "seasons" sorts on the seasons in the odd codec. */
export function sortSeriesCodecs<T extends { series: SortableSeries; seasons: readonly SeasonCodecs[] }>(items: readonly T[], sort: Sort<SeriesCodecSortKey> | null): T[] {
  return sortRows(items, sort, (item, key): SortValues => (key === 'series' ? seriesValues(item.series) : [oddSeasons(item.seasons), ...seriesValues(item.series)]))
}

/** The columns of the season gaps table. */
export type SeasonGapSortKey = 'series' | 'season' | 'missing' | 'present'

const seasonGapDescendingFirst: ReadonlySet<SeasonGapSortKey> = new Set(['missing', 'present'])

export const nextSeasonGapSort = (sort: Sort<SeasonGapSortKey> | null, key: SeasonGapSortKey) => nextSort(sort, key, seasonGapDescendingFirst)

/** Seasons with holes; "missing" and "present" sort on how many episodes. */
export function sortSeasonGaps<T extends { series: SortableSeries; seasonNumber: number; missing: readonly unknown[]; present: readonly number[] }>(items: readonly T[], sort: Sort<SeasonGapSortKey> | null): T[] {
  return sortRows(items, sort, (item, key): SortValues => {
    const rest = [...seriesValues(item.series), item.seasonNumber] as const
    switch (key) {
      case 'series':
        return rest
      case 'season':
        return [item.seasonNumber, ...seriesValues(item.series)]
      case 'missing':
        return [item.missing.length, ...rest]
      case 'present':
        return [item.present.length, ...rest]
    }
  })
}
