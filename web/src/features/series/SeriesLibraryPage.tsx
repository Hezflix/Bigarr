import { useMemo } from 'react'
import { Link } from '@tanstack/react-router'
import { useMutation, useQuery } from '@tanstack/react-query'
import { FolderSearchIcon } from 'lucide-react'
import { Trans, useTranslation } from 'react-i18next'
import { toast } from 'sonner'
import { auth, rootsOfKind, series as seriesApi, type SeriesSummary } from '@/api/client'
import { Button } from '@/components/ui/button'
import { SavedViewsBar } from '@/features/library/LibraryControls'
import { LibraryHeader } from '@/features/library/LibraryHeader'
import { LibraryPageFrame, type LibraryPageHeaderProps } from '@/features/library/LibraryPageFrame'
import { useLibraryPage, type LibraryKind } from '@/features/library/useLibraryPage'
import { SeriesBulkToolbar } from './SeriesBulkToolbar'
import { SpecialsFilmsButton } from './SpecialsFilmsButton'
import { SeriesLibraryControls, SeriesPosterGrid, SeriesTable } from './SeriesLibraryViews'
import {
  sameSeriesFilter,
  seriesFilterCount,
  seriesFirstDirection,
  seriesMatchesFilter,
  seriesMatchesSearch,
  seriesPresets,
  seriesRootFolderView,
  seriesSortedByVersion,
  sortSeries,
  toRow,
  useSeriesPrefs,
  type SeriesFilter,
  type SeriesPreset,
  type SeriesRow,
  type SeriesSortKey,
} from './seriesView'
import { toastError } from '@/lib/toastError'

/** The series side of the shared page logic. The filter menu offers the series root folders only. */
const shows: LibraryKind<SeriesSummary, SeriesRow, SeriesFilter, SeriesSortKey> = {
  queryKey: 'series',
  list: seriesApi.list,
  toRow,
  profiles: 'series',
  roots: rootsOfKind('series'),
  qualitiesOf: (items) => items.flatMap((s) => s.versions.flatMap((v) => v.qualities)),
  matchesSearch: seriesMatchesSearch,
  matchesFilter: seriesMatchesFilter,
  sort: sortSeries,
  presets: seriesPresets,
  sameFilter: sameSeriesFilter,
  filterCount: seriesFilterCount,
  firstDirection: seriesFirstDirection,
  rootFolderView: seriesRootFolderView,
  route: '/shell/app/series',
  path: '/series',
}

/** The film library page on series: views, search, filters, layouts, view options, sort and bulk edit. */
export function SeriesLibraryPage() {
  const { t } = useTranslation()
  const me = useQuery({ queryKey: ['me'], queryFn: auth.me })
  const [prefs, update] = useSeriesPrefs(me.data?.id)
  const page = useLibraryPage(shows, prefs, update)
  const { items, shown, selection } = page
  const networks = useMemo(() => [...new Set(items.map((s) => s.network ?? ''))].sort((a, b) => (a === '' ? 1 : b === '' ? -1 : a.localeCompare(b))), [items])
  const presetLabel = (preset: SeriesPreset) =>
    preset.version
      ? t('library.presets.missingVersion', { name: preset.version })
      : preset.id === 'continuing' || preset.id === 'ended'
        ? t(`seriesLibrary.presets.${preset.id}`)
        : t(`library.presets.${preset.id as 'all'}`)

  const views = { selecting: selection.selecting, selected: selection.selected, onToggle: selection.onToggle }
  const sortedBy = seriesSortedByVersion(prefs.sort)

  return (
    <LibraryPageFrame
      page={page}
      header={PageHeader}
      loadError={t('seriesLibrary.loadError')}
      empty={t('seriesLibrary.empty')}
      emptyHint={<Trans i18nKey="seriesLibrary.emptyHint" components={{ add: <Link to="/discover/search" className="text-foreground underline underline-offset-4" /> }} />}
      controls={
        <>
          <SavedViewsBar
            presets={page.presetList}
            presetLabel={presetLabel}
            savedViews={prefs.savedViews}
            activeId={page.activeView}
            onPreset={page.applyPreset}
            onSaved={page.applySaved}
            onSave={page.saveView}
            onDelete={page.deleteView}
          />
          <SeriesLibraryControls
            prefs={prefs}
            onChange={update}
            term={page.term}
            onTermChange={page.setTerm}
            names={page.names}
            qualities={page.qualities}
            networks={networks}
            tags={page.tagList.data ?? []}
            rootFolders={page.roots.data ?? []}
          />
        </>
      }
      noMatch={t('seriesLibrary.noMatch')}
    >
      {shown.length > 0 && prefs.mode === 'posters' && (
        <SeriesPosterGrid
          items={shown}
          posterSize={prefs.posterSize}
          density={prefs.density}
          fields={prefs.cardFields}
          sizeSplit={prefs.sizeSplit}
          emphasis={sortedBy?.metric === 'size' ? sortedBy.version : null}
          {...views}
        />
      )}
      {shown.length > 0 && prefs.mode === 'table' && (
        <SeriesTable
          items={shown}
          columns={prefs.columns}
          density={prefs.density}
          posterSize={prefs.posterSize}
          lookups={page.lookups}
          sort={prefs.sort}
          direction={prefs.direction}
          onSort={page.onSort}
          sizeSplit={prefs.sizeSplit}
          versionNames={page.versionList}
          {...views}
        />
      )}

      {selection.selecting && (
        <SeriesBulkToolbar
          library={items}
          shown={shown}
          filtered={page.filtered}
          selected={selection.selected}
          onSelect={selection.add}
          onDeselect={selection.remove}
          onClear={selection.clear}
          onDone={selection.stop}
          names={page.names}
          profiles={page.profiles.data ?? []}
          tags={page.tagList.data ?? []}
          onReport={page.onReport}
        />
      )}
    </LibraryPageFrame>
  )
}

function PageHeader({ count, shown = null, selecting = false, onSelect }: LibraryPageHeaderProps) {
  const { t } = useTranslation()
  return (
    <LibraryHeader
      title={t('seriesLibrary.title')}
      count={count === null ? null : shown === null ? t('seriesLibrary.count', { count }) : t('seriesLibrary.countShown', { count, shown })}
      countTestId="series-count"
      addLabel={t('seriesLibrary.add')}
      selecting={selecting}
      onSelect={onSelect}
    >
      <SpecialsFilmsButton files="specialHasFile" />
      <RescanAllButton />
    </LibraryHeader>
  )
}

/** Queues a scan of every series root folder; progress shows in Settings → Library. */
function RescanAllButton() {
  const { t } = useTranslation()
  const rescan = useMutation({
    mutationFn: seriesApi.rescanAll,
    onSuccess: (queued) =>
      toast.success(t('seriesLibrary.rescanQueued', { count: queued.length }), {
        action: (
          <Link to="/settings/library" className="text-sm underline underline-offset-4">
            {t('seriesLibrary.rescanProgress')}
          </Link>
        ),
      }),
    onError: (error) => toastError(error, t('common.unexpectedError')),
  })

  return (
    <Button type="button" variant="outline" onClick={() => rescan.mutate()} disabled={rescan.isPending} data-testid="series-rescan-all">
      <FolderSearchIcon />
      {t('seriesLibrary.rescanAll')}
    </Button>
  )
}
