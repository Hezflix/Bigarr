/** What the series manual import computes over its rows: the series and version they share, renumbering, moving to a season. */

export type EpisodeRef = { id: number; seasonNumber: number; episodeNumber: number }

/** The value most rows hold (ties: the first seen), null when none holds one. */
export function mostCommon(values: (number | null)[]): number | null {
  const counts = new Map<number, number>()
  for (const v of values) if (v !== null) counts.set(v, (counts.get(v) ?? 0) + 1)
  let best: number | null = null
  for (const [v, n] of counts) if (best === null || n > (counts.get(best) ?? 0)) best = v
  return best
}

/** The one series the rows go to, a row without one counting as `fallback`; null when they go to several. */
export function sharedSeries(rows: { seriesId: number | null }[], fallback: number | null): number | null {
  const ids = new Set(rows.map((r) => r.seriesId ?? fallback))
  if (ids.size !== 1) return null
  const [only] = ids
  return only ?? null
}

export type Renumbered = { path: string; episodeId: number | null; seasonNumber: number; episodeNumber: number }

/**
 * Files in name order get one episode each, from `start` in `season`, one by one. A file past the season's last episode
 * gets null (nothing to give it), so the caller can say so instead of guessing.
 */
export function renumber(files: { path: string; name: string }[], episodes: EpisodeRef[], season: number, start: number): Renumbered[] {
  const sorted = [...files].sort((a, b) => a.name.localeCompare(b.name, undefined, { numeric: true, sensitivity: 'base' }))
  return sorted.map((f, i) => {
    const episodeNumber = start + i
    const episode = episodes.find((e) => e.seasonNumber === season && e.episodeNumber === episodeNumber)
    return { path: f.path, episodeId: episode?.id ?? null, seasonNumber: season, episodeNumber }
  })
}

/**
 * The same episode numbers in another season (a pack labelled with the wrong season). Numbers the season does not have
 * are dropped; null when none is left.
 */
export function moveToSeason(episodeIds: number[], episodes: EpisodeRef[], season: number): number[] | null {
  const numbers = episodeIds.map((id) => episodes.find((e) => e.id === id)?.episodeNumber).filter((n): n is number => n !== undefined)
  const moved = numbers.map((n) => episodes.find((e) => e.seasonNumber === season && e.episodeNumber === n)?.id).filter((id): id is number => id !== undefined)
  return moved.length > 0 ? moved : null
}

/** The rows between two clicked ones, both included, in table order (shift-click). */
export function range(paths: string[], from: string, to: string): string[] {
  const a = paths.indexOf(from)
  const b = paths.indexOf(to)
  if (a < 0 || b < 0) return [to]
  return paths.slice(Math.min(a, b), Math.max(a, b) + 1)
}

/** What merging needs of a row: the files stitched after it, the row it was stitched into. */
export type Mergeable = { selected: boolean; parts: string[]; partOf: string | null }

/**
 * The rows `paths` (in table order) become one file: the first leads, the others (and the parts they led) follow it in
 * that order, leave the table and are no longer imported on their own. The lead keeps its own episodes and settings.
 */
export function merge<S extends Mergeable>(all: Record<string, S>, paths: string[]): Record<string, S> {
  const [lead, ...rest] = paths.filter((p) => all[p] && all[p].partOf === null)
  if (lead === undefined || rest.length === 0) return all
  const parts = [...all[lead].parts, ...rest.flatMap((p) => [p, ...all[p].parts])]
  const next = { ...all, [lead]: { ...all[lead], parts } }
  for (const p of parts) next[p] = { ...all[p], selected: false, parts: [], partOf: lead }
  return next
}

/** The lead's parts are rows of their own again, unticked: each needs its own episodes. */
export function unmerge<S extends Mergeable>(all: Record<string, S>, lead: string): Record<string, S> {
  const parts = all[lead]?.parts ?? []
  if (parts.length === 0) return all
  const next = { ...all, [lead]: { ...all[lead], parts: [] } }
  for (const p of parts) if (next[p]) next[p] = { ...next[p], selected: false, partOf: null }
  return next
}
