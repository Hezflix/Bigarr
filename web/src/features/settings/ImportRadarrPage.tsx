import { useState } from 'react'
import { useMutation } from '@tanstack/react-query'
import { Link } from '@tanstack/react-router'
import { useTranslation } from 'react-i18next'
import { migration, type RadarrImportPreview, type RadarrImportRequest, type RadarrImportStatus } from '@/api/client'
import { ImportAppPage, ImportRunStep, StartBar, TagsSection, useMappingForm, VersionNameField } from '@/features/settings/importWizard'
import { ProfileMappingTable, RootFolderMappingTable } from '@/features/settings/RadarrMapping'
import { Toggle } from '@/components/Toggle'
import { toastError } from '@/lib/toastError'

const staleAfterImport = ['movies', 'wanted', 'rootFolders', 'tags'] as const

/** Moving in from an existing Radarr: connect, map profiles and root folders, follow the import. */
export function ImportRadarrPage() {
  const { t } = useTranslation()
  return (
    <ImportAppPage
      app="radarr"
      queryKey="radarrImport"
      api={migration}
      stale={staleAfterImport}
      placeholder="http://radarr:7878"
      texts={{
        title: t('importRadarr.title'),
        intro: t('importRadarr.intro'),
        connect: {
          url: t('importRadarr.url'),
          urlHint: t('importRadarr.urlHint'),
          apiKey: t('importRadarr.apiKey'),
          apiKeyHint: t('importRadarr.apiKeyHint'),
          previewFailed: t('importRadarr.previewFailed'),
          previewing: t('importRadarr.previewing'),
          preview: t('importRadarr.preview'),
        },
      }}
      Mapping={MappingStep}
      Run={RunStep}
    />
  )
}

function MappingStep({ preview, url, apiKey, onBack, onStarted }: { preview: RadarrImportPreview; url: string; apiKey: string; onBack: () => void; onStarted: () => void }) {
  const { t } = useTranslation()
  const form = useMappingForm(preview, preview.suggestedVersionName)
  const [includeWithoutFile, setIncludeWithoutFile] = useState(true)

  const start = useMutation({
    mutationFn: () => {
      const body: RadarrImportRequest = {
        url,
        apiKey,
        versionName: form.versionName.trim(),
        profileMap: form.profileMap,
        rootFolderMap: form.rootFolderMap,
        importTags: form.importTags,
        importExclusions: form.importExclusions,
        importHistory: form.importHistory,
        importBlocklist: form.importBlocklist,
        importCustomFormats: form.importCustomFormats,
        importProfileQualities: form.importProfileQualities,
        importNaming: form.importNaming,
        keepMonitored: form.keepMonitored,
        includeMoviesWithoutFile: includeWithoutFile,
        follow: form.follow,
      }
      return migration.start(body)
    },
    onSuccess: onStarted,
    onError: (e) => toastError(e, t('importRadarr.startFailed')),
  })

  return (
    <div className="flex flex-col gap-6" data-testid="radarr-mapping">
      <p className="text-sm">
        {t('importRadarr.summary', {
          version: preview.radarrVersion,
          movies: preview.movies,
          withFile: preview.withFile,
          monitored: preview.monitored,
          already: preview.alreadyInLibrary,
          exclusions: preview.exclusions,
          history: preview.historyRecords,
          blocklist: preview.blocklist,
          customFormats: preview.customFormats,
        })}
      </p>

      <VersionNameField app="radarr" value={form.versionName} onChange={form.setVersionName} valid={form.versionValid} hint={t('importRadarr.versionNameHint')} />

      <section className="flex flex-col gap-3">
        <h2 className="text-xl font-semibold tracking-tight">{t('importRadarr.profiles')}</h2>
        <ProfileMappingTable preview={preview} value={form.profileMap} onChange={form.setProfileMap} />
      </section>

      <section className="flex flex-col gap-3">
        <h2 className="text-xl font-semibold tracking-tight">{t('importRadarr.rootFolders')}</h2>
        <RootFolderMappingTable preview={preview} value={form.rootFolderMap} onChange={form.setRootFolderMap} />
        <p className="max-w-3xl text-xs text-muted-foreground">
          {t('importRadarr.rootFoldersHint')}{' '}
          <Link to="/settings/library" className="underline underline-offset-4">
            {t('nav.settingsLibrary')}
          </Link>
        </p>
      </section>

      <TagsSection app="radarr" tags={preview.tags} noTags={t('importRadarr.noTags')} checked={form.importTags} onChange={form.setImportTags} />

      <section className="flex flex-col gap-3">
        <h2 className="text-xl font-semibold tracking-tight">{t('importRadarr.options')}</h2>
        <Toggle id="radarr-import-exclusions" label={t('importRadarr.importExclusions')} checked={form.importExclusions} onChange={form.setImportExclusions} disabled={preview.exclusions === 0} />
        <Toggle
          id="radarr-import-custom-formats"
          label={t('importRadarr.importCustomFormats')}
          checked={form.importCustomFormats}
          onChange={form.setImportCustomFormats}
          disabled={preview.customFormats === 0}
        />
        <Toggle id="radarr-import-profile-qualities" label={t('importRadarr.importProfileQualities')} checked={form.importProfileQualities} onChange={form.setImportProfileQualities} />
        <Toggle id="radarr-import-naming" label={t('importRadarr.importNaming')} checked={form.importNaming} onChange={form.setImportNaming} />
        <Toggle id="radarr-import-history" label={t('importRadarr.importHistory')} checked={form.importHistory} onChange={form.setImportHistory} disabled={preview.historyRecords === 0} />
        <Toggle id="radarr-import-blocklist" label={t('importRadarr.importBlocklist')} checked={form.importBlocklist} onChange={form.setImportBlocklist} disabled={preview.blocklist === 0} />
        <Toggle id="radarr-keep-monitored" label={t('importRadarr.keepMonitored')} checked={form.keepMonitored} onChange={form.setKeepMonitored} />
        <Toggle id="radarr-include-without-file" label={t('importRadarr.includeWithoutFile')} checked={includeWithoutFile} onChange={setIncludeWithoutFile} />
        <Toggle id="radarr-follow" label={t('importRadarr.follow')} hint={t('importRadarr.followHint')} checked={form.follow} onChange={form.setFollow} />
      </section>

      <StartBar app="radarr" onBack={onBack} onStart={() => start.mutate()} canStart={form.canStart} pending={start.isPending} incomplete={t('importRadarr.mappingIncomplete')} />
    </div>
  )
}

function RunStep({ status, onAgain }: { status: RadarrImportStatus; onAgain: () => void }) {
  const { t } = useTranslation()

  const counters = [
    [t('importRadarr.moviesAdded'), status.moviesAdded],
    [t('importRadarr.versionsAdded'), status.versionsAdded],
    [t('importRadarr.versionsUpdated'), status.versionsUpdated],
    [t('importRadarr.filesAdded'), status.filesAdded],
    [t('importRadarr.filesMissing'), status.filesMissing],
    [t('importRadarr.skipped'), status.skipped],
    [t('importRadarr.failed'), status.failed],
    [t('importRadarr.tagsAdded'), status.tagsAdded],
    [t('importRadarr.exclusionsAdded'), status.exclusionsAdded],
    [t('importRadarr.historyAdded'), status.historyAdded],
    [t('importRadarr.blocklistAdded'), status.blocklistAdded],
    [t('importRadarr.customFormatsAdded'), status.customFormatsAdded],
    [t('importRadarr.customFormatsUpdated'), status.customFormatsUpdated],
    [t('importRadarr.profilesScored'), status.profilesScored],
    [t('importRadarr.profileQualitiesCopied'), status.profileQualitiesCopied],
    [t('importRadarr.namingImported'), status.namingImported ? 1 : 0],
  ] as const

  return (
    <ImportRunStep
      app="radarr"
      status={status}
      counters={counters}
      issues={{
        noIssues: t('importRadarr.noIssues'),
        titleHead: t('importRadarr.issueTitle'),
        idHead: t('importRadarr.issueTmdb'),
        issues: status.issues.map((issue, i) => ({
          key: `${issue.tmdbId}-${i}`,
          title:
            issue.movieId !== null ? (
              <Link to="/movies/$movieId" params={{ movieId: String(issue.movieId) }} className="underline-offset-4 hover:underline">
                {issue.title}
              </Link>
            ) : (
              issue.title
            ),
          id: issue.tmdbId,
          reason: issue.reason,
        })),
      }}
      again={t('importRadarr.again')}
      onAgain={onAgain}
    />
  )
}
