import { useTranslation } from 'react-i18next'
import { migration, shadow, type FollowedRadarr, type FollowedRadarrRequest, type FollowedRadarrTest, type RadarrImportPreview } from '@/api/client'
import { Toggle } from '@/components/Toggle'
import { FollowPage, type FollowKind, type FormSetter } from '@/features/settings/followPage'
import { suggestedMapping } from '@/features/settings/RadarrMapping'

/** Films with no file yet: only Radarr has them to follow. */
function WithoutFileToggle({ form, set }: { form: FollowedRadarrRequest; set: FormSetter<FollowedRadarrRequest> }) {
  const { t } = useTranslation()
  return <Toggle id="fr-without-file" label={t('importRadarr.includeWithoutFile')} checked={form.includeMoviesWithoutFile} onChange={(value) => set('includeMoviesWithoutFile', value)} />
}

const radarr: FollowKind<FollowedRadarr, FollowedRadarrRequest, RadarrImportPreview, FollowedRadarrTest> = {
  app: 'radarr',
  appName: 'Radarr',
  idPrefix: 'fr',
  urlPlaceholder: 'http://radarr:7878',
  api: shadow.radarrs,
  importPreview: migration.preview,
  status: (s) => ({ on: s.films, picks: s.picks, grabs: s.radarrGrabs, list: s.radarrs }),
  compare: { to: '/activity/compare', navKey: 'compare', queryKey: 'compare' },
  testCount: (result) => ({ movies: result.movies }),
  emptyForm: () => ({
    name: '',
    url: '',
    apiKey: '',
    versionName: '1080p',
    profileMap: {},
    rootFolderMap: {},
    importTags: true,
    keepMonitored: true,
    includeMoviesWithoutFile: true,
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
    includeMoviesWithoutFile: followed.includeMoviesWithoutFile,
    enabled: followed.enabled,
  }),
  mappingPreview: (preview) => preview,
  suggest: suggestedMapping,
  useMappingLabels: () => undefined,
  mappingKind: 'movies',
  ExtraToggles: WithoutFileToggle,
}

/**
 * Settings → Followed Radarrs: the Radarrs Bigarr runs next to in shadow mode. Each one maps to a version; Bigarr reads
 * its history (its grabs) and follows its library, and Activity → Compare puts its grabs next to Bigarr's picks.
 */
export function RadarrFollowPage() {
  return <FollowPage kind={radarr} />
}
