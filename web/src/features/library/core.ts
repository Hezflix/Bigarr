import { useCallback, useState } from 'react'
import type { VersionSelector, VersionStatus } from '@/api/client'

/**
 * What the film and the series libraries share. A library item is a film or a series as the list shows it, each with
 * versions (`1080p`, `4k`…) that carry the status, file and settings the views filter, sort and colour on. The film
 * summary fits as it comes; the series page maps its summary onto it once (`seriesView.ts`).
 */
export type LibraryVersion = {
  id: number
  name: string
  isDefault: boolean
  monitored: boolean
  qualityProfileId: number
  status: VersionStatus
  /** The quality of the file, or of the files ("WEBDL-1080p · HDTV-720p"). */
  quality: string | null
  rootFolderId: number
  tags: number[]
  /** Bytes on disk; null without a file. */
  size: number | null
  /** Null without a file; false when a file is below the profile cutoff. */
  cutoffMet: boolean | null
}

export type LibraryItem = {
  id: number
  title: string
  sortTitle: string
  year: number | null
  posterUrl: string | null
  addedAt: string
  versions: LibraryVersion[]
}

// ---- layout ----------------------------------------------------------------

export const viewModes = ['posters', 'table'] as const
export type ViewMode = (typeof viewModes)[number]

/** A stored or linked layout. The version matrix is gone: what pointed at it (`matrix`) opens the table. */
export function viewMode(value: unknown): ViewMode {
  return viewModes.find((mode) => mode === value) ?? 'table'
}

export const posterSizes = ['small', 'medium', 'large'] as const
export type PosterSize = (typeof posterSizes)[number]

export const densities = ['compact', 'comfortable'] as const
export type Density = (typeof densities)[number]

export type SortDirection = 'asc' | 'desc'

// ---- versions --------------------------------------------------------------

export type VersionName = { name: string; count: number }

/** Every version name of the library, the most common first: usually the default flavour, then `4k`… */
export function versionNames(items: LibraryItem[]): VersionName[] {
  const counts = new Map<string, number>()
  for (const item of items) {
    for (const v of item.versions) counts.set(v.name, (counts.get(v.name) ?? 0) + 1)
  }
  return [...counts].map(([name, count]) => ({ name, count })).sort((a, b) => b.count - a.count || a.name.localeCompare(b.name))
}

/** The versions of the item a bulk action would touch. */
export function targetVersions<V extends LibraryVersion>(item: { versions: V[] }, selector: VersionSelector): V[] {
  if (selector === 'all') return item.versions
  if (selector === 'default') return item.versions.filter((v) => v.isDefault)
  const name = selector.slice('version:'.length)
  return item.versions.filter((v) => v.name === name)
}

export function totalSize(item: { versions: Pick<LibraryVersion, 'size'>[] }): number {
  return item.versions.reduce((sum, v) => sum + (v.size ?? 0), 0)
}

// ---- filtering -------------------------------------------------------------

/** Which versions the version-level conditions look at: one of them, every one, the default one, or a named one. */
export type FilterScope = 'any' | 'all' | 'default' | `version:${string}`

export const statusFilters = ['any', 'missing', 'downloading', 'pending', 'available', 'cutoffUnmet', 'noFile'] as const
export type StatusFilter = (typeof statusFilters)[number]

export type MonitoredFilter = 'any' | 'monitored' | 'unmonitored'

/** The version-level conditions both libraries have. */
export type VersionConditions = {
  monitored: MonitoredFilter
  status: StatusFilter
  qualities: string[]
  tags: number[]
  rootFolders: number[]
}

export const emptyConditions: VersionConditions = { monitored: 'any', status: 'any', qualities: [], tags: [], rootFolders: [] }

/** Monitoring, quality, tags, root folder and status of one version. */
export function versionConditionsMatch(v: LibraryVersion, filter: VersionConditions, qualitiesOf: (v: LibraryVersion) => string[] = (x) => (x.quality === null ? [] : [x.quality])): boolean {
  if (filter.monitored === 'monitored' && !v.monitored) return false
  if (filter.monitored === 'unmonitored' && v.monitored) return false
  if (filter.qualities.length > 0 && !qualitiesOf(v).some((q) => filter.qualities.includes(q))) return false
  if (filter.tags.length > 0 && !v.tags.some((tag) => filter.tags.includes(tag))) return false
  if (filter.rootFolders.length > 0 && !filter.rootFolders.includes(v.rootFolderId)) return false
  switch (filter.status) {
    case 'any':
      return true
    case 'noFile':
      return v.status !== 'available'
    case 'cutoffUnmet':
      return v.cutoffMet === false
    default:
      return v.status === filter.status
  }
}

/** The version-level conditions with the scope they apply to: the part of a library filter both kinds share. */
export type ScopedConditions = VersionConditions & { scope: FilterScope }

/** Whether any of the shared version-level conditions is set. A kind with its own version conditions adds them. */
export function hasVersionConditions(filter: VersionConditions): boolean {
  return filter.monitored !== 'any' || filter.status !== 'any' || filter.qualities.length > 0 || filter.tags.length > 0 || filter.rootFolders.length > 0
}

/**
 * The scope switch of a library filter: which of the item's versions the version-level conditions must hold for.
 * `hasConditions` tells whether the filter has any version-level condition (without one, every item passes);
 * `matches` checks one version.
 */
export function scopeMatches<V extends LibraryVersion, F extends ScopedConditions>(versions: V[], filter: F, hasConditions: (filter: F) => boolean, matches: (v: V) => boolean): boolean {
  if (!hasConditions(filter)) return true

  switch (filter.scope) {
    case 'any':
      return versions.some(matches)
    case 'all':
      return versions.length > 0 && versions.every(matches)
    default: {
      const version = filter.scope === 'default' ? versions.find((v) => v.isDefault) : versions.find((v) => v.name === filter.scope.slice('version:'.length))
      // An item without that version has no file for it: "no 4k file" includes the items that never had a 4k version.
      if (!version) return filter.status === 'noFile' && !hasConditions({ ...filter, status: 'any' })
      return matches(version)
    }
  }
}

/** The keys of `F` whose values are lists. */
type ListKeys<F> = { [K in keyof F]: F[K] extends readonly unknown[] ? K : never }[keyof F]

/**
 * Filter equality for a kind: the order of the values in `lists` does not count, nor does the scope when the filter has
 * no version-level condition.
 */
export function sameFilterBy<F extends ScopedConditions>(hasConditions: (filter: F) => boolean, lists: readonly ListKeys<F>[]) {
  const normalized = (filter: F): F => {
    const result: F = {
      ...filter,
      // Without version conditions the scope means nothing.
      scope: hasConditions(filter) ? filter.scope : 'any',
    }
    for (const key of lists) result[key] = [...(filter[key] as unknown[])].sort() as F[typeof key]
    return result
  }
  return (a: F, b: F): boolean => JSON.stringify(normalized(a)) === JSON.stringify(normalized(b))
}

// ---- built-in views --------------------------------------------------------

export type BasePreset<F> = {
  id: string
  filter: F
  sort?: { key: 'added'; direction: SortDirection }
  /** For the label: the version a "Missing <name>" preset is about. */
  version?: string
}

/**
 * The built-in views both libraries open with. "Missing <name>" is offered for the secondary flavours (`4k`…): every
 * version name but the most common one, which is the default almost everywhere and already covered by "Missing".
 */
export function basePresets<F extends ScopedConditions & { addedWithinDays: number | null }>(empty: F, names: VersionName[]): BasePreset<F>[] {
  return [
    { id: 'all', filter: empty },
    { id: 'missing', filter: { ...empty, scope: 'default', monitored: 'monitored', status: 'missing' } },
    // Items with that version wanted and still without a file; which items lack the version altogether is the "Lacks version" filter's job.
    ...names.slice(1, 3).map((v) => ({ id: `missing-${v.name}`, version: v.name, filter: { ...empty, scope: `version:${v.name}` as const, monitored: 'monitored' as const, status: 'missing' as const } })),
    { id: 'cutoffUnmet', filter: { ...empty, status: 'cutoffUnmet' } },
    { id: 'recent', filter: { ...empty, addedWithinDays: 30 }, sort: { key: 'added', direction: 'desc' } },
    { id: 'unmonitored', filter: { ...empty, scope: 'all', monitored: 'unmonitored' } },
  ]
}

/**
 * The view a root folder opens from the storage bar: the items with a file in it, biggest first. The sort is the size of
 * the version name holding most of the folder's bytes (`4k` in `/movies-4k`): the folder's own files decide the order,
 * where the items' total size would count the files they keep in other folders.
 */
export function rootFolderViewWith<F extends VersionConditions>(empty: F, items: LibraryItem[], rootFolderId: number): { filter: F; sort: 'size' | `size:${string}`; direction: SortDirection } {
  const main = mainVersionIn(items, rootFolderId)
  return { filter: { ...empty, status: 'available', rootFolders: [rootFolderId] }, sort: main ? `size:${main}` : 'size', direction: 'desc' }
}

// ---- sorting ---------------------------------------------------------------

const collator = new Intl.Collator(undefined, { sensitivity: 'base', numeric: true })

/**
 * Sorts a copy by `key`. A null key (no file for that version, never played…) goes last whatever the direction; ties
 * and nulls fall back to the sort title.
 */
export function sortItems<T extends { sortTitle: string }>(items: T[], key: (item: T) => number | string | null, direction: SortDirection): T[] {
  const sign = direction === 'asc' ? 1 : -1
  return items
    .map((item) => ({ item, key: key(item) }))
    .sort((a, b) => {
      // Items without the file go last whatever the direction: sorted by 4k size, the 4k files come first.
      if (a.key === null || b.key === null) return a.key === b.key ? collator.compare(a.item.sortTitle, b.item.sortTitle) : a.key === null ? 1 : -1
      const order = typeof a.key === 'string' ? collator.compare(a.key, b.key as string) : a.key - (b.key as number)
      return order !== 0 ? order * sign : collator.compare(a.item.sortTitle, b.item.sortTitle)
    })
    .map((entry) => entry.item)
}

/** `size:4k` → `{ metric: 'size', version: '4k' }`, when `metric` is one of `metrics`. */
export function splitVersionSort<M extends string>(key: string, metrics: readonly M[]): { metric: M; version: string } | null {
  const cut = key.indexOf(':')
  if (cut < 0) return null
  const metric = metrics.find((m) => m === key.slice(0, cut))
  return metric ? { metric, version: key.slice(cut + 1) } : null
}

/**
 * The version name holding most of a root folder's bytes (`4k` in `/movies-4k`): the storage bar opens a folder sorted
 * by that version's size, so the folder's own files decide the order.
 */
export function mainVersionIn(items: LibraryItem[], rootFolderId: number): string | undefined {
  const bytes = new Map<string, number>()
  for (const item of items) {
    for (const v of item.versions) {
      if (v.rootFolderId === rootFolderId && v.size) bytes.set(v.name, (bytes.get(v.name) ?? 0) + v.size)
    }
  }
  return [...bytes].sort((a, b) => b[1] - a[1])[0]?.[0]
}

// ---- persistence -----------------------------------------------------------

/**
 * Prefs kept in local storage under `key` (per user and per browser). `read` turns the stored value, if any, into prefs:
 * it fills the keys a later version of the page added and drops what it no longer knows.
 */
export function usePersistedPrefs<P extends object>(key: string, read: (key: string) => P) {
  const [stored, setStored] = useState(() => ({ key, prefs: read(key) }))
  if (stored.key !== key) {
    setStored({ key, prefs: read(key) })
  }

  const update = useCallback((patch: Partial<P> | ((prefs: P) => Partial<P>)) => {
    setStored((current) => {
      const prefs = { ...current.prefs, ...(typeof patch === 'function' ? patch(current.prefs) : patch) }
      try {
        localStorage.setItem(current.key, JSON.stringify(prefs))
      } catch {
        /* the layout simply does not survive a reload */
      }
      return { key: current.key, prefs }
    })
  }, [])

  return [stored.key === key ? stored.prefs : read(key), update] as const
}

/** What `readPrefsWith` reads and repairs in a library's stored prefs. */
type StoredPrefs<F> = {
  mode: ViewMode
  filter: F
  cardFields: string[]
  columns: string[]
  savedViews: { mode: ViewMode; filter: F }[]
}

/**
 * The reader `usePersistedPrefs` takes for a library page. The stored value is spread over `defaults`, so a key added by
 * a later version of the page gets its default, and every filter over `emptyFilter`. `absent` gives the prefs when
 * nothing is stored yet (the defaults otherwise); with `known`, the card fields and columns the page no longer knows
 * are dropped.
 */
export function readPrefsWith<F extends object, P extends StoredPrefs<F>>(
  defaults: P,
  emptyFilter: F,
  options: { absent?: () => P; known?: { cardFields: readonly string[]; columns: readonly string[] } } = {},
): (key: string) => P {
  const { absent, known } = options
  return (key) => {
    try {
      const raw = localStorage.getItem(key)
      if (!raw) return absent ? absent() : defaults
      const stored = JSON.parse(raw) as Partial<P>
      return {
        ...defaults,
        ...stored,
        mode: stored.mode === undefined ? defaults.mode : viewMode(stored.mode),
        filter: { ...emptyFilter, ...stored.filter },
        ...(known && {
          cardFields: (stored.cardFields ?? defaults.cardFields).filter((f) => known.cardFields.includes(f)),
          columns: (stored.columns ?? defaults.columns).filter((c) => known.columns.includes(c)),
        }),
        savedViews: (stored.savedViews ?? []).map((view) => ({ ...view, mode: viewMode(view.mode), filter: { ...emptyFilter, ...view.filter } })),
      }
    } catch {
      /* storage unavailable or a corrupt value: start from the defaults */
      return defaults
    }
  }
}
