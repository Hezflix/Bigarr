import type { FormEvent, ReactNode } from 'react'
import { type UseMutationResult, useQuery } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { profilesFor, quality } from '@/api/client'
import { ErrorAlert } from '@/components/ErrorAlert'
import { IdSelect } from '@/components/IdSelect'
import { Button } from '@/components/ui/button'
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from '@/components/ui/dialog'
import { Input } from '@/components/ui/input'
import { Label } from '@/components/ui/label'

/**
 * The part a film version's and a series version's edit dialogs share: the form, its header, the name field, the
 * quality profile, the error and the footer. Each dialog keeps its own state and request, and passes its own fields:
 * `beforeProfile` between the name and the profile, `children` after the profile. `testId` names the form and prefixes
 * the ids of the name, the profile and the save button.
 */
export function VersionDialogShell({
  kind,
  title,
  subtitle,
  testId,
  nameLabel,
  name,
  onName,
  profileId,
  onProfile,
  save,
  onClose,
  beforeProfile,
  children,
}: {
  kind: 'movies' | 'series'
  title: string
  subtitle: string
  testId: string
  nameLabel: string
  name: string
  onName: (name: string) => void
  profileId: number
  onProfile: (id: number) => void
  save: UseMutationResult<unknown, Error, void>
  onClose: () => void
  beforeProfile?: ReactNode
  children?: ReactNode
}) {
  const { t } = useTranslation()
  const profiles = useQuery({ queryKey: ['qualityProfiles'], queryFn: quality.profiles, select: profilesFor(kind) })
  const submit = (e: FormEvent) => {
    e.preventDefault()
    save.mutate()
  }

  return (
    <Dialog open onOpenChange={(open) => !open && onClose()}>
      <DialogContent>
        <form onSubmit={submit} className="flex flex-col gap-4" data-testid={testId}>
          <DialogHeader>
            <DialogTitle>{title}</DialogTitle>
            <DialogDescription>{subtitle}</DialogDescription>
          </DialogHeader>
          <div className="grid gap-2">
            <Label htmlFor={`${testId}-name`}>{nameLabel}</Label>
            <Input id={`${testId}-name`} value={name} onChange={(e) => onName(e.target.value)} autoFocus />
          </div>
          {beforeProfile}
          <div className="grid gap-2">
            <Label htmlFor={`${testId}-profile`}>{t('addMovie.qualityProfile')}</Label>
            <IdSelect id={`${testId}-profile`} value={profileId} onChange={onProfile} options={profiles.data?.map((p) => ({ id: p.id, label: p.name }))} />
          </div>
          {children}
          <ErrorAlert error={save.error} />
          <DialogFooter>
            <Button type="button" variant="ghost" onClick={onClose}>
              {t('common.cancel')}
            </Button>
            <Button type="submit" disabled={save.isPending || name.trim() === ''} data-testid={`${testId}-save`}>
              {t('common.save')}
            </Button>
          </DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  )
}
