import { useState } from 'react'
import { useMutation, useQueryClient } from '@tanstack/react-query'
import { PencilIcon } from 'lucide-react'
import { useTranslation } from 'react-i18next'
import { toast } from 'sonner'
import { type EpisodeFile, seriesFiles } from '@/api/client'
import { IconAction } from '@/components/IconAction'
import { EditFileDialog } from '@/features/library/EditFileDialog'
import { sharedFacts } from '@/features/library/fileFacts'

/**
 * Sonarr's bulk "edit files" for one season of one version: a pencil in the season's header, the file edit in a dialog
 * where a field the files differ on keeps each file's value. A film's hardlink is the film's to describe: not counted.
 */
export function SeasonFilesEditButton({
  seriesId,
  versionId,
  versionName,
  seasonNumber,
  seasonName,
  files,
  onChanged,
}: {
  seriesId: number
  versionId: number
  versionName: string
  seasonNumber: number
  seasonName: string
  /** The season's files in this version, film hardlinks left out. */
  files: EpisodeFile[]
  onChanged: () => void
}) {
  const { t } = useTranslation()
  const queryClient = useQueryClient()
  const [open, setOpen] = useState(false)
  const label = t('editFile.season', { season: seasonName })
  const save = useMutation({
    mutationFn: (body: Parameters<typeof seriesFiles.updateSeason>[3]) => seriesFiles.updateSeason(seriesId, versionId, seasonNumber, body),
    onSuccess: (result) => {
      toast.success(t('editFile.seasonSaved', { count: result.edited }))
      setOpen(false)
      void queryClient.invalidateQueries({ queryKey: ['episodeFile', seriesId] })
      onChanged()
    },
  })

  return (
    <>
      <IconAction
        label={label}
        onClick={() => {
          save.reset()
          setOpen(true)
        }}
        className="size-7"
        testId="season-files-edit"
      >
        <PencilIcon aria-hidden="true" />
      </IconAction>
      {open && (
        <EditFileDialog
          title={label}
          description={t('editFile.seasonFiles', { count: files.length, version: versionName })}
          shared={sharedFacts(files.map((f) => ({ releaseGroup: f.releaseGroup, qualityId: f.qualityId, languages: f.languages })))}
          pending={save.isPending}
          error={save.error}
          onSave={(change) => save.mutate(change)}
          onClose={() => setOpen(false)}
        />
      )}
    </>
  )
}
