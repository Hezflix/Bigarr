import { Link } from '@tanstack/react-router'
import { useQuery } from '@tanstack/react-query'
import { Trans, useTranslation } from 'react-i18next'
import { auth, movies } from '@/api/client'
import { BulkToolbar } from './BulkToolbar'
import { LibraryControls, SavedViewsBar } from './LibraryControls'
import { LibraryHeader } from './LibraryHeader'
import { LibraryPageFrame, type LibraryPageHeaderProps } from './LibraryPageFrame'
import {
  activeFilterCount,
  firstDirection,
  matchesFilter,
  matchesSearch,
  presets,
  rootFolderView,
  sameFilter,
  sortMovies,
  sortedVersion,
  useLibraryPrefs,
} from './libraryView'
import { MovieTable } from './MovieTable'
import { PosterGrid } from './PosterGrid'
import { SpecialsFilmsButton } from '../series/SpecialsFilmsButton'
import { useLibraryPage, type LibraryKind } from './useLibraryPage'
import type { MovieSummary } from '@/api/client'
import type { LibraryFilter, SortKey } from './libraryView'

/** The film side of the shared page logic. The filter menu offers every root folder. */
const films: LibraryKind<MovieSummary, MovieSummary, LibraryFilter, SortKey> = {
  queryKey: 'movies',
  list: movies.list,
  profiles: 'movies',
  qualitiesOf: (items) => items.flatMap((m) => m.versions.map((v) => v.quality).filter((q): q is string => q !== null)),
  matchesSearch,
  matchesFilter,
  sort: sortMovies,
  presets,
  sameFilter,
  filterCount: activeFilterCount,
  firstDirection,
  rootFolderView,
  route: '/shell/app/movies',
  path: '/movies',
}

export function LibraryPage() {
  const { t } = useTranslation()
  const me = useQuery({ queryKey: ['me'], queryFn: auth.me })
  const [prefs, update] = useLibraryPrefs(me.data?.id)
  const page = useLibraryPage(films, prefs, update)
  const { items, shown, selection } = page
  const views = { selecting: selection.selecting, selected: selection.selected, onToggle: selection.onToggle }

  return (
    <LibraryPageFrame
      page={page}
      header={PageHeader}
      loadError={t('library.loadError')}
      empty={t('library.empty')}
      emptyHint={
        <Trans
          i18nKey="library.emptyHint"
          components={{
            add: <Link to="/discover/search" className="text-foreground underline underline-offset-4" />,
            scan: <Link to="/settings/library" className="text-foreground underline underline-offset-4" />,
          }}
        />
      }
      controls={
        <>
          <SavedViewsBar
            presets={page.presetList}
            savedViews={prefs.savedViews}
            activeId={page.activeView}
            onPreset={page.applyPreset}
            onSaved={page.applySaved}
            onSave={page.saveView}
            onDelete={page.deleteView}
          />
          <LibraryControls
            prefs={prefs}
            onChange={update}
            term={page.term}
            onTermChange={page.setTerm}
            names={page.names}
            qualities={page.qualities}
            tags={page.tagList.data ?? []}
            rootFolders={page.roots.data ?? []}
          />
        </>
      }
      noMatch={t('library.noMatch')}
    >
      {shown.length > 0 && prefs.mode === 'posters' && (
        <PosterGrid
          movies={shown}
          posterSize={prefs.posterSize}
          density={prefs.density}
          fields={prefs.cardFields}
          sizeSplit={prefs.sizeSplit}
          emphasis={sortedVersion(prefs.sort)}
          {...views}
        />
      )}
      {shown.length > 0 && prefs.mode === 'table' && (
        <MovieTable
          movies={shown}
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
        <BulkToolbar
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
      title={t('library.title')}
      count={count === null ? null : shown === null ? t('library.count', { count }) : t('library.countShown', { count, shown })}
      countTestId="library-count"
      addLabel={t('library.addMovie')}
      selecting={selecting}
      onSelect={onSelect}
    >
      <SpecialsFilmsButton files="filmInLibrary" />
    </LibraryHeader>
  )
}
