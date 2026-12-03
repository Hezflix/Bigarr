import { shadow, sonarrMigration, type FollowedSonarr, type FollowedSonarrRequest, type FollowedSonarrTest, type SonarrImportPreview } from '@/api/client'
import { FollowPage, type FollowKind } from '@/features/settings/followPage'
import { useSonarrLabels } from '@/features/settings/ImportSonarrPage'
import { sonarrMappingPreview, suggestedMapping } from '@/features/settings/RadarrMapping'

const sonarr: FollowKind<FollowedSonarr, FollowedSonarrRequest, SonarrImportPreview, FollowedSonarrTest> = {
  app: 'sonarr',
  appName: 'Sonarr',
  idPrefix: 'fs',
  urlPlaceholder: 'http://sonarr:8989',
  api: shadow.sonarrs,
  importPreview: sonarrMigration.preview,
  status: (s) => ({ on: s.series, picks: s.seriesPicks, grabs: s.sonarrGrabs, list: s.sonarrs }),
  compare: { to: '/activity/compare-sonarr', navKey: 'compareSonarr', queryKey: 'compareSeries' },
  importSearch: { tab: 'sonarr' },
  testCount: (result) => ({ series: result.series }),
  emptyForm: () => ({
    name: '',
    url: '',
    apiKey: '',
    versionName: '1080p',
    profileMap: {},
    rootFolderMap: {},
    importTags: true,
    keepMonitored: true,
    enabled: true,
  }),
  toForm: (followed) => ({
    name: followed.name,
    url: followed.url,
    apiKey: followed.apiKey,
    versionName: followed.versionName,
    profileMap: { ...followed.profileMap },
    rootFolderMap: { ...followed.rootFolderMap },
    importTags: followed.importTags,
    keepMonitored: followed.keepMonitored,
    enabled: followed.enabled,
  }),
  mappingPreview: sonarrMappingPreview,
  suggest: (preview) => {
    const suggested = suggestedMapping(sonarrMappingPreview(preview))
    // The follow maps onto existing profiles only: "create" (0) is the import's.
    suggested.profileMap = Object.fromEntries(Object.entries(suggested.profileMap).filter(([, id]) => id !== 0))
    return suggested
  },
  useMappingLabels: useSonarrLabels,
  mappingKind: 'series',
}

/**
 * Settings → Followed Sonarrs: the Sonarrs Bigarr runs next to in shadow mode. Each one maps to a version; Bigarr reads
 * its history (its grabs) and follows its library, and Activity → Compare puts its grabs next to Bigarr's picks.
 */
export function SonarrFollowPage() {
  return <FollowPage kind={sonarr} />
}
