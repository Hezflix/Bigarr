import { useQuery } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { heldReleases } from '@/api/client'
import { NavCount } from '@/components/NavCount'

/** How many releases wait for review, next to the Held for review entry. Shares the page's query, so both show the same number. */
export function HeldBadge({ className }: { className?: string }) {
  const { t } = useTranslation()
  const query = useQuery({ queryKey: ['held'], queryFn: () => heldReleases.list(), refetchInterval: 60_000 })
  const count = query.data?.length ?? 0
  return <NavCount count={count} label={t('held.navBadge', { count })} testId="held-badge" className={className} />
}
