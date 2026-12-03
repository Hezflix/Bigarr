import { useTranslation } from 'react-i18next'
import { shadow, type CompareOutcome } from '@/api/client'
import { Skeleton } from '@/components/ui/skeleton'
import { ComparePageShell } from '@/features/activity/compareParts'
import { CompareTable, outcomeStyles } from '@/features/activity/CompareTable'

const outcomes: CompareOutcome[] = ['same', 'different', 'bigarrOnly', 'radarrOnly']

/**
 * Activity → Compare (shadow mode): per film and version, what the followed Radarr grabbed next to what Bigarr would
 * have grabbed, and why each side did what it did. The point is to judge Bigarr's parser, profiles, custom formats and
 * version attribution against Radarr's before replacing it.
 */
export function ComparePage() {
  const { t } = useTranslation()
  return (
    <ComparePageShell
      title={t('compare.title')}
      intro={t('compare.intro')}
      queryKey="compare"
      fetch={shadow.compare}
      outcomes={outcomes}
      appOnly="radarrOnly"
      styles={outcomeStyles}
      outcomeLabel={(o) => t(`compare.outcomes.${o}`)}
      outcomeHint={(o) => t(`compare.outcomeHints.${o}`)}
      agreement={({ percent, same, grabs }) => (percent === null ? t('compare.noGrabs') : t('compare.agreement', { percent, same, grabs }))}
      summaryClassName="lg:grid-cols-4"
      testIdPrefix="compare"
      shadowOffTitle={t('radarrFollow.shadowOff')}
      noApp={{ has: (status) => status.radarrs.length > 0, title: t('compare.noRadarr'), hint: t('compare.noRadarrHint'), to: '/settings/followed-radarrs', link: t('nav.settingsFollowedRadarrs') }}
      empty={t('compare.empty')}
      controlsInHeader
      windowHint={t('compare.windowHint')}
      outcomeTabs
      skeleton={
        <div className="flex flex-col gap-2">
          <Skeleton className="h-20 w-full" />
          <Skeleton className="h-8 w-full" />
          <Skeleton className="h-8 w-full" />
        </div>
      }
      table={(rows) => <CompareTable rows={rows} />}
    />
  )
}
