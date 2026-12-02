import { useState, type FormEvent, type ReactNode } from 'react'
import { useMutation } from '@tanstack/react-query'
import { FlaskConicalIcon } from 'lucide-react'
import { useTranslation } from 'react-i18next'
import { ConfirmDialog } from '@/components/ConfirmDialog'
import { ErrorAlert } from '@/components/ErrorAlert'
import { statusStyles } from '@/components/StatusBadge'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from '@/components/ui/dialog'
import { TableCell, TableRow } from '@/components/ui/table'
import { toastError } from '@/lib/toastError'

/**
 * What the settings pages that list entries and edit them in a dialog have in common: the delete flow, the dialog
 * around the form, its test button, and the small pieces of the table.
 */

/**
 * Deleting an entry of a list, after a confirmation: `ask` opens the dialog on an entry, `confirm` deletes it. The
 * dialog closes when the call ends either way; a failure is said in a toast.
 */
export function useRemoval<T extends { id: number }>({ remove, onRemoved, failed }: { remove: (id: number) => Promise<unknown>; onRemoved: () => unknown; failed: string }) {
  const [pending, setPending] = useState<T | null>(null)
  const mutation = useMutation({
    mutationFn: (id: number) => remove(id),
    onSuccess: async () => {
      setPending(null)
      await onRemoved()
    },
    onError: (e) => {
      setPending(null)
      toastError(e, failed)
    },
  })
  return {
    pending,
    ask: (entry: T) => setPending(entry),
    cancel: () => setPending(null),
    confirm: () => {
      if (pending) mutation.mutate(pending.id)
    },
    busy: mutation.isPending,
  }
}

/** The confirmation of a `useRemoval`. The texts name the entry through `removal.pending`. */
export function RemoveDialog({
  removal,
  title,
  description,
  confirmLabel,
}: {
  removal: { pending: unknown; cancel: () => void; confirm: () => void; busy: boolean }
  title: ReactNode
  description: ReactNode
  confirmLabel: ReactNode
}) {
  return (
    <ConfirmDialog
      open={removal.pending !== null}
      onOpenChange={(open) => !open && removal.cancel()}
      title={title}
      description={description}
      confirmLabel={confirmLabel}
      onConfirm={removal.confirm}
      disabled={removal.busy}
    />
  )
}

/**
 * The dialog an entry is added or edited in: a title, the form's fields as children, the save error, then Cancel and
 * Save. `footerStart` sits on the left of the buttons (a test button). Mounted only while open.
 */
export function EntryDialog({
  title,
  description,
  className = 'sm:max-w-2xl',
  formTestId,
  onClose,
  onSubmit,
  error,
  footerStart,
  submitLabel,
  submitDisabled,
  submitTestId,
  children,
}: {
  title: ReactNode
  description?: ReactNode
  /** Of the dialog box: its width, mostly. */
  className?: string
  formTestId: string
  onClose: () => void
  onSubmit: (event: FormEvent) => void
  error: unknown
  footerStart?: ReactNode
  submitLabel: ReactNode
  submitDisabled: boolean
  submitTestId: string
  children: ReactNode
}) {
  const { t } = useTranslation()
  const buttons = (
    <>
      <Button type="button" variant="ghost" onClick={onClose}>
        {t('common.cancel')}
      </Button>
      <Button type="submit" disabled={submitDisabled} data-testid={submitTestId}>
        {submitLabel}
      </Button>
    </>
  )
  return (
    <Dialog open onOpenChange={(open) => !open && onClose()}>
      <DialogContent className={className}>
        <form onSubmit={onSubmit} data-testid={formTestId}>
          <DialogHeader>
            <DialogTitle>{title}</DialogTitle>
            {description && <DialogDescription>{description}</DialogDescription>}
          </DialogHeader>

          {children}

          <ErrorAlert error={error} className="mb-4" />

          {footerStart ? (
            <DialogFooter className="items-center sm:justify-between">
              {footerStart}
              <div className="flex gap-2">{buttons}</div>
            </DialogFooter>
          ) : (
            <DialogFooter>{buttons}</DialogFooter>
          )}
        </form>
      </DialogContent>
    </Dialog>
  )
}

/** "Test" in an entry's dialog: tries the settings as typed, before they are saved. */
export function TestButton({ onClick, pending, disabled, label, pendingLabel, testId }: { onClick: () => void; pending: boolean; disabled: boolean; label: string; pendingLabel: string; testId: string }) {
  return (
    <Button type="button" variant="outline" onClick={onClick} disabled={pending || disabled} data-testid={testId}>
      <FlaskConicalIcon className={pending ? 'animate-pulse' : undefined} />
      {pending ? pendingLabel : label}
    </Button>
  )
}

/** Whether an entry is switched on: green when it is, grey when it is not. */
export function EnabledBadge({ enabled, on, off }: { enabled: boolean; on: string; off: string }) {
  return (
    <Badge variant="outline" className={enabled ? statusStyles.available : statusStyles.pending}>
      {enabled ? on : off}
    </Badge>
  )
}

/** The single row of a table with nothing to list. */
export function EmptyRow({ colSpan, children }: { colSpan: number; children: ReactNode }) {
  return (
    <TableRow>
      <TableCell colSpan={colSpan} className="text-muted-foreground">
        {children}
      </TableCell>
    </TableRow>
  )
}
