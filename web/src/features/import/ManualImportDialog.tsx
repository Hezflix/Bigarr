import { useEffect, useMemo, useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { cn } from 'cn'
import { useTranslation } from 'react-i18next'
import { toast } from 'sonner'
import { TableFrame } from '@/components/TableFrame'
import { manualImport, movies, type ManualImportFile, type ManualImportItem, type ManualImportResult } from '@/api/client'
import { Badge } from '@/components/ui/badge'
import { Checkbox } from '@/components/ui/checkbox'
import { Dialog, DialogContent, DialogDescription, DialogHeader, DialogTitle } from '@/components/ui/dialog'
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from '@/components/ui/table'
import { TitlePicker } from '@/features/import/TitlePicker'
import { VersionSelect } from '@/features/import/VersionSelect'
import { ImportFileCell, ImportFooter, ImportListingState, ImportPathForm, ImportQualityCell, ImportReleaseGroupCell, type TransferChoice, useBottomHold, useImportProgress } from '@/features/import/manualImportParts'
import { ReasonList } from '@/features/search/ReasonsDisplay'
import { approvedStyle } from '@/features/search/releaseTable'
import { toastError } from '@/lib/toastError'


/** `extras`: paths of the listed extra files the user keeps (all of them at first). */
type Selection = { selected: boolean; movieId: number | null; versionId: number | null; qualityId: number; extras: string[]; releaseGroup: string | null }

/**
 * Manual import: the files under a path or behind a queued download, each with the film, version and
 * quality Bigarr guessed and the verdict of every version; the user corrects and imports, forced.
 * Opened from a film's page, `movieId` is the film the files Bigarr could not match go to.
 */
export function ManualImportDialog({ grabId, path: initialPath, movieId: forMovieId, title, onClose }: { grabId?: number; path?: string; movieId?: number; title?: string; onClose: () => void }) {
  const { t } = useTranslation()
  const queryClient = useQueryClient()
  const [path, setPath] = useState(initialPath ?? '')
  const [loadedPath, setLoadedPath] = useState<string | null>(initialPath ?? null)
  // Each Load lists the folder again, the same path included: after an import its files have moved or been replaced.
  const [loads, setLoads] = useState(0)
  const load = (p: string) => {
    setLoadedPath(p)
    setLoads((n) => n + 1)
  }
  const [selections, setSelections] = useState<Record<string, Selection>>({})
  const [mode, setMode] = useState<TransferChoice>('default')
  const [results, setResults] = useState<ManualImportResult[] | null>(null)

  const listing = useQuery({
    queryKey: ['manualImport', grabId ?? null, grabId ? null : loadedPath, loads],
    queryFn: () => manualImport.list(grabId ? { grabId } : { path: loadedPath ?? '' }),
    enabled: !!grabId || !!loadedPath,
    retry: false,
    staleTime: Number.POSITIVE_INFINITY,
  })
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
            } satisfies Selection,
          ]
        }),
      ),
    )
    setResults(null)
  }, [listing.data, fallbackMovieId, fallbackVersionId])

  const sortedMovies = useMemo(() => [...(library.data ?? [])].sort((a, b) => a.sortTitle.localeCompare(b.sortTitle)), [library.data])

  const items: ManualImportItem[] = Object.entries(selections).flatMap(([filePath, s]) =>
    !s.selected || s.versionId === null ? [] : [{ path: filePath, versionId: s.versionId, qualityId: s.qualityId, grabId: grabId ?? null, extraPaths: s.extras, releaseGroup: s.releaseGroup }])

  const counter = useImportProgress()
  const bottom = useBottomHold(results)
  const run = useMutation({
    mutationFn: () => manualImport.import(items, mode === 'default' ? null : mode, counter.begin(items.length)),
    onSuccess: async (outcome) => {
      bottom.hold()
      setResults(outcome)
      const ok = outcome.filter((r) => r.imported).length
      counter.finish(ok)
      if (ok > 0) toast.success(t('manualImport.importCount', { count: ok }))
      for (const r of outcome.filter((r) => !r.imported)) toast.error(t('manualImport.failed', { reason: r.reason }))
      await queryClient.invalidateQueries({ queryKey: ['queue'] })
      await queryClient.invalidateQueries({ queryKey: ['movies'] })
      await queryClient.invalidateQueries({ queryKey: ['movie'] })
      await queryClient.invalidateQueries({ queryKey: ['unmapped'] })
      await queryClient.invalidateQueries({ queryKey: ['rootFolders'] })
    },
    onError: (e) => {
      counter.end()
      toastError(e, t('manualImport.importFailed'))
    },
  })

  const update = (filePath: string, patch: Partial<Selection>) => setSelections((s) => ({ ...s, [filePath]: { ...s[filePath], ...patch } }))

  const files = listing.data?.files ?? []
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
                  const movie = sortedMovies.find((m) => m.id === selection.movieId)
                  const result = results?.find((r) => r.path === file.path)
                  return (
                    <TableRow key={file.path} data-testid="manual-import-file" className={cn(!selection.selected && 'text-muted-foreground')}>
                      <TableCell className="align-top">
                        <Checkbox
                          checked={selection.selected}
                          onCheckedChange={(v) => update(file.path, { selected: v === true })}
                          aria-label={t('manualImport.select')}
                          disabled={selection.versionId === null}
                        />
                      </TableCell>
                      <ImportFileCell
                        file={file}
                        edition={file.edition}
                        selected={selection.selected}
                        extras={selection.extras}
                        onExtras={(extras) => update(file.path, { extras })}
                        extrasLabel={t('manualImport.extras', { count: file.extras.length })}
                        extrasTestId="manual-import-extras"
                        result={result}
                        className="max-w-[24rem]"
                      />
                      <ImportQualityCell value={selection.qualityId} onChange={(qualityId) => update(file.path, { qualityId })} />
                      <ImportReleaseGroupCell value={selection.releaseGroup} detected={file.releaseGroup} onChange={(releaseGroup) => update(file.path, { releaseGroup })} fileName={file.relativePath} />
                      <TableCell className="align-top">
                        <TitlePicker
                          kind="movie"
                          items={sortedMovies}
                          value={selection.movieId}
                          guess={{ title: file.parsedTitle, year: file.parsedYear }}
                          testId="manual-import-movie"
                          onChange={(movieId) => {
                            const target = sortedMovies.find((m) => m.id === movieId)
                            const defaultVersion = movieId === file.movieId ? file.versionId : (target?.versions.find((x) => x.isDefault)?.id ?? target?.versions[0]?.id ?? null)
                            update(file.path, { movieId, versionId: defaultVersion, selected: defaultVersion !== null })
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
                          onChange={(versionId) => update(file.path, { versionId, selected: true })}
                          placeholder={t('manualImport.noVersion')}
                        />
                      </TableCell>
                      <TableCell className="min-w-[12rem] align-top whitespace-normal">
                        <Verdict file={file} movieId={selection.movieId} versionId={selection.versionId} />
                      </TableCell>
                    </TableRow>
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
