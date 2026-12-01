import { describe, expect, test } from 'bun:test'
import {
  codecLabel,
  episodeRanges,
  isSeriesMediaCheck,
  mainCodec,
  nextPopularSort,
  nextSeasonGapSort,
  nextSeasonMixSort,
  oddFiles,
  oddSeasons,
  POPULAR_DEFAULT_SORT,
  type PopularSortable,
  sortPopular,
  sortSeasonGaps,
  sortSeasonMixes,
  sortSeriesCodecs,
} from '../src/features/mediaChecks/mediaChecksModel'

describe('media checks', () => {
  test('folds following episodes into ranges', () => {
    expect(episodeRanges([1, 2, 3, 5])).toBe('E01–E03, E05')
    expect(episodeRanges([7])).toBe('E07')
    expect(episodeRanges([4, 2, 2, 3, 10, 11])).toBe('E02–E04, E10–E11')
    expect(episodeRanges([])).toBe('')
  })

  test('names the codec families as people say them', () => {
    expect(codecLabel('h264')).toBe('H.264')
    expect(codecLabel('h265')).toBe('HEVC')
    expect(codecLabel('AV1')).toBe('AV1')
  })

  test('accepts only the known checks from the address', () => {
    expect(isSeriesMediaCheck('seriesCodecs')).toBe(true)
    expect(isSeriesMediaCheck('seasonGaps')).toBe(true)
    expect(isSeriesMediaCheck('popularH264')).toBe(false)
    expect(isSeriesMediaCheck(undefined)).toBe(false)
  })
})

describe('popular films sort', () => {
  const row = (title: string, rest: Partial<PopularSortable> = {}): PopularSortable => ({
    title,
    year: 2020,
    versionName: '1080p',
    codec: 'h264',
    quality: 'Bluray-1080p',
    releaseGroup: 'GRP',
    size: 10,
    tmdbVotes: 1000,
    tmdbRating: 7,
    ...rest,
  })
  const titles = (items: PopularSortable[]) => items.map((i) => i.title)

  test('sorts quality on the resolution, not the name', () => {
    const items = [row('A', { quality: 'WEBDL-720p' }), row('B', { quality: 'Bluray-2160p' }), row('C', { quality: 'Bluray-1080p' }), row('D', { quality: 'WEBDL-1080p' })]
    expect(titles(sortPopular(items, { key: 'quality', direction: 'desc' }))).toEqual(['B', 'C', 'D', 'A'])
    expect(titles(sortPopular(items, { key: 'quality', direction: 'asc' }))).toEqual(['A', 'C', 'D', 'B'])
  })

  test('puts a row without the value last either way', () => {
    const items = [row('A', { releaseGroup: null }), row('B', { releaseGroup: 'ZZZ' }), row('C', { releaseGroup: 'AAA' })]
    expect(titles(sortPopular(items, { key: 'group', direction: 'asc' }))).toEqual(['C', 'B', 'A'])
    expect(titles(sortPopular(items, { key: 'group', direction: 'desc' }))).toEqual(['B', 'C', 'A'])
  })

  test('sorts numbers as numbers and keeps the order of ties', () => {
    const items = [row('A', { size: 9 }), row('B', { size: 100 }), row('C', { size: 9 })]
    expect(titles(sortPopular(items, { key: 'size', direction: 'desc' }))).toEqual(['B', 'A', 'C'])
    expect(titles(sortPopular(items, { key: 'size', direction: 'asc' }))).toEqual(['A', 'C', 'B'])
  })

  test('orders titles A to Z, the same title by year', () => {
    const items = [row('dune', { year: 2024 }), row('Arrival'), row('Dune', { year: 2021 })]
    expect(sortPopular(items, { key: 'title', direction: 'asc' }).map((i) => `${i.title} ${i.year}`)).toEqual(['Arrival 2020', 'Dune 2021', 'dune 2024'])
  })

  test('a header click flips its column, another starts on its natural way', () => {
    expect(nextPopularSort(POPULAR_DEFAULT_SORT, 'votes')).toEqual({ key: 'votes', direction: 'asc' })
    expect(nextPopularSort(POPULAR_DEFAULT_SORT, 'title')).toEqual({ key: 'title', direction: 'asc' })
    expect(nextPopularSort(POPULAR_DEFAULT_SORT, 'size')).toEqual({ key: 'size', direction: 'desc' })
    expect(nextPopularSort(POPULAR_DEFAULT_SORT, 'quality')).toEqual({ key: 'quality', direction: 'desc' })
  })
})

describe('series media checks sort', () => {
  const series = (title: string, year = 2010) => ({ title, year, versionName: '1080p' })
  const bucket = (value: string, files: number) => ({ value, files })

  test('keeps the API order until a header is clicked', () => {
    const items = [{ series: series('B'), seasonNumber: 1, buckets: [] }, { series: series('A'), seasonNumber: 1, buckets: [] }]
    expect(sortSeasonMixes(items, null).map((i) => i.series.title)).toEqual(['B', 'A'])
    expect(nextSeasonMixSort(null, 'split')).toEqual({ key: 'split', direction: 'desc' })
    expect(nextSeasonMixSort(null, 'series')).toEqual({ key: 'series', direction: 'asc' })
  })

  test('sorts mixed seasons on the files outside the main value, then by series and season', () => {
    const items = [
      { series: series('B'), seasonNumber: 2, buckets: [bucket('h265', 8), bucket('h264', 2)] },
      { series: series('A'), seasonNumber: 1, buckets: [bucket('h265', 5), bucket('h264', 3), bucket('AV1', 2)] },
      { series: series('A'), seasonNumber: 3, buckets: [bucket('h264', 9), bucket('h265', 2)] },
    ]
    const key = (i: (typeof items)[number]) => `${i.series.title}${i.seasonNumber}`
    expect(sortSeasonMixes(items, { key: 'split', direction: 'desc' }).map(key)).toEqual(['A1', 'A3', 'B2'])
    expect(sortSeasonMixes(items, { key: 'split', direction: 'asc' }).map(key)).toEqual(['A3', 'B2', 'A1'])
    expect(sortSeasonMixes(items, { key: 'season', direction: 'desc' }).map(key)).toEqual(['A3', 'B2', 'A1'])
    expect(oddFiles(items[1].buckets)).toBe(5)
  })

  test('counts the seasons outside the series main codec', () => {
    const season = (codec: string) => ({ codecs: [{ value: codec }] })
    const mostlyHevc = { series: series('Mostly HEVC'), seasons: [season('h265'), season('h265'), season('h264')] }
    const half = { series: series('Half'), seasons: [season('h264'), season('h264'), season('h265'), season('h265'), season('AV1')] }
    expect(mainCodec(mostlyHevc.seasons)).toBe('h265')
    expect(oddSeasons(mostlyHevc.seasons)).toBe(1)
    expect(oddSeasons(half.seasons)).toBe(3)
    expect(sortSeriesCodecs([mostlyHevc, half], { key: 'seasons', direction: 'desc' }).map((i) => i.series.title)).toEqual(['Half', 'Mostly HEVC'])
    expect(sortSeriesCodecs([mostlyHevc, half], { key: 'series', direction: 'asc' }).map((i) => i.series.title)).toEqual(['Half', 'Mostly HEVC'])
  })

  test('sorts season gaps on the missing and present counts', () => {
    const gap = (title: string, missing: number, present: number) => ({ series: series(title), seasonNumber: 1, missing: Array(missing).fill(0), present: Array.from({ length: present }, (_, i) => i + 1) })
    const items = [gap('A', 1, 10), gap('B', 4, 2), gap('C', 2, 6)]
    expect(sortSeasonGaps(items, nextSeasonGapSort(null, 'missing')).map((i) => i.series.title)).toEqual(['B', 'C', 'A'])
    expect(sortSeasonGaps(items, nextSeasonGapSort(null, 'present')).map((i) => i.series.title)).toEqual(['A', 'C', 'B'])
  })
})
