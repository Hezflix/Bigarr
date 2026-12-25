import { useQuery } from '@tanstack/react-query'
import { Link } from '@tanstack/react-router'
import { cn } from 'cn'
import { DownloadIcon } from 'lucide-react'
import { useMemo } from 'react'
import { useTranslation } from 'react-i18next'
import { type Episode, type Queue, queue as queueApi, type QueueItem } from '@/api/client'
import { Badge } from '@/components/ui/badge'
import { Tooltip, TooltipContent, TooltipTrigger } from '@/components/ui/tooltip'
import { formatEta, queueStatusStyles } from '@/features/activity/queueDisplay'
import { downloadLabel, downloadsByEpisode, downloadsCovering, seriesInQueue } from './episodeDownloads'

/**
 * The queue, as the series page reads it. Shares the queue's query (the nav badge, the queue page): every 5 seconds
 * while the series has something in it, to follow the progress; at the nav badge's pace otherwise. A grab or an import
 * refreshes it at once through the server events. With `select`, the component renders again only when that part changes.
 */
export function useSeriesQueue<T = Queue>(seriesId: number, select?: (queue: Queue) => T): T | undefined {
  const query = useQuery({
    queryKey: ['queue'],
    queryFn: queueApi.get,
    refetchInterval: (q) => (seriesInQueue(q.state.data, seriesId) ? 5_000 : 30_000),
    select,
  })
  return query.data
}

/** The queue's downloads for a version of a series, by episode; the progress of a download on none of `episodes` renders nothing. */
export function useEpisodeDownloads(seriesId: number, versionId: number, episodes: Episode[]): Map<number, QueueItem> {
  const items = useSeriesQueue(seriesId, (queue) => downloadsCovering(queue, seriesId, versionId, episodes))
  return useMemo(() => downloadsByEpisode(items && { items }, seriesId, versionId), [items, seriesId, versionId])
}

/** The episode row's mark that a download covers it: the progress, or what holds it; a link to the queue. */
export function EpisodeDownloadBadge({ item }: { item: QueueItem }) {
  const { t } = useTranslation()
  const label = downloadLabel(item)
  const failed = label.kind === 'state' && (label.state === 'importFailed' || label.state === 'downloadFailed')
  const text =
    label.kind === 'progress' ? t('seriesDetail.downloadProgress', { percent: label.percent }) : label.kind === 'state' ? t(`queue.states.${label.state}`) : t(`queue.statuses.${label.status}`)
  const eta = label.kind === 'progress' && item.etaSeconds !== null ? formatEta(item.etaSeconds) : null
  return (
    <Tooltip>
      <TooltipTrigger asChild>
        <Link to="/activity/queue" className="relative z-10 shrink-0" aria-label={t('seriesDetail.downloadOpenQueue', { status: text })} data-testid="episode-download">
          <Badge variant="outline" className={cn('tabular-nums', failed ? queueStatusStyles.failed : queueStatusStyles[item.status])}>
            <DownloadIcon className={cn(label.kind === 'progress' && 'animate-pulse')} />
            {text}
          </Badge>
        </Link>
      </TooltipTrigger>
      <TooltipContent className="max-w-96">
        <p className="break-all">{item.title}</p>
        <p>{eta ? t('seriesDetail.downloadEta', { status: text, eta }) : text}</p>
      </TooltipContent>
    </Tooltip>
  )
}
