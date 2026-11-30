import { useQuery } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { playback } from '@/api/client'
import { NavCount } from '@/components/NavCount'

/** How many streams play now, next to the Now playing entry. Shares the page's query, so both show the same number. */
export function NowPlayingBadge({ className }: { className?: string }) {
  const { t } = useTranslation()
  const query = useQuery({ queryKey: ['playback', 'now'], queryFn: playback.nowPlaying, refetchInterval: 30_000 })
  const count = query.data?.sessions.length ?? 0
  return <NavCount count={count} label={t('playback.streams', { count })} testId="now-playing-badge" className={className} />
}
