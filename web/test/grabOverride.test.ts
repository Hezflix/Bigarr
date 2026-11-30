import { describe, expect, test } from 'bun:test'
import { grabOverride, overriddenParts } from '../src/features/search/grabOverride'

const release = { qualityId: 4, languages: ['English'], releaseGroup: 'NTb', episodes: [{ id: 10 }, { id: 11 }] }

describe('grab override', () => {
  test('a choice left as parsed sends nothing', () => {
    expect(grabOverride(release, { qualityId: 4, languages: ['English'], episodeIds: [11, 10] })).toEqual({})
    expect(overriddenParts({})).toEqual([])
  })

  test('only what differs from the parse is sent', () => {
    expect(grabOverride(release, { qualityId: 7, languages: ['English'] })).toEqual({ qualityId: 7 })
    expect(grabOverride(release, { qualityId: 4, languages: ['French', 'English'] })).toEqual({ languages: ['French', 'English'] })
    expect(grabOverride(release, { qualityId: 4, languages: ['English'], episodeIds: [12] })).toEqual({ episodesOverridden: true })
  })

  test('a release group is sent trimmed, only when it differs from the title\'s', () => {
    expect(grabOverride(release, { qualityId: 4, languages: ['English'], releaseGroup: ' FLUX ' })).toEqual({ releaseGroup: 'FLUX' })
    expect(grabOverride(release, { qualityId: 4, languages: ['English'], releaseGroup: 'NTb' })).toEqual({})
    expect(grabOverride(release, { qualityId: 4, languages: ['English'], releaseGroup: '  ' })).toEqual({})
    expect(grabOverride({ ...release, releaseGroup: null }, { qualityId: 4, languages: ['English'], releaseGroup: 'FLUX' })).toEqual({ releaseGroup: 'FLUX' })
  })

  test('no quality and no language mean as the title says', () => {
    expect(grabOverride(release, { qualityId: 0, languages: [] })).toEqual({})
  })

  test('episodes picked for a release matching none are an override', () => {
    expect(grabOverride({ ...release, episodes: [] }, { qualityId: 4, languages: ['English'], episodeIds: [10] })).toEqual({ episodesOverridden: true })
  })

  test('the parts overridden are named in order', () => {
    expect(overriddenParts({ episodesOverridden: true, releaseGroup: 'FLUX', languages: ['French'], qualityId: 7 })).toEqual(['quality', 'languages', 'releaseGroup', 'episodes'])
  })
})
