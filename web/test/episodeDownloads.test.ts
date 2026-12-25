import { describe, expect, test } from 'bun:test'
import { replaceEqualDeep } from '@tanstack/react-query'
import type { Queue, QueueItem } from '../src/api/client'
import { downloadLabel, downloadsByEpisode, downloadsCovering, seriesInQueue } from '../src/features/series/episodeDownloads'

const item = (patch: Partial<QueueItem> & { episodeIds?: number[] }): QueueItem => {
  const { episodeIds = [], ...rest } = patch
  return {
    title: 'Show.S01.1080p',
    seriesId: 1,
    versionId: 10,
    status: 'downloading',
    state: 'downloading',
    progress: 0.42,
    etaSeconds: 60,
    addedAt: '2026-12-01T10:00:00Z',
    episodes: episodeIds.map((episodeId) => ({ episodeId, seasonNumber: 1, episodeNumber: episodeId, absoluteEpisodeNumber: null, title: '', hasFile: false })),
    ...rest,
  } as QueueItem
}
const queue = (...items: QueueItem[]) => ({ items }) as Queue

describe('downloadsByEpisode', () => {
  test('puts a season pack on each of its episodes', () => {
    const pack = item({ episodeIds: [1, 2, 3] })
    const map = downloadsByEpisode(queue(pack), 1, 10)
    expect([...map.keys()]).toEqual([1, 2, 3])
    expect(map.get(2)).toBe(pack)
  })

  test('keeps to the series and the version on screen', () => {
    const otherSeries = item({ seriesId: 2, episodeIds: [1] })
    const otherVersion = item({ versionId: 11, episodeIds: [2] })
    const film = item({ seriesId: null, episodeIds: [] })
    expect(downloadsByEpisode(queue(otherSeries, otherVersion, film), 1, 10).size).toBe(0)
  })

  test('the latest download wins an episode two of them cover', () => {
    const later = item({ title: 'later', addedAt: '2026-12-02T10:00:00Z', episodeIds: [1] })
    const earlier = item({ title: 'earlier', addedAt: '2026-12-01T10:00:00Z', episodeIds: [1] })
    expect(downloadsByEpisode(queue(later, earlier), 1, 10).get(1)?.title).toBe('later')
  })

  test('nothing before the queue loads', () => {
    expect(downloadsByEpisode(undefined, 1, 10).size).toBe(0)
  })
})

describe('downloadsCovering', () => {
  const season = [{ id: 1 }, { id: 2 }]

  test("keeps the version's downloads that cover one of the episodes", () => {
    const covering = item({ episodeIds: [2, 3] })
    const all = queue(covering, item({ episodeIds: [4] }), item({ versionId: 11, episodeIds: [1] }), item({ seriesId: 2, episodeIds: [1] }))
    expect(downloadsCovering(all, 1, 10, season)).toEqual([covering])
  })

  test('the progress of another season leaves the selection the same object, its own does not', () => {
    const at = (own: number, other: number) =>
      downloadsCovering(queue(item({ episodeIds: [1], progress: own }), item({ episodeIds: [9], progress: other })), 1, 10, season)
    const before = at(0.1, 0.1)
    expect(replaceEqualDeep(before, at(0.1, 0.5))).toBe(before)
    expect(replaceEqualDeep(before, at(0.2, 0.5))).not.toBe(before)
  })
})

describe('seriesInQueue', () => {
  test('any version of the series counts', () => {
    expect(seriesInQueue(queue(item({ versionId: 99 })), 1)).toBe(true)
    expect(seriesInQueue(queue(item({ seriesId: 2 })), 1)).toBe(false)
    expect(seriesInQueue(undefined, 1)).toBe(false)
  })
})

describe('downloadLabel', () => {
  test('the progress while the client downloads', () => {
    expect(downloadLabel(item({ progress: 0.429 }))).toEqual({ kind: 'progress', percent: 42 })
  })

  test("the grab's state once the client is done", () => {
    expect(downloadLabel(item({ status: 'completed', state: 'importPending' }))).toEqual({ kind: 'state', state: 'importPending' })
    expect(downloadLabel(item({ status: 'completed', state: 'importFailed' }))).toEqual({ kind: 'state', state: 'importFailed' })
  })

  test("the client's status otherwise", () => {
    expect(downloadLabel(item({ status: 'stalled', state: 'downloading' }))).toEqual({ kind: 'status', status: 'stalled' })
    expect(downloadLabel(item({ status: 'queued', state: 'grabbed' }))).toEqual({ kind: 'status', status: 'queued' })
  })
})
