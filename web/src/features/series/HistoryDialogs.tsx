import { useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { HistoryIcon } from 'lucide-react'
import { useTranslation } from 'react-i18next'
import { history } from '@/api/client'
import { IconAction } from '@/components/IconAction'
import { Button } from '@/components/ui/button'
import { Dialog, DialogContent, DialogDescription, DialogHeader, DialogTitle } from '@/components/ui/dialog'
import { Skeleton } from '@/components/ui/skeleton'
import { HistoryTable } from '@/features/activity/HistoryTable'
import { foldGrabs } from './seasonHistory'

/** The history of the whole series, whatever the season or the version: a button in the series' header, the journal in a dialog. */
export function SeriesHistoryButton({ seriesId, title }: { seriesId: number; title: string }) {
  const { t } = useTranslation()
  const [open, setOpen] = useState(false)
  return (
    <>
      <Button type="button" variant="outline" onClick={() => setOpen(true)} data-testid="series-history-open">
        <HistoryIcon />
        {t('seriesHistory.open')}
      </Button>
      {open && (
        <HistoryDialog
          seriesId={seriesId}
          title={t('seriesHistory.title', { title })}
          hint={t('seriesHistory.hint')}
          empty={t('seriesHistory.empty')}
          testId="series-history-dialog"
          onClose={() => setOpen(false)}
        />
      )}
    </>
  )
}

/** The history of a season, whatever the version: an icon in the season's header, the journal in a dialog. */
export function SeasonHistoryButton({ seriesId, seasonNumber, seasonName }: { seriesId: number; seasonNumber: number; seasonName: string }) {
  const { t } = useTranslation()
  const [open, setOpen] = useState(false)
  const label = t('seasonHistory.open', { season: seasonName })
  return (
    <>
      <IconAction label={label} onClick={() => setOpen(true)} className="size-7" testId="season-history">
        <HistoryIcon aria-hidden="true" />
      </IconAction>
      {open && (
        <HistoryDialog
          seriesId={seriesId}
          seasonNumber={seasonNumber}
          title={t('seasonHistory.title', { season: seasonName })}
          hint={t('seasonHistory.hint')}
          empty={t('seasonHistory.empty')}
          testId="season-history-dialog"
          onClose={() => setOpen(false)}
        />
      )}
    </>
  )
}

/** Without a season, every line of the series; with one, the lines about that season's episodes (TVDB numbering). */
function HistoryDialog({
  seriesId,
  seasonNumber,
  title,
  hint,
  empty,
  testId,
  onClose,
}: {
  seriesId: number
  seasonNumber?: number
  title: string
  hint: string
  empty: string
  testId: string
  onClose: () => void
}) {
  const { t } = useTranslation()
  const events = useQuery({
    queryKey: seasonNumber === undefined ? ['history', 'series', seriesId] : ['history', 'season', seriesId, seasonNumber],
    queryFn: () => history.list({ seriesId, seasonNumber, limit: 500 }),
    select: foldGrabs,
  })
  return (
    <Dialog open onOpenChange={(next) => !next && onClose()}>
      <DialogContent className="flex max-h-[90dvh] flex-col sm:max-w-5xl" data-testid={testId}>
        <DialogHeader className="pr-8 text-left">
          <DialogTitle className="text-base">{title}</DialogTitle>
          <DialogDescription className="text-xs">{hint}</DialogDescription>
        </DialogHeader>
        <div className="min-h-32 overflow-y-auto">
          {events.isPending ? (
            <Skeleton className="h-16 w-full" />
          ) : events.data && events.data.length > 0 ? (
            <HistoryTable events={events.data} showMovie={false} showEpisode />
          ) : (
            <p className="text-sm text-muted-foreground">{events.isError ? t('common.unexpectedError') : empty}</p>
          )}
        </div>
      </DialogContent>
    </Dialog>
  )
}
