import { useEffect, useMemo, useRef, useState, type ComponentType, type FormEvent, type ReactNode } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { cn } from 'cn'
import { UploadIcon } from 'lucide-react'
import { useTranslation } from 'react-i18next'
import { TableFrame } from '@/components/TableFrame'
import type { RadarrImportPreview, RadarrImportPreviewRequest, RadarrImportState, RadarrTagPreview } from '@/api/client'
import { ErrorAlert } from '@/components/ErrorAlert'
import { Toggle } from '@/components/Toggle'
import { Alert, AlertDescription } from '@/components/ui/alert'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import { Input } from '@/components/ui/input'
import { Label } from '@/components/ui/label'
import { Progress } from '@/components/ui/progress'
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from '@/components/ui/table'
import { mappingComplete, slugPattern, suggestedMapping } from '@/features/settings/RadarrMapping'
import { formatBytes } from '@/i18n'
import { toastError } from '@/lib/toastError'

/**
 * What the "moving in" pages share: following a background import and its report, for Radarr and Sonarr the connection
 * form, for Seerr and Tautulli the upload of their database.
 */

type ImportProgressStatus = { state: RadarrImportState; total: number; processed: number; current: string | null; error: string | null }

export const isImportBusy = (status: { state: RadarrImportState } | undefined) => status?.state === 'queued' || status?.state === 'running'

/**
 * The import's status, polled while it runs, and the step shown. A page opened while an import runs (or just ran)
 * shows it rather than an empty form; `invalidate` lists the query keys a finished import made stale.
 */
export function useImportRun<S extends { state: RadarrImportState }, Step extends string>({
  queryKey,
  queryFn,
  firstStep,
  invalidate,
}: {
  queryKey: string
  queryFn: () => Promise<S>
  firstStep: Step
  /** A constant: it is a dependency of the effect that invalidates. */
  invalidate: readonly string[]
}) {
  const queryClient = useQueryClient()
  const [step, setStep] = useState<Step | 'run' | null>(null)
  const status = useQuery({
    queryKey: [queryKey],
    queryFn,
    refetchInterval: (query) => (isImportBusy(query.state.data) ? 1000 : false),
  })

  useEffect(() => {
    if (step !== null || !status.data) return
    setStep(status.data.state === 'idle' ? firstStep : 'run')
  }, [step, status.data, firstStep])

  const importState = status.data?.state
  useEffect(() => {
    if (importState !== 'completed') return
    for (const key of invalidate) {
      void queryClient.invalidateQueries({ queryKey: [key] })
    }
  }, [importState, queryClient, invalidate])

  return { step, setStep, status }
}

/** Address and API key of the application to read, then the preview. `app` prefixes the ids and test ids. */
export function ConnectForm({
  app,
  url,
  onUrl,
  apiKey,
  onApiKey,
  placeholder,
  texts,
  error,
  pending,
  onSubmit,
}: {
  app: 'radarr' | 'sonarr'
  url: string
  onUrl: (url: string) => void
  apiKey: string
  onApiKey: (apiKey: string) => void
  placeholder: string
  texts: ConnectTexts
  error: unknown
  pending: boolean
  onSubmit: () => void
}) {
  const submit = (e: FormEvent) => {
    e.preventDefault()
    onSubmit()
  }
  return (
    <form className="flex max-w-xl flex-col gap-4" onSubmit={submit} data-testid={`${app}-connect-form`}>
      <div className="grid grid-cols-1 content-start gap-2">
        <Label htmlFor={`${app}-url`}>{texts.url}</Label>
        <Input id={`${app}-url`} value={url} onChange={(e) => onUrl(e.target.value)} placeholder={placeholder} autoFocus />
        <p className="text-xs text-muted-foreground">{texts.urlHint}</p>
      </div>
      <div className="grid grid-cols-1 content-start gap-2">
        <Label htmlFor={`${app}-key`}>{texts.apiKey}</Label>
        <Input id={`${app}-key`} type="password" value={apiKey} onChange={(e) => onApiKey(e.target.value)} autoComplete="off" />
        <p className="text-xs text-muted-foreground">{texts.apiKeyHint}</p>
      </div>
      <ErrorAlert error={error} fallback={texts.previewFailed} />
      <div>
        <Button type="submit" disabled={pending || url.trim().length === 0 || apiKey.trim().length === 0} data-testid={`${app}-preview`}>
          {pending ? texts.previewing : texts.preview}
        </Button>
      </div>
    </form>
  )
}

type ConnectTexts = { url: string; urlHint: string; apiKey: string; apiKeyHint: string; previewFailed: string; previewing: string; preview: string }

/**
 * A Radarr or Sonarr import page: connect, map, follow the run. `queryKey` is the import status's query, `stale` the
 * query keys a finished import made stale (a constant), `Mapping` and `Run` the steps that differ per application.
 */
export function ImportAppPage<P, S extends { state: RadarrImportState }>({
  app,
  queryKey,
  api,
  stale,
  texts,
  placeholder,
  Mapping,
  Run,
}: {
  app: 'radarr' | 'sonarr'
  queryKey: string
  api: { preview: (body: RadarrImportPreviewRequest) => Promise<P>; status: () => Promise<S> }
  stale: readonly string[]
  texts: { title: string; intro: string; connect: ConnectTexts }
  placeholder: string
  Mapping: ComponentType<{ preview: P; url: string; apiKey: string; onBack: () => void; onStarted: () => void }>
  Run: ComponentType<{ status: S; onAgain: () => void }>
}) {
  const queryClient = useQueryClient()
  const [url, setUrl] = useState('')
  const [apiKey, setApiKey] = useState('')
  const [preview, setPreview] = useState<P | null>(null)

  const { step, setStep, status } = useImportRun({ queryKey, queryFn: api.status, firstStep: 'connect' as 'connect' | 'map', invalidate: stale })

  const previewMutation = useMutation({
    mutationFn: () => api.preview({ url: url.trim(), apiKey: apiKey.trim() }),
    onSuccess: (result) => {
      setPreview(result)
      setStep('map')
    },
  })

  return (
    <>
      <h2 className="text-xl font-semibold tracking-tight">{texts.title}</h2>
      <p className="max-w-3xl text-sm text-muted-foreground">{texts.intro}</p>

      {(step === 'connect' || step === null) && (
        <ConnectForm
          app={app}
          url={url}
          onUrl={setUrl}
          apiKey={apiKey}
          onApiKey={setApiKey}
          placeholder={placeholder}
          texts={texts.connect}
          error={previewMutation.error}
          pending={previewMutation.isPending}
          onSubmit={() => previewMutation.mutate()}
        />
      )}

      {step === 'map' && preview && (
        <Mapping
          preview={preview}
          url={url.trim()}
          apiKey={apiKey.trim()}
          onBack={() => setStep('connect')}
          onStarted={() => {
            void queryClient.invalidateQueries({ queryKey: [queryKey] })
            setStep('run')
          }}
        />
      )}

      {step === 'run' && status.data && (
        <Run
          status={status.data}
          onAgain={() => {
            setPreview(null)
            setStep('connect')
          }}
        />
      )}
    </>
  )
}

/**
 * The mapping step's form state, Radarr's and Sonarr's alike: the version name, the two mappings as the preview
 * suggests them (`preview` in the tables' shape), the options every import has, and whether it can start.
 */
export function useMappingForm(preview: RadarrImportPreview, suggestedVersionName: string) {
  const [versionName, setVersionName] = useState(suggestedVersionName)
  const [profileMap, setProfileMap] = useState<Record<number, number>>(() => suggestedMapping(preview).profileMap)
  const [rootFolderMap, setRootFolderMap] = useState<Record<string, number>>(() => suggestedMapping(preview).rootFolderMap)
  const [importTags, setImportTags] = useState(true)
  const [importExclusions, setImportExclusions] = useState(true)
  const [importHistory, setImportHistory] = useState(true)
  const [importBlocklist, setImportBlocklist] = useState(true)
  const [importCustomFormats, setImportCustomFormats] = useState(true)
  const [importProfileQualities, setImportProfileQualities] = useState(true)
  const [importNaming, setImportNaming] = useState(true)
  const [keepMonitored, setKeepMonitored] = useState(true)
  const [follow, setFollow] = useState(false)

  const versionValid = slugPattern.test(versionName.trim())
  const mapped = useMemo(() => mappingComplete(preview, { profileMap, rootFolderMap }), [preview, profileMap, rootFolderMap])
  const canStart = versionValid && mapped

  return {
    versionName,
    setVersionName,
    profileMap,
    setProfileMap,
    rootFolderMap,
    setRootFolderMap,
    importTags,
    setImportTags,
    importExclusions,
    setImportExclusions,
    importHistory,
    setImportHistory,
    importBlocklist,
    setImportBlocklist,
    importCustomFormats,
    setImportCustomFormats,
    importProfileQualities,
    setImportProfileQualities,
    importNaming,
    setImportNaming,
    keepMonitored,
    setKeepMonitored,
    follow,
    setFollow,
    versionValid,
    canStart,
  }
}

/** The name of the version the import creates, with its hint and, when it is not a slug, the error. */
export function VersionNameField({ app, value, onChange, valid, hint }: { app: 'radarr' | 'sonarr'; value: string; onChange: (value: string) => void; valid: boolean; hint: string }) {
  const { t } = useTranslation()
  return (
    <section className="flex max-w-xl flex-col gap-2">
      <Label htmlFor={`${app}-version-name`}>{t('importRadarr.versionName')}</Label>
      <Input id={`${app}-version-name`} value={value} onChange={(e) => onChange(e.target.value)} aria-invalid={!valid} />
      <p className="text-xs text-muted-foreground">{hint}</p>
      {!valid && <p className="text-xs text-destructive">{t('importRadarr.versionNameInvalid')}</p>}
    </section>
  )
}

/** The tags in use, with their count, and whether to bring them; `noTags` when none is used. */
export function TagsSection({
  app,
  tags,
  noTags,
  checked,
  onChange,
}: {
  app: 'radarr' | 'sonarr'
  tags: RadarrTagPreview[]
  noTags: string
  checked: boolean
  onChange: (value: boolean) => void
}) {
  const { t } = useTranslation()
  const usedTags = tags.filter((tag) => tag.movies > 0)
  return (
    <section className="flex flex-col gap-3">
      <h2 className="text-xl font-semibold tracking-tight">{t('importRadarr.tags')}</h2>
      {usedTags.length === 0 ? (
        <p className="text-sm text-muted-foreground">{noTags}</p>
      ) : (
        <div className="flex flex-wrap gap-2">
          {usedTags.map((tag) => (
            <Badge key={tag.id} variant="secondary">
              {tag.label} · {tag.movies}
            </Badge>
          ))}
        </div>
      )}
      <Toggle id={`${app}-import-tags`} label={t('importRadarr.importTags')} checked={checked} onChange={onChange} disabled={usedTags.length === 0} />
    </section>
  )
}

/** Back and start under the mapping; `incomplete` says why it cannot start yet. */
export function StartBar({
  app,
  onBack,
  onStart,
  canStart,
  pending,
  incomplete,
}: {
  app: 'radarr' | 'sonarr'
  onBack: () => void
  onStart: () => void
  canStart: boolean
  pending: boolean
  incomplete: string
}) {
  const { t } = useTranslation()
  return (
    <div className="flex flex-wrap items-center gap-3">
      <Button type="button" variant="ghost" onClick={onBack}>
        {t('importRadarr.back')}
      </Button>
      <Button type="button" onClick={onStart} disabled={!canStart || pending} data-testid={`${app}-start`}>
        {pending ? t('importRadarr.starting') : t('importRadarr.start')}
      </Button>
      {!canStart && <span className="text-xs text-muted-foreground">{incomplete}</span>}
    </div>
  )
}

/** The run step of a Radarr or Sonarr import: its report, its issues and, once it is over, a fresh start. */
export function ImportRunStep({
  app,
  status,
  counters,
  issues,
  again,
  onAgain,
}: {
  app: 'radarr' | 'sonarr'
  status: ImportProgressStatus
  counters: readonly (readonly [string, number])[]
  issues: Omit<Parameters<typeof ImportIssues>[0], 'busy'>
  again: string
  onAgain: () => void
}) {
  const busy = isImportBusy(status)
  return (
    <div className="flex flex-col gap-6" data-testid={`${app}-run`}>
      <ImportReport status={status} counters={counters} />

      <ImportIssues busy={busy} {...issues} />

      {!busy && (
        <div>
          <Button type="button" variant="outline" onClick={onAgain} data-testid={`${app}-again`}>
            {again}
          </Button>
        </div>
      )}
    </div>
  )
}

/** Counts read well with their thousands apart: 12,480 plays. */
export const importNumber = new Intl.NumberFormat('en-GB')

/** One number of a preview or a report, under its label; `hint` adds a line of detail. */
export function ImportFigure({ label, value, hint }: { label: string; value: number | string; hint?: string }) {
  return (
    <div className="rounded-lg border p-3">
      <dt className="text-xs text-muted-foreground">{label}</dt>
      <dd className="text-lg font-semibold tabular-nums">{typeof value === 'number' ? importNumber.format(value) : value}</dd>
      {hint && <dd className="text-xs text-muted-foreground">{hint}</dd>}
    </div>
  )
}

/**
 * The progress bar while the import runs, the counters once it is over. `counters` pairs a label with its number.
 * `texts` are the words of an import that has its own (Radarr's otherwise), `columns` how many counters a wide screen
 * puts on a line, `children` what the report adds under the counters.
 */
export function ImportReport({
  status,
  counters,
  texts,
  columns = 'lg:grid-cols-5',
  children,
}: {
  status: ImportProgressStatus
  counters: readonly (readonly [string, number])[]
  texts?: { progress: string; queued: string; processed: string; report: string; reportFailed: string }
  columns?: string
  children?: ReactNode
}) {
  const { t } = useTranslation()
  const progress = status.total > 0 ? Math.round((status.processed / status.total) * 100) : 0
  const words = texts ?? {
    progress: t('importRadarr.progress'),
    queued: t('importRadarr.queued'),
    processed: t('importRadarr.processedOf', { processed: importNumber.format(status.processed), total: importNumber.format(status.total) }),
    report: t('importRadarr.report'),
    reportFailed: t('importRadarr.reportFailed'),
  }

  if (isImportBusy(status)) {
    return (
      <section className="flex max-w-xl flex-col gap-2">
        <h2 className="text-xl font-semibold tracking-tight">{words.progress}</h2>
        <Progress value={progress} />
        <span className="text-xs text-muted-foreground">
          {status.state === 'queued' ? words.queued : words.processed}
          {status.current ? ` · ${status.current}` : ''}
        </span>
      </section>
    )
  }

  return (
    <section className="flex flex-col gap-3">
      <h2 className="text-xl font-semibold tracking-tight">{status.state === 'failed' ? words.reportFailed : words.report}</h2>
      {status.error && (
        <Alert variant="destructive">
          <AlertDescription>{status.error}</AlertDescription>
        </Alert>
      )}
      <dl className={cn('grid grid-cols-2 gap-3 sm:grid-cols-3', columns)}>
        {counters.map(([label, value]) => (
          <ImportFigure key={label} label={label} value={value} />
        ))}
      </dl>
      {children}
    </section>
  )
}

/**
 * Sending a copy of a database to the server, for an import that reads one: how much has gone so far, and its size
 * once it is in. The path the server kept it under goes to `onPath`.
 */
export function useDatabaseUpload({
  upload,
  onPath,
  failed,
}: {
  upload: (file: File, onProgress: (share: number) => void) => Promise<{ path: string; bytes: number }>
  onPath: (path: string) => void
  failed: string
}) {
  const [share, setShare] = useState<number | null>(null)
  const [bytes, setBytes] = useState<number | null>(null)
  const mutation = useMutation({
    mutationFn: (file: File) => upload(file, setShare),
    onSuccess: (result) => {
      onPath(result.path)
      setBytes(result.bytes)
    },
    onError: (e) => toastError(e, failed),
    onSettled: () => setShare(null),
  })
  return { pending: mutation.isPending, send: (file: File) => mutation.mutate(file), share, bytes }
}

/** The upload button of such an import, with the progress of the upload and the size once uploaded. */
export function DatabaseUploadField({
  upload,
  accept,
  texts,
}: {
  upload: ReturnType<typeof useDatabaseUpload>
  accept: string
  texts: { upload: string; uploading: string; uploaded: (size: string) => string; hint: string }
}) {
  const fileInput = useRef<HTMLInputElement>(null)
  return (
    <div className="flex flex-col gap-2">
      <div className="flex flex-wrap items-center gap-3">
        <input
          ref={fileInput}
          type="file"
          accept={accept}
          className="hidden"
          onChange={(e) => {
            const file = e.target.files?.[0]
            e.target.value = ''
            if (file) upload.send(file)
          }}
        />
        <Button type="button" variant="outline" onClick={() => fileInput.current?.click()} disabled={upload.pending}>
          <UploadIcon />
          {upload.pending ? texts.uploading : texts.upload}
        </Button>
        {upload.bytes !== null && !upload.pending && <span className="text-xs text-muted-foreground">{texts.uploaded(formatBytes(upload.bytes))}</span>}
      </div>
      {upload.share !== null && <Progress value={Math.round(upload.share * 100)} className="max-w-xs" />}
      <p className="text-xs text-muted-foreground">{texts.hint}</p>
    </div>
  )
}

/** What the import could not bring, one line each: the title (a link when it is in the library), its external id, the reason. */
export function ImportIssues({
  busy,
  noIssues,
  titleHead,
  idHead,
  issues,
}: {
  busy: boolean
  noIssues: string
  titleHead: string
  idHead: string
  issues: { key: string; title: ReactNode; id: number | null; reason: string }[]
}) {
  const { t } = useTranslation()
  return (
    <section className="flex flex-col gap-3">
      <h2 className="text-xl font-semibold tracking-tight">{t('importRadarr.issues')}</h2>
      {issues.length === 0 ? (
        <p className="text-sm text-muted-foreground">{busy ? '' : noIssues}</p>
      ) : (
        <TableFrame>
          <Table>
            <TableHeader>
              <TableRow>
                <TableHead>{titleHead}</TableHead>
                <TableHead>{idHead}</TableHead>
                <TableHead>{t('importRadarr.issueReason')}</TableHead>
              </TableRow>
            </TableHeader>
            <TableBody>
              {issues.map((issue) => (
                <TableRow key={issue.key}>
                  <TableCell className="font-medium">{issue.title}</TableCell>
                  <TableCell className="tabular-nums">{issue.id ?? t('common.none')}</TableCell>
                  <TableCell className="whitespace-normal">{issue.reason}</TableCell>
                </TableRow>
              ))}
            </TableBody>
          </Table>
        </TableFrame>
      )}
    </section>
  )
}
