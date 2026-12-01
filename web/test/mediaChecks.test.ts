import { describe, expect, test } from 'bun:test'
import { codecLabel, episodeRanges, isSeriesMediaCheck, nextPopularSort, POPULAR_DEFAULT_SORT, type PopularSortable, sortPopular } from '../src/features/mediaChecks/mediaChecksModel'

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
