import { useState } from 'react'
import { useMutation } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { series as seriesApi, type Series, type SeriesVersion } from '@/api/client'
import { Checkbox } from '@/components/ui/checkbox'
import { Label } from '@/components/ui/label'
import { VersionDialogShell } from '@/features/library/VersionDialogShell'

/**
 * A series version's settings: name, quality profile, season folders, new seasons. Monitoring, constraints and the
 * episodes' monitoring have their own controls. Mounted only while open, so the fields start from the version.
 */
export function EditSeriesVersionDialog({ series: s, version, onClose, onSaved }: { series: Series; version: SeriesVersion; onClose: () => void; onSaved: () => void }) {
  const { t } = useTranslation()
  const [name, setName] = useState(version.name)
  const [profileId, setProfileId] = useState(version.qualityProfileId)
  const [seasonFolder, setSeasonFolder] = useState(version.seasonFolder)
  const [monitorNew, setMonitorNew] = useState(version.monitorNewItems === 'all')

  const save = useMutation({
    mutationFn: () =>
      seriesApi.updateVersion(s.id, version.id, {
        name: name.trim(),
        qualityProfileId: profileId,
        seasonFolder,
        monitorNewItems: monitorNew ? 'all' : 'none',
        clearConstraints: false,
      }),
    onSuccess: () => {
      onSaved()
      onClose()
    },
  })

  return (
    <VersionDialogShell
      kind="series"
      title={t('versions.editTitle', { name: version.name })}
      subtitle={s.title}
      testId="edit-series-version"
      nameLabel={t('seriesDetail.versionName')}
      name={name}
      onName={setName}
      profileId={profileId}
      onProfile={setProfileId}
      save={save}
      onClose={onClose}
    >
      <div className="flex flex-col gap-3">
        <div className="flex items-center gap-2">
          <Checkbox id="edit-series-season-folder" checked={seasonFolder} onCheckedChange={(checked) => setSeasonFolder(checked === true)} />
          <Label htmlFor="edit-series-season-folder" className="font-normal">
            {t('addSeries.seasonFolder')}
          </Label>
        </div>
        <div className="flex items-center gap-2">
          <Checkbox id="edit-series-monitor-new" checked={monitorNew} onCheckedChange={(checked) => setMonitorNew(checked === true)} />
          <Label htmlFor="edit-series-monitor-new" className="font-normal">
            {t('addSeries.monitorNewItems')}
          </Label>
        </div>
      </div>
    </VersionDialogShell>
  )
}
