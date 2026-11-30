import { useTranslation } from 'react-i18next'
import { formatBytes } from '@/i18n'

/**
 * What the searched film, episode, season or series already holds on disk, beside a search dialog's title. One version:
 * its size alone. Several: each version with something on disk, by name. Nothing is shown while the sizes load.
 */
export function OnDiskSize({ sizes, testId }: { sizes: { version: string; size: number }[] | undefined; testId: string }) {
  const { t } = useTranslation()
  if (sizes === undefined) return null
  const held = sizes.filter((s) => s.size > 0)
  const text =
    held.length === 0
      ? t('search.nothingOnDisk')
      : t('search.onDisk', {
          size: sizes.length === 1 ? formatBytes(held[0].size) : held.map((s) => t('search.onDiskVersion', { version: s.version, size: formatBytes(s.size) })).join(' · '),
        })
  return (
    <span className="ml-2 text-sm font-normal whitespace-nowrap text-muted-foreground tabular-nums" data-testid={testId}>
      {text}
    </span>
  )
}
