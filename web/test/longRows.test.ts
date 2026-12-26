import { describe, expect, test } from 'bun:test'
import type { HeldRelease, PlaybackUser, QueueItem, SeriesFilmReviewRow } from '../src/api/client'
import { heldRowKey, heldRowSize, heldRowSizeInSeries } from '../src/features/activity/heldRows'
import { queueRowKey, queueRowSize } from '../src/features/activity/queueRows'
import { widestRows } from '../src/features/mediaChecks/checkRowsModel'
import { userRowKey, userRowSize } from '../src/features/playback/userRows'
import { ageWidth, bytesWidth } from '../src/lib/rowText'
import { specialCardSize, specialRowKey, specialRowSize } from '../src/features/series/specialsFilmsRows'

const item = (over: Partial<QueueItem> = {}): QueueItem => ({
  grabId: 1, downloadId: 'abc', title: 'Dark.S01E05.1080p', quality: 'WEBDL-1080p', movieId: null, movieTitle: null, movieYear: null, versionId: 1, versionName: '1080p',
  state: 'downloading', status: 'downloading', size: 1e9, sizeLeft: 5e8, progress: 0.5, downloadRate: 0, etaSeconds: null, downloadClientId: 2, downloadClient: 'qBittorrent',
  indexerId: null, indexer: null, outputPath: null, statusMessages: [], addedAt: '2026-12-01T00:00:00Z', tracked: true, series: true, seriesId: 5, seriesTitle: 'Dark', seriesYear: 2017,
  episodes: [], ...over,
})

test('sizes and ages are as wide as they read, not as they count', () => {
  expect(bytesWidth(12.34 * 1024 ** 3)).toBeGreaterThan(bytesWidth(900 * 1024 ** 3))
  expect(bytesWidth(2 * 1024 ** 3)).toBeLessThan(bytesWidth(150 * 1024 ** 2))
  const now = Date.parse('2026-12-20T00:00:00Z')
  expect(ageWidth('2026-12-19T01:00:00Z', now)).toBeGreaterThan(ageWidth('2026-12-15T00:00:00Z', now))
  expect(ageWidth('2026-12-20T00:00:00Z', now)).toBeGreaterThan(0)
})

describe('queue rows', () => {
  test('the same download in two clients is two rows', () => {
    expect(queueRowKey(item())).toBe('2:abc')
    expect(queueRowKey(item({ downloadClientId: 3 }))).toBe('3:abc')
  })

  test('a release name on more lines makes a higher row', () => {
    expect(queueRowSize(item({ title: 'Dark.S01E05.1080p.'.repeat(6) })).height).toBeGreaterThan(queueRowSize(item()).height)
  })

  test('a failed import counts its reasons, not a second badge', () => {
    const failed = (messages: string[]) => queueRowSize(item({ state: 'importFailed', statusMessages: [{ title: 'Import failed', severity: 'error', messages }] })).height
    const reason = 'No file of this download can be imported, whatever the version. '
    expect(failed([reason, reason, reason])).toBeGreaterThan(failed([reason]))
  })

  test('the row with three buttons stays drawn, whatever its texts', () => {
    const rows = [item({ title: 'Dark.S01E05.1080p'.repeat(3), seriesTitle: 'A longer title' }), item({ state: 'importFailed', title: 'x' }), item()]
    expect(widestRows(rows.map(queueRowSize))).toContain(1)
  })
})

const held = { id: 7, seriesTitle: 'Dark', seriesYear: 2017, episodes: 'S01E05', versionName: '1080p', title: 'Dark.S01E05', quality: null, size: 1e9, indexer: null, seeders: null, reason: 'Short.', heldAt: '2026-12-01T00:00:00Z' } as HeldRelease

test('a held release is as high as the poster on the page, and as its texts on the page of a show', () => {
  expect(heldRowKey(held)).toBe('7')
  expect(heldRowSize(held).height).toBeGreaterThan(heldRowSizeInSeries(held).height)
  const long = { ...held, title: 'Dark.S01E05.1080p.'.repeat(12) }
  expect(heldRowSize(long).height).toBe(heldRowSizeInSeries(long).height)
})

const user = { id: 3, name: 'ana', serverName: 'ana', isOwner: false, plays: 12, lastSeenAt: null, keepHistory: true, onServer: true } as PlaybackUser

test("the widest of the users counts the server's name and the badges", () => {
  expect(userRowKey(user)).toBe('3')
  const users = [{ ...user, name: 'benjamin' }, { ...user, serverName: 'ana-maria-the-second' }, { ...user, name: 'zoe', serverName: 'zoe', isOwner: true, keepHistory: false }]
  expect(widestRows(users.slice(0, 2).map(userRowSize))[0]).toBe(1)
  expect(widestRows(users.map(userRowSize))[0]).toBe(2)
})

const special = { episodeId: 9, label: 'S00E01', title: 'The Movie', seriesTitle: 'Dark', state: 'suggested', confidence: null, linkError: null, filmTitle: 'The Movie', specialFiles: [], filmFile: null } as unknown as SeriesFilmReviewRow

describe('specials as films', () => {
  test('one row of each state and evidence stays drawn: their buttons and labels set the columns', () => {
    const rows = [special, special, { ...special, state: 'linked' }, { ...special, state: 'dismissed' }, { ...special, confidence: 'likely' }, special] as SeriesFilmReviewRow[]
    expect(specialRowKey(special)).toBe('9')
    expect(widestRows(rows.map(specialRowSize)).sort()).toEqual([0, 2, 3, 4])
  })

  test('a card whose titles wrap is higher', () => {
    expect(specialCardSize({ ...special, title: 'The Movie of the Last City and the Quiet Harbour' }).height).toBeGreaterThan(specialCardSize(special).height)
  })
})
