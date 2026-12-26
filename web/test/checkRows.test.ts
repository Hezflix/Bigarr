import { describe, expect, test } from 'bun:test'
import { ALL_MOUNTED, lastRows, mountedRows, popularSize, type RowSize, seasonGapSize, seasonKey, seasonMixSize, seriesCodecSize, textWidth, widestRows } from '../src/features/mediaChecks/checkRowsModel'

const size = (...widths: number[]): RowSize => ({ height: 101, widths })
const series = { title: 'Dark', year: 2017, versionName: '1080p' }

describe('rows mounted in a check table', () => {
  test('mounts every row of a short list, wherever the page is scrolled', () => {
    expect(mountedRows([], 3, [2], [])).toEqual([0, 1, 2])
    expect(mountedRows([0], ALL_MOUNTED, [], [])).toHaveLength(ALL_MOUNTED)
  })

  test('mounts only the rows near the viewport and the kept ones of a long list, in order and once', () => {
    expect(mountedRows([50, 51, 52], 2000, [1999, 7, 51], [])).toEqual([7, 50, 51, 52, 1999])
  })

  test('keeps a row in use with its neighbours, so Tab goes on from it', () => {
    expect(mountedRows([50], 2000, [], [900])).toEqual([50, 899, 900, 901])
  })

  test('keeps the last rows, so the bottom of the page is known', () => {
    expect(mountedRows([0], 2000, lastRows(2000), [])).toEqual([0, ...Array.from({ length: 20 }, (_, i) => 1980 + i)])
    expect(lastRows(3)).toEqual([2, 1, 0])
    expect(lastRows(0)).toEqual([])
  })

  test('never mounts a row out of the list', () => {
    expect(mountedRows([0], 2000, [], [0, 1999])).toEqual([0, 1, 1998, 1999])
    expect(mountedRows([], 0, [-1], [])).toEqual([])
  })

  test('finds the widest row of each column, the first one on a tie', () => {
    expect(widestRows([size(4, 1), size(9, 1), size(9, 6)])).toEqual([1, 2])
    expect(widestRows([size(4, 1), size(2, 0)])).toEqual([0])
    expect(widestRows([])).toEqual([])
  })
})

describe('row sizes', () => {
  test('a row is as high as its poster, until its lines are higher', () => {
    const bucket = { value: 'h264', files: 2, episodes: [1, 2] }
    expect(seasonMixSize({ series, seasonNumber: 12, buckets: [bucket, bucket] }).height).toBe(101)
    expect(seasonMixSize({ series, seasonNumber: 12, buckets: Array(6).fill(bucket) }).height).toBe(169)
  })

  test('compares texts on how wide they are, not on their number of letters', () => {
    expect(textWidth('Swamp Women')).toBeGreaterThan(textWidth('Little Lilies'))
    expect(textWidth('E01–E10')).toBeGreaterThan(textWidth('E01'))
    expect(textWidth('')).toBe(0)
  })

  test('a column counts its widest line, as it reads', () => {
    const buckets = [
      { value: 'h265', files: 8, episodes: [1, 2, 3, 4, 5, 6, 7, 8] },
      { value: 'h264', files: 3, episodes: [9, 11, 13] },
    ]
    const dark = textWidth('Dark (2017)') + textWidth('1080p')
    expect(seasonMixSize({ series, seasonNumber: 12, buckets }).widths).toEqual([dark, 2, textWidth('H.2643E09, E11, E13')])
    const missing = [
      { title: 'Secrets', monitored: true },
      { title: 'Lies', monitored: false },
    ]
    expect(seasonGapSize({ series, seasonNumber: 3, missing, present: [1, 2, 3] }).widths).toEqual([dark, 1, textWidth('Secrets'), textWidth('Lies') + 12, textWidth('E01–E03')])
    expect(seriesCodecSize({ series, seasons: [{ codecs: [1, 2] }, { codecs: [1] }] }).widths).toEqual([dark, 3])
    expect(popularSize({ title: 'Heat', year: null, versionName: '4K', codec: 'h264', quality: null, releaseGroup: 'GRP' }).widths).toEqual([textWidth('Heat'), textWidth('4K'), 4, 0, textWidth('GRP')])
  })

  test('a season has its own key in each version of a series', () => {
    expect(seasonKey({ series: { versionId: 12 }, seasonNumber: 3 })).toBe('12-3')
  })
})
