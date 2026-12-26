import { memo, useCallback, useEffect, useMemo, useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { cn } from 'cn'
import { CombineIcon } from 'lucide-react'
import { useTranslation } from 'react-i18next'
import { TableFrame } from '@/components/TableFrame'
import { manualImport, movies, type ManualImportFile, type ManualImportItem, type ManualImportResult, type MovieSummary } from '@/api/client'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import { Checkbox } from '@/components/ui/checkbox'
import { Dialog, DialogContent, DialogDescription, DialogHeader, DialogTitle } from '@/components/ui/dialog'
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from '@/components/ui/table'
import { TitlePicker } from '@/features/import/TitlePicker'
import { VersionSelect } from '@/features/import/VersionSelect'
import { byName, merge, unmerge } from '@/features/import/mergeParts'
import { ImportFileCell, ImportFooter, MergedParts, ImportListingState, ImportPathForm, ImportQualityCell, ImportReleaseGroupCell, type TransferChoice, useImportListing, useImportRun } from '@/features/import/manualImportParts'
import { ReasonList } from '@/features/search/ReasonsDisplay'
import { approvedStyle } from '@/features/search/releaseTable'


/**
 * `extras`: paths of the listed extra files the user keeps (all of them at first). `parts`: the files stitched after
 * this one into a single file (CD2…); `partOf`: the row this file was stitched into (it leaves the table).
 */
type Selection = { selected: boolean; movieId: number | null; versionId: number | null; qualityId: number; extras: string[]; releaseGroup: string | null; parts: string[]; partOf: string | null }

/** The same array on every render while nothing is listed. */
const noFiles: ManualImportFile[] = []

/**
 * Manual import: the files under a path or behind a queued download, each with the film, version and
 * quality Bigarr guessed and the verdict of every version; the user corrects and imports, forced.
 * Opened from a film's page, `movieId` is the film the files Bigarr could not match go to.
 */
export function ManualImportDialog({ grabId, path: initialPath, movieId: forMovieId, title, onClose }: { grabId?: number; path?: string; movieId?: number; title?: string; onClose: () => void }) {
  const { t } = useTranslation()
  const { path, setPath, load, listing } = useImportListing({ key: 'manualImport', grabId, initialPath, list: manualImport.list })
  const [selections, setSelections] = useState<Record<string, Selection>>({})
  const [mode, setMode] = useState<TransferChoice>('default')
  const [results, setResults] = useState<ManualImportResult[] | null>(null)

  const library = useQuery({ queryKey: ['movies'], queryFn: movies.list })

  // Bigarr's guesses seed the form once per listing, the page's film filling in where it found none; the user's changes then win.
  // Ids, not the film: the library refetches after an import, and a new object would wipe the results shown.
  const forMovie = forMovieId === undefined ? undefined : library.data?.find((m) => m.id === forMovieId)
  const fallbackMovieId = forMovie?.id ?? null
  const fallbackVersionId = (forMovie?.versions.find((v) => v.isDefault) ?? forMovie?.versions[0])?.id ?? null
  useEffect(() => {
    if (!listing.data) return
    setSelections(
      Object.fromEntries(
        listing.data.files.map((f) => {
          const guessed = f.movieId !== null
          const movieId = guessed ? f.movieId : fallbackMovieId
          const versionId = guessed ? f.versionId : fallbackVersionId
          return [
            f.path,
            {
              selected: !f.isSample && movieId !== null && versionId !== null,
              movieId,
              versionId,
              qualityId: f.qualityId,
              extras: f.extras.map((e) => e.path),
              releaseGroup: null,
              parts: [],
              partOf: null,
            } satisfies Selection,
          ]
        }),
      ),
    )
    setResults(null)
  }, [listing.data, fallbackMovieId, fallbackVersionId])

  const sortedMovies = useMemo(() => [...(library.data ?? [])].sort((a, b) => a.sortTitle.localeCompare(b.sortTitle)), [library.data])

  const items: ManualImportItem[] = Object.entries(selections).flatMap(([filePath, s]) =>
    !s.selected || s.partOf !== null || s.versionId === null
      ? []
      : [{ path: filePath, versionId: s.versionId, qualityId: s.qualityId, grabId: grabId ?? null, extraPaths: s.extras, releaseGroup: s.releaseGroup, partPaths: s.parts.length > 0 ? s.parts : null }])

  const { run, counter, bottom } = useImportRun({
    items,
    mode,
    importFn: manualImport.import,
    results,
    setResults,
    successKey: 'manualImport.importCount',
    invalidate: ['queue', 'movies', 'movie', 'unmapped', 'rootFolders'],
  })

  // Stable, like every prop of an ImportRow: a tick or a key renders its own row, not all of them.
  const update = useCallback((filePath: string, patch: Partial<Selection>) => setSelections((s) => ({ ...s, [filePath]: { ...s[filePath], ...patch } })), [])
  const onUnmerge = useCallback((filePath: string) => setSelections((all) => unmerge(all, filePath)), [])

  const listed = listing.data?.files ?? noFiles
  // A file stitched into another row is shown there, not as a row of its own.
  const files = listed.filter((f) => !selections[f.path]?.partOf)
  // Ticked files bound for one version would replace each other one by one: the parts of one film (CD1, CD2), most likely.
  const byVersion = new Map<number, ManualImportFile[]>()
  for (const f of files) {
    const s = selections[f.path]
    if (s?.selected && s.versionId !== null) byVersion.set(s.versionId, [...(byVersion.get(s.versionId) ?? []), f])
  }
  const sharing = [...byVersion.values()].filter((group) => group.length > 1)
  // The header box ticks every row that can be imported; a row with no version stays out, as its own box is disabled.
  const tickable = files.filter((f) => selections[f.path] && selections[f.path].versionId !== null)
  const tickedCount = tickable.filter((f) => selections[f.path].selected).length
  const allTicked = tickable.length > 0 && tickedCount === tickable.length
  const tickAll = (on: boolean) => {
    const paths = new Set(tickable.map((f) => f.path))
    setSelections((all) => Object.fromEntries(Object.entries(all).map(([p, s]) => [p, paths.has(p) ? { ...s, selected: on } : s])))
  }

  return (
    <Dialog open onOpenChange={(open) => !open && onClose()}>
      <DialogContent ref={bottom.ref} className="max-h-[90dvh] overflow-y-auto sm:max-w-5xl" data-testid="manual-import" onPointerDownCapture={counter.dismiss}>
        <DialogHeader>
          <DialogTitle>{title ? t('manualImport.titleFor', { title }) : t('manualImport.title')}</DialogTitle>
          <DialogDescription>{t('manualImport.hint')}</DialogDescription>
        </DialogHeader>

        {!grabId && <ImportPathForm id="mi-path" path={path} onPath={setPath} placeholder={t('manualImport.pathPlaceholder')} loading={listing.isFetching} onLoad={load} />}

        <ImportListingState fetching={listing.isFetching} error={listing.error} empty={!!listing.data && files.length === 0} />

        {sharing.map((group) => {
          const s = selections[group[0].path]
          const movie = sortedMovies.find((m) => m.id === s.movieId)
          return (
            <div key={group[0].path} className="flex flex-wrap items-center gap-2 rounded-lg border border-dashed px-3 py-2 text-sm" data-testid="manual-import-same-version">
              <span className="flex-1 text-muted-foreground">
                {t('manualImport.merge.sameVersion', { count: group.length, version: movie?.versions.find((v) => v.id === s.versionId)?.name ?? '', movie: movie?.title ?? '' })}
              </span>
              <Button type="button" size="sm" variant="outline" className="gap-1" onClick={() => setSelections((all) => merge(all, byName(group)))} data-testid="manual-import-merge">
                <CombineIcon />
                {t('manualImport.merge.action')}
              </Button>
            </div>
          )
        })}

        {listing.data && files.length > 0 && (
          <TableFrame>
            <Table data-testid="manual-import-files">
              <TableHeader>
                <TableRow>
                  <TableHead className="w-8">
                    <Checkbox
                      checked={allTicked ? true : tickedCount > 0 ? 'indeterminate' : false}
                      onCheckedChange={(v) => tickAll(v === true)}
                      disabled={tickable.length === 0}
                      aria-label={t('manualImport.selectAll')}
                      data-testid="manual-import-select-all"
                    />
                  </TableHead>
                  <TableHead>{t('manualImport.file')}</TableHead>
                  <TableHead>{t('manualImport.quality')}</TableHead>
                  <TableHead>{t('manualImport.releaseGroup')}</TableHead>
                  <TableHead>{t('manualImport.movie')}</TableHead>
                  <TableHead>{t('manualImport.version')}</TableHead>
                  <TableHead>{t('manualImport.verdict')}</TableHead>
                </TableRow>
              </TableHeader>
              <TableBody>
                {files.map((file) => {
                  const selection = selections[file.path]
                  if (!selection) return null
                  return (
                    <ImportRow
                      key={file.path}
                      file={file}
                      selection={selection}
                      library={sortedMovies}
                      listed={listed}
                      result={results?.find((r) => r.path === file.path)}
                      onUpdate={update}
                      onUnmerge={onUnmerge}
                    />
                  )
                })}
              </TableBody>
            </Table>
          </TableFrame>
        )}

        <ImportFooter
          id="mi-mode"
          mode={mode}
          onMode={setMode}
          defaultMode={listing.data?.defaultTransferMode}
          count={items.length}
          running={run.isPending}
          progress={counter.progress}
          onRun={() => run.mutate()}
          onClose={onClose}
          runTestId="manual-import-run"
        />
      </DialogContent>
    </Dialog>
  )
}

type ImportRowProps = {
  file: ManualImportFile
  selection: Selection
  library: MovieSummary[]
  /** Every file of the listing: the names of the parts stitched after this one. */
  listed: ManualImportFile[]
  result: ManualImportResult | undefined
  onUpdate: (path: string, patch: Partial<Selection>) => void
  onUnmerge: (path: string) => void
}

/** Memoised: with hundreds of files, a change to one row must not render the others. Keep its props stable. */
const ImportRow = memo(function ImportRow({ file, selection, library, listed, result, onUpdate, onUnmerge }: ImportRowProps) {
  const { t } = useTranslation()
  const onQuality = useCallback((qualityId: number) => onUpdate(file.path, { qualityId }), [onUpdate, file.path])
  const movie = library.find((m) => m.id === selection.movieId)
  return (
    <TableRow data-testid="manual-import-file" className={cn(!selection.selected && 'text-muted-foreground')}>
      <TableCell className="align-top">
        <Checkbox
          checked={selection.selected}
          onCheckedChange={(v) => onUpdate(file.path, { selected: v === true })}
          aria-label={t('manualImport.select')}
          disabled={selection.versionId === null}
        />
      </TableCell>
      <ImportFileCell
        file={file}
        edition={file.edition}
        selected={selection.selected}
        extras={selection.extras}
        onExtras={(extras) => onUpdate(file.path, { extras })}
        extrasLabel={t('manualImport.extras', { count: file.extras.length })}
        extrasTestId="manual-import-extras"
        result={result}
        className="max-w-[24rem]"
      >
        {selection.parts.length > 0 && (
          <MergedParts parts={selection.parts.map((p) => listed.find((f) => f.path === p)?.relativePath ?? p)} onUnmerge={() => onUnmerge(file.path)} testId="manual-import" />
        )}
      </ImportFileCell>
      <ImportQualityCell value={selection.qualityId} onChange={onQuality} />
      <ImportReleaseGroupCell value={selection.releaseGroup} detected={file.releaseGroup} onChange={(releaseGroup) => onUpdate(file.path, { releaseGroup })} fileName={file.relativePath} />
      <TableCell className="align-top">
        <TitlePicker
          kind="movie"
          items={library}
          value={selection.movieId}
          guess={{ title: file.parsedTitle, year: file.parsedYear }}
          testId="manual-import-movie"
          onChange={(movieId) => {
            const target = library.find((m) => m.id === movieId)
            const defaultVersion = movieId === file.movieId ? file.versionId : (target?.versions.find((x) => x.isDefault)?.id ?? target?.versions[0]?.id ?? null)
            onUpdate(file.path, { movieId, versionId: defaultVersion, selected: defaultVersion !== null })
          }}
        />
        {selection.movieId === null && (
          <span className="mt-1 block max-w-64 text-xs text-muted-foreground">
            {file.matchReason ?? t('manualImport.noMovie')} {t('manualImport.noMovieHint')}
          </span>
        )}
      </TableCell>
      <TableCell className="align-top">
        <VersionSelect
          versions={movie?.versions}
          value={selection.versionId}
          onChange={(versionId) => onUpdate(file.path, { versionId, selected: true })}
          placeholder={t('manualImport.noVersion')}
        />
      </TableCell>
      <TableCell className="min-w-[12rem] align-top whitespace-normal">
        <Verdict file={file} movieId={selection.movieId} versionId={selection.versionId} />
      </TableCell>
    </TableRow>
  )
})

/** The engine's opinion for the suggested film only: once the user picks another film there is nothing to show. */
function Verdict({ file, movieId, versionId }: { file: ManualImportFile; movieId: number | null; versionId: number | null }) {
  const { t } = useTranslation()
  if (movieId === null || movieId !== file.movieId || versionId === null) return <span className="text-xs text-muted-foreground">{t('common.none')}</span>
  const option = file.versions.find((v) => v.versionId === versionId)
  if (!option) return <span className="text-xs text-muted-foreground">{t('common.none')}</span>
  if (option.approved) {
    return (
      <Badge variant="outline" className={approvedStyle}>
        {t('manualImport.accepted')}
      </Badge>
    )
  }
  return (
    <ReasonList reasons={option.rejections} temporary className="max-w-[16rem] text-xs" />
  )
}
