import { type FormEvent, memo, type ReactNode, useEffect, useLayoutEffect, useRef, useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { cn } from 'cn'
import { CheckIcon, CombineIcon, Loader2Icon } from 'lucide-react'
import { useTranslation } from 'react-i18next'
import { toast } from 'sonner'
import { ErrorAlert } from '@/components/ErrorAlert'
import { PathPicker } from '@/components/PathPicker'
import { QualitySelect } from '@/components/QualitySelect'
import { type ManualImportExtra, manualImport, type TransferMode, transferModes } from '@/api/client'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import { Checkbox } from '@/components/ui/checkbox'
import { DialogFooter } from '@/components/ui/dialog'
import { Input } from '@/components/ui/input'
import { Label } from '@/components/ui/label'
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select'
import { Skeleton } from '@/components/ui/skeleton'
import { TableCell } from '@/components/ui/table'
import { extraSummary } from '@/features/import/extraFiles'
import { isApplePlatform, isImportShortcut, isPathShortcut } from '@/features/palette/keys'
import { formatBytes } from '@/i18n'
import { toastError } from '@/lib/toastError'

/** What the film and series manual imports share: everything about the file itself, nothing about what it is matched to. */

export type TransferChoice = 'default' | TransferMode

/**
 * The listing a manual import shows: the path typed, the path listed and the files under it, or the files behind the
 * queued download `grabId`. `scope` goes into the query key before the load count (the series import's `seriesId`).
 */
export function useImportListing<T>({ key, scope = [], grabId, initialPath, list }: { key: string; scope?: unknown[]; grabId?: number; initialPath?: string; list: (source: { grabId: number } | { path: string }) => Promise<T> }) {
  const [path, setPath] = useState(initialPath ?? '')
  const [loadedPath, setLoadedPath] = useState<string | null>(initialPath ?? null)
  // Each Load lists the folder again, the same path included: after an import its files have moved or been replaced.
  const [loads, setLoads] = useState(0)
  const load = (p: string) => {
    setLoadedPath(p)
    setLoads((n) => n + 1)
  }
  const listing = useQuery({
    queryKey: [key, grabId ?? null, grabId ? null : loadedPath, ...scope, loads],
    queryFn: () => list(grabId ? { grabId } : { path: loadedPath ?? '' }),
    enabled: !!grabId || !!loadedPath,
    retry: false,
    staleTime: Number.POSITIVE_INFINITY,
  })
  return { path, setPath, load, listing }
}

/**
 * The import itself: sends the ticked `items` with the counter running, keeps the scroller at its bottom as the
 * results land, toasts how many went in (`successKey`) and each failure, then refreshes each of `invalidate` in turn.
 */
export function useImportRun<I, R extends { imported: boolean; reason?: string | null }>({
  items,
  mode,
  importFn,
  results,
  setResults,
  successKey,
  invalidate,
}: {
  items: I[]
  mode: TransferChoice
  importFn: (items: I[], transferMode: TransferMode | null, progressId: string) => Promise<R[]>
  results: R[] | null
  setResults: (results: R[]) => void
  successKey: 'manualImport.importCount' | 'seriesImport.importedCount'
  invalidate: string[]
}) {
  const { t } = useTranslation()
  const queryClient = useQueryClient()
  const counter = useImportProgress()
  const bottom = useBottomHold(results)
  const run = useMutation({
    mutationFn: () => importFn(items, mode === 'default' ? null : mode, counter.begin(items.length)),
    onSuccess: async (outcome) => {
      bottom.hold()
      setResults(outcome)
      const ok = outcome.filter((r) => r.imported).length
      counter.finish(ok)
      if (ok > 0) toast.success(t(successKey, { count: ok }))
      for (const r of outcome.filter((r) => !r.imported)) toast.error(t('manualImport.failed', { reason: r.reason }))
      for (const queryKey of invalidate) await queryClient.invalidateQueries({ queryKey: [queryKey] })
    },
    onError: (e) => {
      counter.end()
      toastError(e, t('manualImport.importFailed'))
    },
  })
  return { run, counter, bottom }
}

/** The path to list, for an import that does not start from a queued download. */
export function ImportPathForm({ id, path, onPath, placeholder, loading, onLoad }: { id: string; path: string; onPath: (path: string) => void; placeholder: string; loading: boolean; onLoad: (path: string) => void }) {
  const { t } = useTranslation()
  const load = (e: FormEvent) => {
    e.preventDefault()
    // Enter keeps the focus in the path field: leaving it closes the folder suggestions over the listing.
    if (document.activeElement instanceof HTMLElement) document.activeElement.blur()
    if (path.trim()) onLoad(path.trim())
  }
  // Cmd/Ctrl+L, which would go to the browser's address bar, goes to this path instead, its text selected to retype.
  useEffect(() => {
    const onKeyDown = (event: KeyboardEvent) => {
      const input = document.getElementById(id)
      if (!isPathShortcut(event) || !(input instanceof HTMLInputElement)) return
      event.preventDefault()
      // Scrolled to on purpose: Safari's focus() does not scroll a dialog that has been scrolled down to its listing.
      // The whole form comes into view, its label with it.
      input.focus({ preventScroll: true })
      const form = input.closest('form') ?? input
      form.scrollIntoView({ block: 'nearest' })
      input.select()
    }
    window.addEventListener('keydown', onKeyDown, true)
    return () => window.removeEventListener('keydown', onKeyDown, true)
  }, [id])
  return (
    <form className="flex flex-wrap items-end gap-2" onSubmit={load}>
      <div className="grid min-w-64 flex-1 gap-2">
        <Label htmlFor={id}>{t('manualImport.path')}</Label>
        <PathPicker id={id} value={path} onChange={onPath} placeholder={placeholder} className="font-mono text-xs" testId={`${id}-input`} />
      </div>
      <Button type="submit" variant="outline" disabled={!path.trim() || loading}>
        {t('manualImport.load')}
      </Button>
    </form>
  )
}

/** The listing while it loads, when it failed, and when it found no file. */
export function ImportListingState({ fetching, error, empty }: { fetching: boolean; error: unknown; empty: boolean }) {
  const { t } = useTranslation()
  return (
    <>
      {fetching && (
        <div className="flex flex-col gap-2">
          <Skeleton className="h-8 w-full" />
          <Skeleton className="h-8 w-2/3" />
        </div>
      )}

      <ErrorAlert error={error} fallback={t('manualImport.loadFailed')} />

      {empty && <p className="text-sm text-muted-foreground">{t('manualImport.empty')}</p>}
    </>
  )
}

/**
 * The file's own cell: path, size and what its name says, the side files to bring with it (all ticked at first), then
 * the outcome once imported. `children` is what a kind adds below.
 */
export function ImportFileCell({
  file,
  edition,
  selected,
  extras,
  onExtras,
  extrasLabel,
  extrasTestId,
  result,
  className,
  children,
}: {
  file: { relativePath: string; size: number; isSample: boolean; releaseGroup: string | null; languages: string[]; extras: ManualImportExtra[] }
  edition?: string | null
  selected: boolean
  /** Paths of the listed extra files the user keeps. */
  extras: string[]
  onExtras: (paths: string[]) => void
  extrasLabel: string
  extrasTestId?: string
  result: { imported: boolean; destinationPath: string | null; reason: string | null } | undefined
  className: string
  children?: ReactNode
}) {
  const { t } = useTranslation()
  return (
    <TableCell className={cn('min-w-[16rem] align-top whitespace-normal', className)}>
      <span className="block break-all text-sm">{file.relativePath}</span>
      <span className="mt-1 flex flex-wrap items-center gap-1 text-xs text-muted-foreground">
        <span>{formatBytes(file.size)}</span>
        {file.isSample && <Badge variant="outline">{t('manualImport.sample')}</Badge>}
        {edition && <Badge variant="outline">{edition}</Badge>}
        {file.languages.length > 0 && <span>{file.languages.join(', ')}</span>}
      </span>
      {file.extras.length > 0 && (
        <div className="mt-2 grid gap-1" data-testid={extrasTestId}>
          <span className="text-xs font-medium text-muted-foreground">{extrasLabel}</span>
          {file.extras.map((extra) => (
            <label key={extra.path} className="flex items-start gap-2 text-xs">
              <Checkbox
                checked={extras.includes(extra.path)}
                onCheckedChange={(v) => onExtras(v === true ? [...extras, extra.path] : extras.filter((p) => p !== extra.path))}
                disabled={!selected}
                aria-label={t('manualImport.selectExtra', { name: extra.relativePath })}
                className="mt-0.5"
              />
              <span className="grid">
                <span className="break-all">{extra.relativePath}</span>
                <span className="text-muted-foreground">{extraSummary(extra, t)}</span>
              </span>
            </label>
          ))}
        </div>
      )}
      {result && (
        <span className={cn('mt-1 block break-all text-xs', result.imported ? 'text-emerald-600 dark:text-emerald-400' : 'text-destructive')}>
          {result.imported ? t('manualImport.imported', { path: result.destinationPath }) : t('manualImport.failed', { reason: result.reason })}
        </span>
      )}
      {children}
    </TableCell>
  )
}

/**
 * The file's quality, Unknown included: the import keeps what it detected until the user picks another. Memoised: its
 * list of every quality is most of a row, and ticking all the rows leaves it alone. Give it a stable `onChange`.
 */
export const ImportQualityCell = memo(function ImportQualityCell({ value, onChange }: { value: number; onChange: (qualityId: number) => void }) {
  return (
    <TableCell className="align-top">
      <QualitySelect value={value} onChange={onChange} allowUnknown size="sm" className="min-w-36" />
    </TableCell>
  )
})

/**
 * The file's release group, the one the names give until the user types another. `value` null is untouched: the import
 * then keeps what it parses itself; blank imports the file without a group.
 */
export function ImportReleaseGroupCell({ value, detected, onChange, fileName }: { value: string | null; detected: string | null; onChange: (group: string) => void; fileName: string }) {
  const { t } = useTranslation()
  return (
    <TableCell className="align-top">
      <Input
        value={value ?? detected ?? ''}
        onChange={(e) => onChange(e.target.value)}
        placeholder={t('manualImport.noReleaseGroup')}
        aria-label={t('manualImport.releaseGroupLabel', { name: fileName })}
        spellCheck={false}
        autoComplete="off"
        className="h-8 w-32 text-xs"
        data-testid="manual-import-release-group"
      />
    </TableCell>
  )
}

/** How the files travel (the library's setting unless changed here), then close and import. */
export function ImportFooter({
  id,
  mode,
  onMode,
  defaultMode,
  count,
  running,
  progress,
  onRun,
  onClose,
  runTestId,
}: {
  id: string
  mode: TransferChoice
  onMode: (mode: TransferChoice) => void
  /** Undefined until the listing has loaded. */
  defaultMode: TransferMode | undefined
  count: number
  running: boolean
  /** From the click until a moment after the response: the files done out of those sent, then how many went in. */
  progress?: ImportProgress | null
  onRun: () => void
  onClose: () => void
  runTestId: string
}) {
  const { t } = useTranslation()
  const busy = running || !!progress
  // Cmd/Ctrl+I presses the import button from anywhere in the dialog, on the same terms as a click.
  const ready = !busy && count > 0
  const runRef = useRef(onRun)
  runRef.current = onRun
  useEffect(() => {
    const onKeyDown = (event: KeyboardEvent) => {
      if (!isImportShortcut(event)) return
      event.preventDefault()
      if (ready) runRef.current()
    }
    window.addEventListener('keydown', onKeyDown, true)
    return () => window.removeEventListener('keydown', onKeyDown, true)
  }, [ready])
  return (
    <DialogFooter className="items-center gap-2 sm:justify-between">
      <div className="flex items-center gap-2">
        <Label htmlFor={id} className="text-muted-foreground">
          {t('manualImport.transferMode')}
        </Label>
        <Select value={mode} onValueChange={(v) => onMode(v as TransferChoice)}>
          <SelectTrigger id={id} size="sm" className="min-w-52">
            <SelectValue />
          </SelectTrigger>
          <SelectContent>
            <SelectItem value="default">{t('manualImport.useDefault', { mode: defaultMode ? t(`mediaManagement.transferModes.${defaultMode}`) : '…' })}</SelectItem>
            {transferModes.map((m) => (
              <SelectItem key={m} value={m}>
                {t(`mediaManagement.transferModes.${m}`)}
              </SelectItem>
            ))}
          </SelectContent>
        </Select>
      </div>
      <div className="flex gap-2">
        <Button type="button" variant="ghost" onClick={onClose}>
          {t('common.close')}
        </Button>
        {/* Busy, the button stays focusable (aria-disabled, not disabled): a disabled button drops the focus, and a keyboard user would lose their place. */}
        <Button
          type="button"
          onClick={busy ? undefined : onRun}
          disabled={count === 0 && !busy}
          aria-disabled={busy || undefined}
          className={cn(busy && 'pointer-events-none opacity-50')}
          data-testid={runTestId}
          title={t('manualImport.importShortcut', { keys: isApplePlatform() ? '⌘I' : 'Ctrl+I' })}
          aria-keyshortcuts="Control+I Meta+I"
          aria-busy={busy && progress?.stage !== 'done'}
        >
          {progress?.stage === 'done' ? <CheckIcon /> : busy && <Loader2Icon className="animate-spin" />}
          {progress?.stage === 'done'
            ? t('manualImport.importedProgress', { done: progress.imported, total: progress.total })
            : progress
              ? t('manualImport.importingProgress', { done: progress.done, total: progress.total })
              : running
                ? t('manualImport.importing')
                : t('manualImport.importCount', { count })}
        </Button>
      </div>
    </DialogFooter>
  )
}

/** A random v4 id; `crypto.randomUUID` exists only on HTTPS or localhost, and Bigarr is often reached over plain HTTP. */
const newProgressId = () => {
  const b = crypto.getRandomValues(new Uint8Array(16))
  b[6] = (b[6] & 0x0f) | 0x40
  b[8] = (b[8] & 0x3f) | 0x80
  const hex = Array.from(b, (x) => x.toString(16).padStart(2, '0')).join('')
  return `${hex.slice(0, 8)}-${hex.slice(8, 12)}-${hex.slice(12, 16)}-${hex.slice(16, 20)}-${hex.slice(20)}`
}

/** Where the button is: counting files, holding n/n a moment once the response is in, then saying how many went in. */
type ImportStage = 'running' | 'complete' | 'done'

type ImportProgress = { stage: ImportStage; done: number; total: number; imported: number }

/**
 * The dialog's scroller, kept at its bottom when the results land. They add a line under each file, above the footer:
 * without this, a user scrolled down to watch the import button sees it pushed out of view. `hold` notes, just
 * before the results are set, whether the scroller is at its bottom; once they render, it goes back there.
 */
function useBottomHold(results: unknown) {
  const ref = useRef<HTMLDivElement>(null)
  const atBottom = useRef(false)
  useLayoutEffect(() => {
    const el = ref.current
    if (results && atBottom.current && el) el.scrollTop = el.scrollHeight
    atBottom.current = false
  }, [results])
  return {
    ref,
    hold: () => {
      const el = ref.current
      atBottom.current = !!el && el.scrollHeight - el.scrollTop - el.clientHeight < 2
    },
  }
}

/** How long the button holds n/n before it says how many went in. */
const completeMs = 700

/**
 * The counter on the import button: `begin` names the import about to be sent, the server counts its files under
 * that id, and this polls the count until `finish` (or `end` on an error). The total is the number sent, so the
 * button reads 0/n at once; after the response it shows n/n, then how many files were imported until `dismiss`,
 * the user's next click in the dialog. Keys do not count: Cmd alone (Cmd+Tab, a shortcut) would clear it unseen.
 */
function useImportProgress() {
  const [run, setRun] = useState<{ id: string; total: number; stage: ImportStage; imported: number } | null>(null)
  const poll = useQuery({
    queryKey: ['manualImportProgress', run?.id],
    queryFn: () => manualImport.progress(run?.id ?? ''),
    enabled: run?.stage === 'running',
    refetchInterval: 500,
    refetchIntervalInBackground: true,
    retry: false,
    gcTime: 0,
  })
  // The server forgets the import once its last file is through, a moment before the response arrives: keep the last count.
  const last = useRef(0)
  if (poll.data) last.current = Math.max(last.current, poll.data.done)

  const stage = run?.stage
  useEffect(() => {
    if (stage !== 'complete') return
    const timer = setTimeout(() => setRun((r) => (r?.stage === 'complete' ? { ...r, stage: 'done' } : r)), completeMs)
    return () => clearTimeout(timer)
  }, [stage])

  return {
    begin: (total: number) => {
      const id = newProgressId()
      last.current = 0
      setRun({ id, total, stage: 'running', imported: 0 })
      return id
    },
    /** The response is in: every file went through, `imported` of them into the library. */
    finish: (imported: number) => setRun((r) => (r === null ? null : { ...r, stage: 'complete', imported })),
    end: () => setRun(null),
    /** The user moved on: "Imported" gives way to the import button. Earlier stages ignore it. */
    dismiss: () => setRun((r) => (r?.stage === 'done' ? null : r)),
    progress: run ? ({ stage: run.stage, done: run.stage === 'running' ? Math.min(last.current, run.total) : run.total, total: run.total, imported: run.imported } satisfies ImportProgress) : null,
  }
}

/** The files stitched after this row's, in order, into the one file it imports. */
export function MergedParts({ parts, onUnmerge, testId }: { parts: string[]; onUnmerge: () => void; testId: string }) {
  const { t } = useTranslation()
  return (
    <div className="mt-2 grid gap-1 rounded-md border border-dashed px-2 py-1.5 text-xs" data-testid={`${testId}-parts`}>
      <span className="flex items-center gap-1 font-medium text-muted-foreground">
        <CombineIcon className="size-3.5" />
        {t('manualImport.merge.with', { count: parts.length })}
        <button type="button" className="ml-auto font-normal underline underline-offset-4 hover:text-foreground" onClick={onUnmerge} data-testid={`${testId}-unmerge`}>
          {t('manualImport.merge.undo')}
        </button>
      </span>
      {parts.map((name, i) => (
        <span key={name} className="break-all">
          <span className="tabular-nums text-muted-foreground">{i + 2}. </span>
          {name}
        </span>
      ))}
      <span className="text-muted-foreground">{t('manualImport.merge.note')}</span>
    </div>
  )
}
