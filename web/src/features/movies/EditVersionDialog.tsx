import { useState } from 'react'
import { useMutation } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { movies, type MinimumAvailability, type Movie, type Version, type VersionMode } from '@/api/client'
import { Label } from '@/components/ui/label'
import { AvailabilitySelect } from '@/components/AvailabilitySelect'
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select'
import { VersionDialogShell } from '@/features/library/VersionDialogShell'

/**
 * A film version's settings: name, mode, quality profile, minimum availability. Its folder, monitoring and constraints
 * have their own controls. Mounted only while open, so the fields start from the version every time.
 */
export function EditVersionDialog({ movie, version, onClose, onSaved }: { movie: Movie; version: Version; onClose: () => void; onSaved: () => void }) {
  const { t } = useTranslation()
  const [name, setName] = useState(version.name)
  const [mode, setMode] = useState<VersionMode>(version.mode)
  const [profileId, setProfileId] = useState(version.qualityProfileId)
  const [availability, setAvailability] = useState<MinimumAvailability>(version.minimumAvailability ?? 'released')

  const save = useMutation({
    mutationFn: () => movies.updateVersion(movie.id, version.id, { name: name.trim(), mode, qualityProfileId: profileId, minimumAvailability: availability }),
    onSuccess: () => {
      onSaved()
      onClose()
    },
  })

  return (
    <VersionDialogShell
      kind="movies"
      title={t('versions.editTitle', { name: version.name })}
      subtitle={movie.title}
      testId="edit-version"
      nameLabel={t('versions.name')}
      name={name}
      onName={setName}
      profileId={profileId}
      onProfile={setProfileId}
      save={save}
      onClose={onClose}
      beforeProfile={
        <div className="grid gap-2">
          <Label htmlFor="edit-version-mode">{t('versions.mode')}</Label>
          <Select value={mode} onValueChange={(value) => setMode(value as VersionMode)}>
            <SelectTrigger id="edit-version-mode" className="w-full">
              <SelectValue />
            </SelectTrigger>
            <SelectContent>
              <SelectItem value="managed">{t('versions.modeManaged')}</SelectItem>
              <SelectItem value="oneShot">{t('versions.modeOneShot')}</SelectItem>
            </SelectContent>
          </Select>
        </div>
      }
    >
      <div className="grid gap-2">
        <Label htmlFor="edit-version-availability">{t('versions.minAvailability')}</Label>
        <AvailabilitySelect id="edit-version-availability" value={availability} onChange={setAvailability} />
      </div>
    </VersionDialogShell>
  )
}
