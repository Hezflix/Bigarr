import { describe, expect, test } from 'bun:test'
import { byName, merge, unmerge } from '../src/features/import/mergeParts'
import { moveToSeason, mostCommon, range, renumber, sharedSeries, tick } from '../src/features/import/seriesImportModel'

// Season 1: E01–E03 (ids 11–13); season 2: E01–E10 (ids 201–210).
const episodes = [
  ...[1, 2, 3].map((n) => ({ id: 10 + n, seasonNumber: 1, episodeNumber: n })),
  ...Array.from({ length: 10 }, (_, i) => ({ id: 201 + i, seasonNumber: 2, episodeNumber: i + 1 })),
]

describe('mostCommon', () => {
  test('the most frequent value, nulls ignored, first seen on a tie', () => {
    expect(mostCommon([3, null, 5, 5, 3, 5])).toBe(5)
    expect(mostCommon([3, 5])).toBe(3)
    expect(mostCommon([null, null])).toBeNull()
  })
})

describe('sharedSeries', () => {
  test('rows without a series count as the fallback', () => {
    expect(sharedSeries([{ seriesId: 1 }, { seriesId: null }], 1)).toBe(1)
    expect(sharedSeries([{ seriesId: 1 }, { seriesId: 2 }], 1)).toBeNull()
    expect(sharedSeries([{ seriesId: null }], null)).toBeNull()
  })
})

describe('renumber', () => {
  const files = [
    { path: '/d/bb.210.mkv', name: 'bb.210.mkv' },
    { path: '/d/bb.209.mkv', name: 'bb.209.mkv' },
  ]

  test('name order, one episode each from the start', () => {
    expect(renumber(files, episodes, 2, 9)).toEqual([
      { path: '/d/bb.209.mkv', episodeId: 209, seasonNumber: 2, episodeNumber: 9 },
      { path: '/d/bb.210.mkv', episodeId: 210, seasonNumber: 2, episodeNumber: 10 },
    ])
  })

  test('numbers in names sort as numbers', () => {
    const named = ['ep10.mkv', 'ep9.mkv', 'ep1.mkv'].map((n) => ({ path: n, name: n }))
    expect(renumber(named, episodes, 2, 1).map((r) => [r.path, r.episodeNumber])).toEqual([
      ['ep1.mkv', 1],
      ['ep9.mkv', 2],
      ['ep10.mkv', 3],
    ])
  })

  test('past the end of the season there is no episode', () => {
    expect(renumber(files, episodes, 1, 3).map((r) => r.episodeId)).toEqual([13, null])
  })
})

describe('moveToSeason', () => {
  test('same numbers in the other season', () => {
    expect(moveToSeason([11, 12], episodes, 2)).toEqual([201, 202])
  })

  test('numbers the season lacks are dropped, none left is null', () => {
    expect(moveToSeason([203, 210], episodes, 1)).toEqual([13])
    expect(moveToSeason([210], episodes, 1)).toBeNull()
    expect(moveToSeason([], episodes, 1)).toBeNull()
  })
})

describe('range', () => {
  const paths = ['a', 'b', 'c', 'd']
  test('both ends included, either direction', () => {
    expect(range(paths, 'b', 'd')).toEqual(['b', 'c', 'd'])
    expect(range(paths, 'd', 'b')).toEqual(['b', 'c', 'd'])
    expect(range(paths, 'x', 'c')).toEqual(['c'])
  })
})

describe('tick', () => {
  const paths = ['a', 'b', 'c', 'd', 'e']
  const rows = (...ticked: string[]) => Object.fromEntries(paths.map((p) => [p, { selected: ticked.includes(p), parts: [] as string[], partOf: null as string | null }]))
  const ticked = (all: ReturnType<typeof rows>) => paths.filter((p) => all[p].selected)

  test('a click turns its own row, every other row stays the same object', () => {
    const all = rows('a')
    const next = tick(all, paths, null, 'c')
    expect(ticked(next)).toEqual(['a', 'c'])
    for (const p of ['a', 'b', 'd', 'e']) expect(next[p]).toBe(all[p])
    expect(ticked(tick(next, paths, null, 'a'))).toEqual(['c'])
  })

  test('shift gives the whole range what the clicked row becomes, either direction', () => {
    expect(ticked(tick(rows('b'), paths, 'b', 'd'))).toEqual(['b', 'c', 'd'])
    expect(ticked(tick(rows('a', 'b', 'c', 'd'), paths, 'd', 'b'))).toEqual(['a'])
  })

  test('a range follows what happened to the other rows since: ticked, merged, unmerged', () => {
    const merged = merge(tick(tick(rows(), paths, null, 'b'), paths, null, 'c'), ['b', 'c'])
    const across = tick(merged, paths, 'a', 'e')
    expect(ticked(across)).toEqual(['a', 'b', 'd', 'e'])
    expect(across.c).toBe(merged.c)
    expect(ticked(tick(unmerge(merged, 'b'), paths, 'a', 'e'))).toEqual(paths)
  })

  test('a range from a row no longer in the table is the clicked row alone', () => {
    expect(ticked(tick(rows(), paths, 'gone', 'c'))).toEqual(['c'])
    expect(ticked(tick(merge(rows('a', 'b'), ['a', 'b']), paths, 'b', 'd'))).toEqual(['a', 'd'])
  })
})

describe('merge', () => {
  const row = (episodeIds: number[]) => ({ selected: true, parts: [] as string[], partOf: null as string | null, episodeIds })
  const rows = () => ({ '/d/a.mkv': row([11]), '/d/b.mkv': row([12]), '/d/c.mkv': row([13]), '/d/d.mkv': row([]) })

  test('the first row leads, the others follow it in order and are no longer imported on their own', () => {
    const merged = merge(rows(), ['/d/a.mkv', '/d/b.mkv', '/d/c.mkv'])
    expect(merged['/d/a.mkv']).toEqual({ selected: true, parts: ['/d/b.mkv', '/d/c.mkv'], partOf: null, episodeIds: [11] })
    expect(merged['/d/b.mkv']).toMatchObject({ selected: false, partOf: '/d/a.mkv' })
    expect(merged['/d/c.mkv']).toMatchObject({ selected: false, partOf: '/d/a.mkv' })
    expect(merged['/d/d.mkv']).toEqual(row([]))
  })

  test('a lead merged again brings its parts along, after it', () => {
    const once = merge(rows(), ['/d/b.mkv', '/d/c.mkv'])
    const twice = merge(once, ['/d/a.mkv', '/d/b.mkv'])
    expect(twice['/d/a.mkv'].parts).toEqual(['/d/b.mkv', '/d/c.mkv'])
    expect(twice['/d/b.mkv']).toMatchObject({ parts: [], partOf: '/d/a.mkv' })
    expect(twice['/d/c.mkv'].partOf).toBe('/d/a.mkv')
  })

  test('one row is nothing to merge', () => {
    const all = rows()
    expect(merge(all, ['/d/a.mkv'])).toBe(all)
  })

  test('unmerging gives the parts back as rows of their own, unticked', () => {
    const back = unmerge(merge(rows(), ['/d/a.mkv', '/d/b.mkv']), '/d/a.mkv')
    expect(back['/d/a.mkv']).toEqual(row([11]))
    expect(back['/d/b.mkv']).toEqual({ ...row([12]), selected: false })
  })
})

describe('byName', () => {
  test('natural order: CD2 before CD10, whatever order the table shows', () => {
    const files = [{ path: '/d/b', name: 'Film.CD10.mkv' }, { path: '/d/a', name: 'Film.CD2.mkv' }, { path: '/d/c', name: 'Film.CD1.mkv' }]
    expect(byName(files)).toEqual(['/d/c', '/d/a', '/d/b'])
  })
})
