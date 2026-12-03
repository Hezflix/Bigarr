import { useCallback, useDeferredValue, useEffect, useMemo, useState } from 'react'
import { useNavigate, useSearch } from '@tanstack/react-router'
import { useQuery } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { profilesFor, quality, rootFolders, tags, type RootFolder } from '@/api/client'
import { qualityNamesBestFirst } from '@/components/qualityOptions'
import { toastBulk, type BulkReport } from './BulkResults'
import type { Lookups } from './cells'
import { versionNames, viewMode, type LibraryItem, type SortDirection, type VersionName, type ViewMode } from './core'
import { useSelection } from './selection'

type View<F, S> = { id: string; name: string; filter: F; sort: S; direction: SortDirection; mode: ViewMode }
type PresetOf<F, S> = { id: string; filter: F; sort?: { key: S; direction: SortDirection }; version?: string }
type PagePrefs<F, S> = { mode: ViewMode; sort: S; direction: SortDirection; filter: F; savedViews: View<F, S>[] }

/** What a library page (films or series) tells the shared page logic: its list, its filters, sorts and presets. */
export type LibraryKind<R, T extends LibraryItem, F, S extends string> = {
  /** The list query. */
  queryKey: string
  list: () => Promise<R[]>
  /** Maps the list as it comes onto the rows the page shows; without it the list is shown as it comes. */
  toRow?: (summary: R) => T
  /** Which quality profiles the page offers. */
  profiles: 'movies' | 'series'
  /** Which root folders the page offers; every one without it. */
  roots?: (roots: RootFolder[]) => RootFolder[]
  /** Every quality of the items' files, repeats included: the page offers them best first. */
  qualitiesOf: (items: T[]) => string[]
  matchesSearch: (item: T, term: string) => boolean
  matchesFilter: (item: T, filter: F, now: number) => boolean
  sort: (items: T[], sort: S, direction: SortDirection, qualityRank: ReadonlyMap<string, number>) => T[]
  presets: (names: VersionName[]) => PresetOf<F, S>[]
  sameFilter: (a: F, b: F) => boolean
  filterCount: (filter: F) => number
  firstDirection: (sort: S) => SortDirection
  rootFolderView: (items: T[], rootFolderId: number) => { filter: F; sort: S; direction: SortDirection }
  /** The page's route, for the `?view=…&preset=…&rootFolder=…` link, and the address it cleans the URL to. */
  route: '/shell/app/movies' | '/shell/app/series'
  path: '/movies' | '/series'
}

/**
 * The page logic both library pages share: the queries, the search, the shown items and the preset counts, the views,
 * the sort, the selection, the bulk report and the link that opens the page on a view.
 */
export function useLibraryPage<R, T extends LibraryItem, F, S extends string, P extends PagePrefs<F, S>>(
  kind: LibraryKind<R, T, F, S>,
  prefs: P,
  update: (patch: Partial<P> | ((prefs: P) => Partial<P>)) => void,
) {
  const { t } = useTranslation()
  const { toRow, matchesSearch, matchesFilter, sort, presets, sameFilter, firstDirection, rootFolderView } = kind
  const library = useQuery({ queryKey: [kind.queryKey], queryFn: kind.list })
  const definitions = useQuery({ queryKey: ['qualityDefinitions'], queryFn: quality.definitions, staleTime: 5 * 60_000 })
  const profiles = useQuery({ queryKey: ['qualityProfiles'], queryFn: quality.profiles, select: profilesFor(kind.profiles) })
  const tagList = useQuery({ queryKey: ['tags'], queryFn: tags.list })
  const roots = useQuery({ queryKey: ['rootFolders'], queryFn: rootFolders.list, select: kind.roots })
  const [term, setTerm] = useState('')
  const search = useDeferredValue(term.trim().toLowerCase())
  const [report, setReport] = useState<BulkReport | null>(null)

  const items = useMemo(() => (toRow ? (library.data ?? []).map(toRow) : ((library.data ?? []) as unknown as T[])), [library.data, toRow])
  const names = useMemo(() => versionNames(items), [items])
  const versionList = useMemo(() => names.map((n) => n.name), [names])
  const qualitiesOf = kind.qualitiesOf
  const qualities = useMemo(() => qualityNamesBestFirst(qualitiesOf(items), definitions.data ?? []), [qualitiesOf, items, definitions.data])
  const rank = useMemo(() => new Map((definitions.data ?? []).map((d, i) => [d.name, i])), [definitions.data])
  const lookups = useMemo<Lookups>(
    () => ({
      profiles: new Map((profiles.data ?? []).map((p) => [p.id, p.name])),
      tags: new Map((tagList.data ?? []).map((tag) => [tag.id, tag.label])),
      rootFolders: new Map((roots.data ?? []).map((r) => [r.id, r.path])),
    }),
    [profiles.data, tagList.data, roots.data],
  )

  const shown = useMemo(() => {
    const now = Date.now()
    return sort(
      items.filter((item) => matchesSearch(item, search) && matchesFilter(item, prefs.filter, now)),
      prefs.sort,
      prefs.direction,
      rank,
    )
  }, [items, search, prefs.filter, prefs.sort, prefs.direction, rank, sort, matchesSearch, matchesFilter])

  const presetList = useMemo(() => {
    const now = Date.now()
    return presets(names).map((preset) => ({ ...preset, count: items.reduce((n, item) => n + (matchesFilter(item, preset.filter, now) ? 1 : 0), 0) }))
  }, [names, items, presets, matchesFilter])
  const activeView = prefs.savedViews.find((v) => sameFilter(v.filter, prefs.filter) && v.mode === prefs.mode)?.id ?? presetList.find((p) => sameFilter(p.filter, prefs.filter))?.id ?? null

  const selection = useSelection(shown)
  const applyPreset = useCallback(
    (preset: PresetOf<F, S>) => update((preset.sort ? { filter: preset.filter, sort: preset.sort.key, direction: preset.sort.direction } : { filter: preset.filter }) as Partial<P>),
    [update],
  )
  const applySaved = (view: View<F, S>) => update({ filter: view.filter, sort: view.sort, direction: view.direction, mode: view.mode } as Partial<P>)
  const saveView = (name: string) =>
    update(
      (current) =>
        ({
          savedViews: [...current.savedViews, { id: `v${Date.now().toString(36)}`, name, filter: current.filter, sort: current.sort, direction: current.direction, mode: current.mode }],
        }) as Partial<P>,
    )
  const deleteView = (id: string) => update((current) => ({ savedViews: current.savedViews.filter((v) => v.id !== id) }) as Partial<P>)
  const onSort = (key: S) =>
    update((current) => (current.sort === key ? { direction: current.direction === 'asc' ? 'desc' : 'asc' } : { sort: key, direction: firstDirection(key) }) as Partial<P>)
  const onReport = (r: BulkReport) => toastBulk(t, r, setReport)

  // `?view=table&preset=missing-4k` (or `&rootFolder=2` from the storage bar) opens the page on that layout and view, then leaves the URL clean.
  const params = useSearch({ from: kind.route })
  const navigate = useNavigate()
  const path = kind.path
  useEffect(() => {
    if ((!params.view && !params.preset && params.rootFolder === undefined) || !library.data) return
    const patch: Partial<PagePrefs<F, S>> = {}
    if (params.view) patch.mode = viewMode(params.view)
    const preset = presetList.find((p) => p.id === params.preset)
    const saved = prefs.savedViews.find((v) => v.id === params.preset)
    if (preset) Object.assign(patch, preset.sort ? { filter: preset.filter, sort: preset.sort.key, direction: preset.sort.direction } : { filter: preset.filter })
    if (saved) Object.assign(patch, { filter: saved.filter, sort: saved.sort, direction: saved.direction, mode: saved.mode })
    if (params.rootFolder !== undefined) Object.assign(patch, rootFolderView(items, params.rootFolder))
    update(patch as Partial<P>)
    void navigate({ to: path, search: {}, replace: true })
  }, [params.view, params.preset, params.rootFolder, library.data, items, presetList, prefs.savedViews, update, navigate, path, rootFolderView])

  const filtered = search !== '' || kind.filterCount(prefs.filter) > 0

  return {
    library,
    profiles,
    tagList,
    roots,
    items,
    names,
    versionList,
    qualities,
    lookups,
    term,
    setTerm,
    shown,
    filtered,
    presetList,
    activeView,
    selection,
    applyPreset,
    applySaved,
    saveView,
    deleteView,
    onSort,
    onReport,
    report,
    setReport,
  }
}
