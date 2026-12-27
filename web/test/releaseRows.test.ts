import { describe, expect, test } from 'bun:test'
import type { Release, SeriesRelease } from '../src/api/client'
import { ALL_MOUNTED, filmWidths, mountedRows, rowKeys, rowHeight, seriesWidths, textWidth, widestRows } from '../src/features/search/releaseRowsModel'

const release = (index: number, rest: Partial<Release> = {}) =>
  ({
    indexerId: 1,
    guid: `g${index}`,
    title: 'Dune.2021.1080p',
    indexer: 'Bench',
    size: 1000,
    seeders: 5,
    leechers: 1,
    publishDate: '2020-01-01T00:00:00Z',
    flags: 'none',
    quality: 'WEBDL-1080p',
    languages: ['English'],
    customFormats: [],
    versions: [{ versionId: 1, versionName: 'HD', approved: true, customFormatScore: 0, rejections: [] }],
    picks: [],
    ...rest,
  }) as unknown as Release

const list = (count: number) => Array.from({ length: count }, (_, index) => release(index))

const last = Array.from({ length: 10 }, (_, i) => 1990 + i)

describe('rows mounted in the search results', () => {
  test('mounts every row of a short list, wherever it is scrolled', () => {
    expect(mountedRows([], 3, [], -1)).toEqual([0, 1, 2])
    expect(mountedRows([0], ALL_MOUNTED, [], -1)).toHaveLength(ALL_MOUNTED)
  })

  test('mounts the rows near the visible part, the kept ones and both ends of a long list, in order and once', () => {
    expect(mountedRows([50, 51, 52], 2000, [900, 51], -1)).toEqual([0, 50, 51, 52, 900, ...last])
  })

  test('keeps the row in use with its neighbours, so Tab goes on from it', () => {
    expect(mountedRows([50], 2000, [], 900)).toEqual([0, 50, 899, 900, 901, ...last])
    expect(mountedRows([50], 2000, [], 0)).toEqual([0, 1, 50, ...last])
    expect(mountedRows([50], 2000, [], 1999)).toEqual([0, 50, ...last])
  })
})

describe('height of a row before it is mounted', () => {
  test('is its title and badges, until its versions take more', () => {
    const version = release(0).versions[0]
    expect(rowHeight(release(0))).toBe(63)
    expect(rowHeight(release(0, { versions: [version, version, version, version] }))).toBe(109)
  })
})

describe('keys of the rows', () => {
  test('are the releases, told apart by indexer', () => {
    expect(rowKeys([release(1), release(1, { indexerId: 2 })])).toEqual(['1:g1', '2:g1'])
  })

  test('stay unique when an indexer lists a release twice', () => {
    expect(rowKeys([release(1), release(2), release(1), release(1)])).toEqual(['1:g1', '1:g2', '1:g1#1', '1:g1#2'])
  })
})

describe('releases that set the column widths', () => {
  test('the widest of each column, the first one on a tie', () => {
    const releases = list(300)
    releases[120] = release(120, { title: 'Dune.2021.2160p.WEB-DL.DDP5.1.Atmos.H.265' })
    releases[200] = release(200, { indexer: 'A longer indexer' })
    releases[250] = release(250, { customFormats: ['Remux tier 1', 'Dolby Vision'] })
    expect(widestRows(releases, filmWidths).sort((a, b) => a - b)).toEqual([0, 120, 200, 250])
    expect(widestRows([], filmWidths)).toEqual([])
  })

  test('compares texts on how wide they are, not on their number of letters', () => {
    expect(textWidth('WAMMO')).toBeGreaterThan(textWidth('illicit'))
    expect(textWidth('')).toBe(0)
    expect(textWidth('東京')).toBe(2)
  })

  test('a series row counts its episodes, quality, languages and formats columns', () => {
    const base = { ...release(0), episodesLabel: 'S01E01', numbering: 'tvdb', held: false } as unknown as SeriesRelease
    const plain = seriesWidths(base)
    for (const change of [{ episodesLabel: 'S01E01-E10' }, { quality: 'WEBDL-1080p Proper' }, { languages: ['English', 'French'] }, { customFormats: ['HDR'] }]) {
      const widths = seriesWidths({ ...base, ...change } as SeriesRelease)
      expect(widths.filter((width, column) => width > plain[column])).toHaveLength(1)
    }
  })
})
