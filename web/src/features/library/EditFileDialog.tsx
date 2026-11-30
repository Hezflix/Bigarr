import { type FormEvent, useState } from 'react'
import { useTranslation } from 'react-i18next'
import { ApiError } from '@/api/client'
import { Alert, AlertDescription } from '@/components/ui/alert'
import { Button } from '@/components/ui/button'
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from '@/components/ui/dialog'
import { Input } from '@/components/ui/input'
import { Label } from '@/components/ui/label'
import { OverrideFields } from '@/features/search/OverrideFields'
import { changedFacts, type FileFacts, type FileFactsChange, type SharedFileFacts } from './fileFacts'

export type { FileFacts, FileFactsChange, SharedFileFacts } from './fileFacts'

/**
 * Radarr's and Sonarr's "edit file": the release group (and the film's edition), the quality and the languages of a file,
 * when its name reads wrong. Custom formats and the cutoff follow at once; the file keeps its name until a rename.
 *
 * With <c>shared</c> instead of <c>file</c>, it edits several files at once (a season's): a field the files differ on
 * starts on "keep each file's value", and only the fields the user changes are sent.
 */
export function EditFileDialog({
  title,
  path,
  description,
  file,
  shared,
  pending,
  error,
  onSave,
  onClose,
}: {
  title?: string
  /** The one file's path, under the title. */
  path?: string
  /** What is edited, under the title, when it is not one path. */
  description?: string
  file?: FileFacts
  shared?: SharedFileFacts
  pending: boolean
  error: unknown
  onSave: (change: FileFactsChange) => void
  onClose: () => void
}) {
  const { t } = useTranslation()
  const start: SharedFileFacts = file ?? shared ?? {}
  const withEdition = file?.edition !== undefined
  // null: the files differ and the field keeps each one's value.
  const [group, setGroup] = useState<string | null>(start.releaseGroup === undefined ? null : (start.releaseGroup ?? ''))
  const [edition, setEdition] = useState(file?.edition ?? '')
  const [qualityId, setQualityId] = useState<number | null>(start.qualityId ?? null)
  const [languages, setLanguages] = useState<string[] | null>(start.languages ?? null)
  const keep = t('editFile.keep')
  const change: FileFactsChange | null = file
    ? null
    : changedFacts(start, { releaseGroup: group ?? undefined, qualityId: qualityId ?? undefined, languages: languages ?? undefined })
  const unchanged = change !== null && Object.keys(change).length === 0

  const submit = (event: FormEvent) => {
    event.preventDefault()
    if (change) onSave(change)
    else if (qualityId !== null && languages !== null) onSave({ releaseGroup: group ?? '', ...(withEdition ? { edition } : {}), qualityId, languages })
  }

  return (
    <Dialog open onOpenChange={(open) => !open && onClose()}>
      <DialogContent className="sm:max-w-xl" data-testid="edit-file-dialog">
        <form onSubmit={submit} className="grid gap-4">
          <DialogHeader>
            <DialogTitle>{title ?? t('editFile.title')}</DialogTitle>
            {path !== undefined ? (
              <DialogDescription className="break-all font-mono text-xs">{path}</DialogDescription>
            ) : (
              <DialogDescription>{description}</DialogDescription>
            )}
          </DialogHeader>
          <div className={withEdition ? 'grid gap-4 sm:grid-cols-2' : 'grid gap-4'}>
            <div className="grid content-start gap-2">
              <Label htmlFor="edit-file-group">{t('editFile.releaseGroup')}</Label>
              <Input
                id="edit-file-group"
                value={group ?? ''}
                onChange={(e) => setGroup(e.target.value)}
                placeholder={group === null ? keep : t('editFile.none')}
                autoComplete="off"
                maxLength={255}
                data-testid="edit-file-group"
              />
            </div>
            {withEdition && (
              <div className="grid content-start gap-2">
                <Label htmlFor="edit-file-edition">{t('editFile.edition')}</Label>
                <Input id="edit-file-edition" value={edition} onChange={(e) => setEdition(e.target.value)} placeholder={t('editFile.none')} autoComplete="off" maxLength={255} data-testid="edit-file-edition" />
              </div>
            )}
          </div>
          <OverrideFields
            // 0 reads as no quality chosen: the placeholder says "keep each file's value".
            qualityId={qualityId ?? 0}
            languages={languages ?? []}
            onQuality={setQualityId}
            onLanguages={setLanguages}
            idPrefix="edit-file"
            texts={{
              qualityPlaceholder: qualityId === null && !file ? keep : t('editFile.none'),
              languagesPlaceholder: languages === null ? keep : t('editFile.noLanguage'),
              clearLanguages: t('editFile.clearLanguages'),
            }}
          />
          <p className="text-xs text-muted-foreground">{file ? t('editFile.hint') : t('editFile.sharedHint')}</p>
          {error != null && (
            <Alert variant="destructive">
              <AlertDescription>{error instanceof ApiError ? error.message : t('common.unexpectedError')}</AlertDescription>
            </Alert>
          )}
          <DialogFooter>
            <Button type="button" variant="ghost" onClick={onClose}>
              {t('common.cancel')}
            </Button>
            <Button type="submit" disabled={pending || unchanged} data-testid="edit-file-save">
              {t('common.save')}
            </Button>
          </DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  )
}
