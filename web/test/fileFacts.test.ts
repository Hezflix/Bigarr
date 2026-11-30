import { describe, expect, test } from 'bun:test'
import { changedFacts, type FileFacts, sharedFacts } from '../src/features/library/fileFacts'

const file = (facts: Partial<FileFacts> = {}): FileFacts => ({ releaseGroup: 'GRP', qualityId: 7, languages: ['English'], ...facts })

describe('shared file facts', () => {
  test('keeps what every file agrees on', () => {
    expect(sharedFacts([file(), file()])).toEqual({ releaseGroup: 'GRP', qualityId: 7, languages: ['English'] })
  })

  test('leaves undefined what the files differ on', () => {
    const shared = sharedFacts([file(), file({ releaseGroup: 'OTHER', qualityId: 3 })])
    expect(shared).toEqual({ releaseGroup: undefined, qualityId: undefined, languages: ['English'] })
  })

  test('an absent release group is shared as none', () => {
    expect(sharedFacts([file({ releaseGroup: null }), file({ releaseGroup: null })]).releaseGroup).toBeNull()
  })

  test('the order of the languages counts', () => {
    expect(sharedFacts([file({ languages: ['English', 'French'] }), file({ languages: ['French', 'English'] })]).languages).toBeUndefined()
  })

  test('no file shares nothing', () => {
    expect(sharedFacts([])).toEqual({})
  })
})

describe('changed file facts', () => {
  const mixed = { releaseGroup: undefined, qualityId: undefined, languages: undefined }

  test('a field kept on its mixed value is left out', () => {
    expect(changedFacts(mixed, mixed)).toEqual({})
  })

  test('a field set over mixed values is sent', () => {
    expect(changedFacts(mixed, { releaseGroup: ' NEW ', qualityId: 4, languages: [] })).toEqual({ releaseGroup: 'NEW', qualityId: 4, languages: [] })
  })

  test("a blank group over mixed groups keeps each file's group", () => {
    expect(changedFacts(mixed, { releaseGroup: '  ' })).toEqual({})
  })

  test('a blank group over a common group clears it', () => {
    expect(changedFacts({ releaseGroup: 'GRP' }, { releaseGroup: '' })).toEqual({ releaseGroup: '' })
  })

  test('a field back on the common value is left out', () => {
    const shared = { releaseGroup: 'GRP', qualityId: 7, languages: ['English'] }
    expect(changedFacts(shared, { releaseGroup: ' GRP ', qualityId: 7, languages: ['English'] })).toEqual({})
    expect(changedFacts({ ...shared, releaseGroup: null }, { ...shared, releaseGroup: '  ' })).toEqual({})
  })

  test('only the field changed is sent', () => {
    const shared = { releaseGroup: 'GRP', qualityId: 7, languages: ['English'] }
    expect(changedFacts(shared, { ...shared, languages: ['English', 'French'] })).toEqual({ languages: ['English', 'French'] })
  })
})
