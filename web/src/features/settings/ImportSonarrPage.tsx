import { useMemo } from 'react'
import { useMutation } from '@tanstack/react-query'
import { Link } from '@tanstack/react-router'
import { useTranslation } from 'react-i18next'
import { TableFrame } from '@/components/TableFrame'
import { sonarrMigration, type SonarrImportPreview, type SonarrImportRequest, type SonarrImportStatus } from '@/api/client'
import { Badge } from '@/components/ui/badge'
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from '@/components/ui/table'
import { ImportAppPage, ImportRunStep, StartBar, TagsSection, useMappingForm, VersionNameField } from '@/features/settings/importWizard'
import { ProfileMappingTable, RootFolderMappingTable, sonarrMappingPreview, type MappingLabels } from '@/features/settings/RadarrMapping'
import { Toggle } from '@/components/Toggle'
import { toastError } from '@/lib/toastError'

const staleAfterImport = ['series', 'rootFolders', 'tags', 'shadow'] as const

export const useSonarrLabels = (): MappingLabels => {
  const { t } = useTranslation()
  return { profile: t('importSonarr.sonarrProfile'), count: t('importSonarr.series'), path: t('importSonarr.sonarrPath') }
}

/** Moving in from an existing Sonarr: connect, map profiles and series root folders, follow the import. */
export function ImportSonarrPage() {
  const { t } = useTranslation()
  return (
    <ImportAppPage
      app="sonarr"
      queryKey="sonarrImport"
      api={sonarrMigration}
      stale={staleAfterImport}
      placeholder="http://sonarr:8989"
      texts={{
        title: t('importSonarr.title'),
        intro: t('importSonarr.intro'),
        connect: {
          url: t('importSonarr.url'),
          urlHint: t('importSonarr.urlHint'),
          apiKey: t('importRadarr.apiKey'),
          apiKeyHint: t('importSonarr.apiKeyHint'),
          previewFailed: t('importSonarr.previewFailed'),
          previewing: t('importSonarr.previewing'),
          preview: t('importRadarr.preview'),
        },
      }}
      Mapping={MappingStep}
      Run={RunStep}
    />
  )
}

function MappingStep({ preview, url, apiKey, onBack, onStarted }: { preview: SonarrImportPreview; url: string; apiKey: string; onBack: () => void; onStarted: () => void }) {
  const { t } = useTranslation()
  const labels = useSonarrLabels()
  const shaped = useMemo(() => sonarrMappingPreview(preview), [preview])
  const form = useMappingForm(shaped, preview.suggestedVersionName)

  const start = useMutation({
    mutationFn: () => {
      const body: SonarrImportRequest = {
        url,
        apiKey,
        versionName: form.versionName.trim(),
        profileMap: form.profileMap,
        rootFolderMap: form.rootFolderMap,
        importTags: form.importTags,
        importExclusions: form.importExclusions,
        importHistory: form.importHistory,
        importBlocklist: form.importBlocklist,
        importProfileQualities: form.importProfileQualities,
        importCustomFormats: form.importCustomFormats,
        importNaming: form.importNaming,
        keepMonitored: form.keepMonitored,
        follow: form.follow,
      }
      return sonarrMigration.start(body)
    },
    onSuccess: onStarted,
    onError: (e) => toastError(e, t('importRadarr.startFailed')),
  })

  const types = Object.entries(preview.seriesTypes)
    .map(([type, count]) => `${count} ${type}`)
    .join(', ')

  return (
    <div className="flex flex-col gap-6" data-testid="sonarr-mapping">
      <p className="text-sm">
        {t('importSonarr.summary', {
          version: preview.sonarrVersion,
          series: preview.series,
          types,
          episodes: preview.episodes,
          files: preview.episodeFiles,
          monitored: preview.monitored,
          already: preview.alreadyInLibrary,
          exclusions: preview.exclusions,
          history: preview.historyRecords,
          blocklist: preview.blocklist,
        })}
      </p>
      {preview.languageProfiles.length > 0 && <p className="max-w-3xl text-xs text-muted-foreground">{t('importSonarr.languageProfiles', { names: preview.languageProfiles.join(', ') })}</p>}

      <VersionNameField app="sonarr" value={form.versionName} onChange={form.setVersionName} valid={form.versionValid} hint={t('importSonarr.versionNameHint')} />

      <section className="flex flex-col gap-3">
        <h2 className="text-xl font-semibold tracking-tight">{t('importRadarr.profiles')}</h2>
        <ProfileMappingTable preview={shaped} value={form.profileMap} onChange={form.setProfileMap} labels={labels} kind="series" allowCreate />
        <p className="max-w-3xl text-xs text-muted-foreground">{t('importSonarr.profilesHint')}</p>
      </section>

      <section className="flex flex-col gap-3">
        <h2 className="text-xl font-semibold tracking-tight">{t('importSonarr.customFormats')}</h2>
        <p className="max-w-3xl text-xs text-muted-foreground">{t('importSonarr.customFormatsHint')}</p>
        {(preview.customFormats ?? []).length === 0 ? (
          <p className="text-sm text-muted-foreground">{t('importSonarr.noFormats')}</p>
        ) : (
          <TableFrame>
            <Table data-testid="sonarr-formats">
              <TableHeader>
                <TableRow>
                  <TableHead>{t('importSonarr.formatSonarr')}</TableHead>
                  <TableHead>{t('importSonarr.formatOutcome')}</TableHead>
                  <TableHead>{t('importSonarr.formatBigarr')}</TableHead>
                </TableRow>
              </TableHeader>
              <TableBody>
                {(preview.customFormats ?? []).map((f) => (
                  <TableRow key={f.sonarrId}>
                    <TableCell className="font-medium">{f.sonarrName}</TableCell>
                    <TableCell>
                      <Badge variant={f.outcome === 'reused' ? 'secondary' : 'outline'}>{t(`importSonarr.formatOutcomes.${f.outcome}`)}</Badge>
                    </TableCell>
                    <TableCell className="whitespace-normal">
                      {f.bigarrName}
                      {f.notes.map((note) => (
                        <span key={note} className="block text-xs text-amber-700 dark:text-amber-300">
                          {note}
                        </span>
                      ))}
                    </TableCell>
                  </TableRow>
                ))}
              </TableBody>
            </Table>
          </TableFrame>
        )}
        <Toggle id="sonarr-import-custom-formats" label={t('importSonarr.importCustomFormats')} checked={form.importCustomFormats} onChange={form.setImportCustomFormats} />
        <Toggle id="sonarr-import-naming" label={t('importSonarr.importNaming')} checked={form.importNaming} onChange={form.setImportNaming} />
      </section>

      <section className="flex flex-col gap-3">
        <h2 className="text-xl font-semibold tracking-tight">{t('importRadarr.rootFolders')}</h2>
        <RootFolderMappingTable preview={shaped} value={form.rootFolderMap} onChange={form.setRootFolderMap} labels={labels} kind="series" />
        <p className="max-w-3xl text-xs text-muted-foreground">
          {t('importSonarr.rootFoldersHint')}{' '}
          <Link to="/settings/library" className="underline underline-offset-4">
            {t('nav.settingsLibrary')}
          </Link>
        </p>
      </section>

      <TagsSection app="sonarr" tags={preview.tags} noTags={t('importSonarr.noTags')} checked={form.importTags} onChange={form.setImportTags} />

      <section className="flex flex-col gap-3">
        <h2 className="text-xl font-semibold tracking-tight">{t('importRadarr.options')}</h2>
        <Toggle id="sonarr-import-exclusions" label={t('importRadarr.importExclusions')} checked={form.importExclusions} onChange={form.setImportExclusions} disabled={preview.exclusions === 0} />
        <Toggle id="sonarr-import-profile-qualities" label={t('importSonarr.importProfileQualities')} checked={form.importProfileQualities} onChange={form.setImportProfileQualities} />
        <Toggle id="sonarr-import-history" label={t('importSonarr.importHistory')} checked={form.importHistory} onChange={form.setImportHistory} disabled={preview.historyRecords === 0} />
        <Toggle id="sonarr-import-blocklist" label={t('importSonarr.importBlocklist')} checked={form.importBlocklist} onChange={form.setImportBlocklist} disabled={preview.blocklist === 0} />
        <Toggle id="sonarr-keep-monitored" label={t('importSonarr.keepMonitored')} checked={form.keepMonitored} onChange={form.setKeepMonitored} />
        <Toggle id="sonarr-follow" label={t('importSonarr.follow')} hint={t('importSonarr.followHint')} checked={form.follow} onChange={form.setFollow} />
      </section>

      <StartBar app="sonarr" onBack={onBack} onStart={() => start.mutate()} canStart={form.canStart} pending={start.isPending} incomplete={t('importSonarr.mappingIncomplete')} />
    </div>
  )
}

function RunStep({ status, onAgain }: { status: SonarrImportStatus; onAgain: () => void }) {
  const { t } = useTranslation()

  const counters = [
    [t('importSonarr.seriesAdded'), status.seriesAdded],
    [t('importRadarr.versionsAdded'), status.versionsAdded],
    [t('importRadarr.versionsUpdated'), status.versionsUpdated],
    [t('importSonarr.episodesAdded'), status.episodesAdded],
    [t('importRadarr.filesAdded'), status.filesAdded],
    [t('importRadarr.filesMissing'), status.filesMissing],
    [t('importRadarr.skipped'), status.skipped],
    [t('importRadarr.failed'), status.failed],
    [t('importRadarr.tagsAdded'), status.tagsAdded],
    [t('importRadarr.exclusionsAdded'), status.exclusionsAdded],
    [t('importRadarr.historyAdded'), status.historyAdded],
    [t('importRadarr.blocklistAdded'), status.blocklistAdded],
    [t('importSonarr.customFormatsAdded'), status.customFormatsAdded ?? 0],
    [t('importSonarr.customFormatsReused'), status.customFormatsReused ?? 0],
    [t('importSonarr.customFormatsRenamed'), status.customFormatsRenamed ?? 0],
    [t('importRadarr.profilesScored'), status.profilesScored],
    [t('importRadarr.profileQualitiesCopied'), status.profileQualitiesCopied],
    [t('importSonarr.namingImported'), status.namingImported ? 1 : 0],
  ] as const

  return (
    <ImportRunStep
      app="sonarr"
      status={status}
      counters={counters}
      issues={{
        noIssues: t('importSonarr.noIssues'),
        titleHead: t('importSonarr.issueTitle'),
        idHead: t('importSonarr.issueTvdb'),
        issues: status.issues.map((issue, i) => ({
          key: `${issue.tvdbId}-${i}`,
          title:
            issue.seriesId !== null ? (
              <Link to="/series/$seriesId" params={{ seriesId: String(issue.seriesId) }} className="underline-offset-4 hover:underline">
                {issue.title}
              </Link>
            ) : (
              issue.title
            ),
          id: issue.tvdbId,
          reason: issue.reason,
        })),
      }}
      again={t('importSonarr.again')}
      onAgain={onAgain}
    />
  )
}
