import { useQuery } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { series as seriesApi } from '@/api/client'
import { Dialog, DialogContent, DialogDescription, DialogHeader, DialogTitle } from '@/components/ui/dialog'
import { Skeleton } from '@/components/ui/skeleton'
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
