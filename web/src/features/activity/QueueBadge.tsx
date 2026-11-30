import { useQuery } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { queue } from '@/api/client'
import { NavCount } from '@/components/NavCount'

/** How many items the queue holds, next to the Queue entry. Shares the page's query, so both show the same number. */
export function QueueBadge({ className }: { className?: string }) {
  const { t } = useTranslation()
  const query = useQuery({ queryKey: ['queue'], queryFn: queue.get, refetchInterval: 30_000 })
  const count = query.data?.items.length ?? 0
  return <NavCount count={count} label={t('queue.navBadge', { count })} testId="queue-badge" className={className} />
}
