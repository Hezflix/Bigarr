import { useEffect, useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { movies, series as seriesApi } from '@/api/client'
import { Dialog, DialogContent, DialogDescription, DialogHeader, DialogTitle } from '@/components/ui/dialog'
import { Skeleton } from '@/components/ui/skeleton'
import { InteractiveSearch } from '@/features/search/InteractiveSearch'
import { OnDiskSize } from '@/features/search/OnDiskSize'
import { SeriesSearchDialog, type SeriesSearchScope } from '@/features/search/SeriesInteractiveSearch'

/** An interactive search asked from a media checks row: the series' dialog, scoped to a season or an episode. */
export type SeriesSearchAsk = { seriesId: number; scope: SeriesSearchScope }

/**
 * The series' interactive search dialog for a media checks row. The row only knows the series' id: the series is
 * loaded first (the dialog needs its versions and episodes), with a placeholder dialog meanwhile.
 */
export function SeriesSearchLoader({ ask, onClose }: { ask: SeriesSearchAsk; onClose: () => void }) {
  const { t } = useTranslation()
  const loaded = useQuery({ queryKey: ['seriesDetail', ask.seriesId], queryFn: () => seriesApi.get(ask.seriesId) })
  if (loaded.data) return <SeriesSearchDialog series={loaded.data} scope={ask.scope} onClose={onClose} />
  return (
    <Dialog open onOpenChange={(open) => !open && onClose()}>
      <DialogContent>
        <DialogHeader>
          <DialogTitle>{ask.scope.label}</DialogTitle>
          <DialogDescription>{t('mediaChecks.loadingSeries')}</DialogDescription>
        </DialogHeader>
        <Skeleton className="h-24 w-full" />
      </DialogContent>
    </Dialog>
  )
}

/** The film page's interactive search, in a dialog: it runs as soon as the film is loaded. */
export function FilmSearchDialog({ movieId, title, onClose }: { movieId: number; title: string; onClose: () => void }) {
  const { t } = useTranslation()
  const loaded = useQuery({ queryKey: ['movie', movieId], queryFn: () => movies.get(movieId) })
  // The search section runs on a new request number, not on mounting: ask once it is there.
  const [run, setRun] = useState(0)
  useEffect(() => {
    if (loaded.data && run === 0) setRun(1)
  }, [loaded.data, run])
  return (
    <Dialog open onOpenChange={(open) => !open && onClose()}>
      <DialogContent className="max-h-[90dvh] grid-cols-[minmax(0,1fr)] overflow-y-auto sm:max-w-[min(98vw,112rem)]" data-testid="media-checks-film-search">
        <DialogHeader>
          <DialogTitle>
            {t('mediaChecks.filmSearchTitle', { title })}
            <OnDiskSize sizes={loaded.data?.versions.map((v) => ({ version: v.name, size: v.file?.size ?? 0 }))} testId="film-search-size" />
          </DialogTitle>
          <DialogDescription>{t('mediaChecks.filmSearchHint')}</DialogDescription>
        </DialogHeader>
        {loaded.data ? <InteractiveSearch movie={loaded.data} runRequest={run} /> : <Skeleton className="h-24 w-full" />}
      </DialogContent>
    </Dialog>
  )
}
