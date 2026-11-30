import { describe, expect, test } from 'bun:test'
import { codecLabel, episodeRanges, isSeriesMediaCheck } from '../src/features/mediaChecks/mediaChecksModel'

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
