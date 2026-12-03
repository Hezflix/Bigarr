/** The manual imports' merge, film and series alike: several listed files stitched into the one file a row imports. */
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

/** Paths in natural name order (CD2 before CD10): the order parts are stitched in when the table is sorted otherwise. */
export function byName<F extends { path: string; name: string }>(files: F[]): string[] {
  return [...files].sort((a, b) => a.name.localeCompare(b.name, undefined, { numeric: true, sensitivity: 'base' })).map((f) => f.path)
}
