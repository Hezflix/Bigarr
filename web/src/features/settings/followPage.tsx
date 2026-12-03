import { useEffect, useMemo, useState, type ComponentType, type FormEvent } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Link } from '@tanstack/react-router'
import { CopyIcon, FlaskConicalIcon, PencilIcon, PlusIcon, RefreshCwIcon, Trash2Icon } from 'lucide-react'
import type { CustomTypeOptions } from 'i18next'
import { useTranslation } from 'react-i18next'
import { toast } from 'sonner'
import {
  KEY_MASK,
  shadow,
  type FollowedSonarr,
  type FollowedSonarrRequest,
  type RadarrImportPreview,
  type RadarrImportPreviewRequest,
  type ShadowStatus,
} from '@/api/client'
import { TableFrame } from '@/components/TableFrame'
import { PageHeader } from '@/components/PageHeader'
import { IconAction } from '@/components/IconAction'
import { ErrorAlert } from '@/components/ErrorAlert'
import { Alert, AlertDescription, AlertTitle } from '@/components/ui/alert'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import { Input } from '@/components/ui/input'
import { Label } from '@/components/ui/label'
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from '@/components/ui/table'
import { mappingComplete, ProfileMappingTable, RootFolderMappingTable, slugPattern, type MappingLabels, type RadarrMappingValue } from '@/features/settings/RadarrMapping'
import { Toggle } from '@/components/Toggle'
import { failingStyle, offStyle, okStyle } from '@/features/settings/followStyles'
import { formatDateTime } from '@/i18n'
import { sameDestination } from '@/lib/address'
import { toastError } from '@/lib/toastError'
import { EntryDialog, RemoveDialog, TestButton, useRemoval } from '@/features/settings/crud'

/** What a followed Radarr and a followed Sonarr have in common: a followed Radarr is a followed Sonarr plus its own fields. */
type FollowedApp = FollowedSonarr
type FollowedAppRequest = FollowedSonarrRequest

/** Each page has its own namespace (`radarrFollow`, `sonarrFollow`), with the same keys. */
type FollowWord = keyof CustomTypeOptions['resources']['translation']['radarrFollow']
/** The keys a page takes from its import page's namespace (`importRadarr`, `importSonarr`). */
type ImportWord = 'url' | 'apiKeyHint' | 'previewFailed' | 'mappingIncomplete' | 'keepMonitored' | 'title'

export type FormSetter<R> = <K extends keyof R>(key: K, value: R[K]) => void

/** Everything a follow page does differently for Radarr and for Sonarr. */
export type FollowKind<F extends FollowedApp, R extends FollowedAppRequest, P extends { suggestedVersionName: string }, T extends { version: string | null }> = {
  /** Picks the i18n namespaces and the test ids (`followed-radarr-…`). */
  app: 'radarr' | 'sonarr'
  /** The app's name, for the suggested name of a new entry and the placeholders. */
  appName: 'Radarr' | 'Sonarr'
  /** The prefix of the form's element ids. */
  idPrefix: string
  urlPlaceholder: string
  api: {
    add: (body: R) => Promise<F>
    update: (id: number, body: R) => Promise<F>
    remove: (id: number) => Promise<unknown>
    test: (body: R) => Promise<T>
    testSaved: (id: number, body?: R) => Promise<T>
    preview: (id: number) => Promise<P>
    sync: (id: number) => Promise<{ name: string; summary: string }>
    webhookPath: (id: number) => string
  }
  /** The import's preview, read with the form's address and key. */
  importPreview: (body: RadarrImportPreviewRequest) => Promise<P>
  status: (s: ShadowStatus) => { on: boolean; picks: number; grabs: number; list: F[] | null }
  compare: { to: '/activity/compare' | '/activity/compare-sonarr'; navKey: 'compare' | 'compareSonarr'; queryKey: string }
  /** The search of the empty table's link to the import page. */
  importSearch?: { tab: 'sonarr' }
  /** The count a successful test shows, under its interpolation name. */
  testCount: (result: T) => { movies: number } | { series: number }
  emptyForm: () => R
  toForm: (followed: F) => R
  /** The preview as the mapping tables read it. */
  mappingPreview: (preview: P) => RadarrImportPreview
  /** The mapping a load suggests. */
  suggest: (preview: P) => RadarrMappingValue
  useMappingLabels: () => MappingLabels | undefined
  mappingKind: 'movies' | 'series'
  /** Toggles only one app has, shown between "keep monitored" and "enabled". */
  ExtraToggles?: ComponentType<{ form: R; set: FormSetter<R> }>
}

function followWords(app: 'radarr' | 'sonarr') {
  const f = (key: FollowWord) => (app === 'sonarr' ? (`sonarrFollow.${key}` as const) : (`radarrFollow.${key}` as const))
  const imp = (key: ImportWord) => (app === 'sonarr' ? (`importSonarr.${key}` as const) : (`importRadarr.${key}` as const))
  return { f, imp }
}

/**
 * Settings → Followed Radarrs / Sonarrs: the apps Bigarr runs next to in shadow mode. Each one maps to a version; Bigarr
 * reads its history (its grabs) and follows its library, and Activity → Compare puts its grabs next to Bigarr's picks.
 */
export function FollowPage<F extends FollowedApp, R extends FollowedAppRequest, P extends { suggestedVersionName: string }, T extends { version: string | null }>({
  kind,
}: {
  kind: FollowKind<F, R, P, T>
}) {
  const { t } = useTranslation()
  const { f, imp } = followWords(kind.app)
  const queryClient = useQueryClient()
  const status = useQuery({ queryKey: ['shadow'], queryFn: shadow.status, refetchInterval: 60_000 })
  const [editing, setEditing] = useState<F | 'new' | null>(null)
  const invalidate = () => queryClient.invalidateQueries({ queryKey: ['shadow'] })

  const sync = useMutation({
    mutationFn: (id: number) => kind.api.sync(id),
    onSuccess: async (pass) => {
      toast.success(t(f('synced'), { name: pass.name, summary: pass.summary }))
      await invalidate()
      await queryClient.invalidateQueries({ queryKey: [kind.compare.queryKey] })
    },
    onError: async (e) => {
      toastError(e, t(f('syncFailed')))
      await invalidate()
    },
  })
  const test = useMutation({
    mutationFn: (id: number) => kind.api.testSaved(id),
    onSuccess: (result) => toast.success(t(f('testOk'), { version: result.version ?? '?', ...kind.testCount(result) })),
    onError: (e) => toastError(e, t(f('testFailed'))),
  })
  const removal = useRemoval<F>({ remove: kind.api.remove, onRemoved: invalidate, failed: t(f('removeFailed')) })

  const s = status.data
  const st = s ? kind.status(s) : null
  const apps = st?.list ?? []

  return (
    <>
      <PageHeader title={t(f('title'))}>
        <Button type="button" size="sm" className="ml-auto" onClick={() => setEditing('new')} data-testid={`add-followed-${kind.app}`}>
          <PlusIcon />
          {t(f('add'))}
        </Button>
      </PageHeader>
      <p className="max-w-3xl text-sm text-muted-foreground">
        {t(f('intro'))}{' '}
        <Link to={kind.compare.to} className="underline underline-offset-4">
          {t(`nav.${kind.compare.navKey}`)}
        </Link>
      </p>

      {st && (
        <Alert className="max-w-3xl" data-testid="shadow-mode-status">
          <AlertTitle>{st.on ? t(f('shadowOn')) : t(f('shadowOff'))}</AlertTitle>
          <AlertDescription>{st.on ? t(f('shadowOnHint'), { picks: st.picks, grabs: st.grabs }) : t(f('shadowOffHint'))}</AlertDescription>
        </Alert>
      )}

      <TableFrame>
        <Table data-testid={`followed-${kind.app}s-table`}>
          <TableHeader>
            <TableRow>
              <TableHead>{t(f('name'))}</TableHead>
              <TableHead>{t(f('version'))}</TableHead>
              <TableHead>{t(f('state'))}</TableHead>
              <TableHead>{t(f('lastPass'))}</TableHead>
              <TableHead className="text-right">{t(f('grabs'))}</TableHead>
              <TableHead className="text-right">{t('versions.actions')}</TableHead>
            </TableRow>
          </TableHeader>
          <TableBody>
            {apps.map((app) => {
              const failing = app.lastErrorAt !== null && (app.lastSyncAt === null || app.lastErrorAt > app.lastSyncAt)
              return (
                <TableRow key={app.id} data-testid={`followed-${kind.app}-${app.id}`}>
                  <TableCell className="align-top">
                    <span className="font-medium">{app.name}</span>
                    <span className="block text-xs text-muted-foreground break-all">{app.url}</span>
                  </TableCell>
                  <TableCell className="align-top">
                    <Badge variant="secondary">{app.versionName}</Badge>
                  </TableCell>
                  <TableCell className="align-top">
                    <span className="flex flex-wrap gap-1">
                      <Badge variant="outline" className={app.enabled ? okStyle : offStyle}>
                        {app.enabled ? t(f('enabled')) : t(f('disabled'))}
                      </Badge>
                      {failing && (
                        <Badge variant="outline" className={failingStyle}>
                          {t(f('failing'))}
                        </Badge>
                      )}
                    </span>
                  </TableCell>
                  <TableCell className="max-w-md align-top whitespace-normal">
                    <span className="text-sm">{app.lastSyncAt ? formatDateTime(app.lastSyncAt) : t(f('never'))}</span>
                    {failing ? (
                      <span className="block text-xs text-destructive">{app.lastError}</span>
                    ) : (
                      app.lastSummary && <span className="block text-xs text-muted-foreground">{app.lastSummary}</span>
                    )}
                    <span className="block text-xs text-muted-foreground">{t(f('checkpoint'), { date: formatDateTime(app.historyCheckpoint) })}</span>
                    <span className="block text-xs text-muted-foreground" data-testid={`followed-${kind.app}-webhook`}>
                      {app.lastWebhookAt ? t(f('webhookLast'), { event: app.lastWebhookEvent ?? '?', date: formatDateTime(app.lastWebhookAt) }) : t(f('webhookNever'))}
                    </span>
                  </TableCell>
                  <TableCell className="align-top text-right tabular-nums">
                    {app.grabs}
                    {app.inFlight > 0 && <span className="block text-xs text-muted-foreground">{t(f('inFlight'), { count: app.inFlight })}</span>}
                  </TableCell>
                  <TableCell className="align-top">
                    <div className="flex items-center justify-end gap-1">
                      <IconAction label={t(f('sync'))} onClick={() => sync.mutate(app.id)} disabled={sync.isPending}>
                        <RefreshCwIcon className={sync.isPending && sync.variables === app.id ? 'animate-spin' : undefined} />
                      </IconAction>
                      <IconAction label={t(f('test'))} onClick={() => test.mutate(app.id)} disabled={test.isPending}>
                        <FlaskConicalIcon className={test.isPending && test.variables === app.id ? 'animate-pulse' : undefined} />
                      </IconAction>
                      <IconAction label={t(f('edit'))} onClick={() => setEditing(app)}>
                        <PencilIcon />
                      </IconAction>
                      <IconAction label={t(f('delete'))} onClick={() => removal.ask(app)} destructive>
                        <Trash2Icon />
                      </IconAction>
                    </div>
                  </TableCell>
                </TableRow>
              )
            })}
            {s && apps.length === 0 && (
              <TableRow>
                <TableCell colSpan={6} className="whitespace-normal text-muted-foreground">
                  {t(f('empty'))}{' '}
                  <Link to="/settings/import" {...(kind.importSearch ? { search: kind.importSearch } : {})} className="underline underline-offset-4">
                    {t(imp('title'))}
                  </Link>
                </TableCell>
              </TableRow>
            )}
          </TableBody>
        </Table>
      </TableFrame>
      <p className="max-w-3xl text-xs text-muted-foreground">{t(f('readOnlyHint'))}</p>

      {editing !== null && (
        <FollowedAppDialog key={editing === 'new' ? 'new' : editing.id} kind={kind} followed={editing === 'new' ? null : editing} onClose={() => setEditing(null)} onSaved={() => void invalidate()} />
      )}

      <RemoveDialog
        removal={removal}
        title={t(f('deleteTitle'))}
        description={t(f('confirmDelete'), { name: removal.pending?.name ?? '' })}
        confirmLabel={t(f('delete'))}
      />
    </>
  )
}

function FollowedAppDialog<F extends FollowedApp, R extends FollowedAppRequest, P extends { suggestedVersionName: string }, T extends { version: string | null }>({
  kind,
  followed,
  onClose,
  onSaved,
}: {
  kind: FollowKind<F, R, P, T>
  followed: F | null
  onClose: () => void
  onSaved: () => void
}) {
  const { t } = useTranslation()
  const { f, imp } = followWords(kind.app)
  const labels = kind.useMappingLabels()
  const [form, setForm] = useState<R>(followed ? kind.toForm(followed) : kind.emptyForm())
  const [preview, setPreview] = useState<P | null>(null)
  // The stored key is only kept for the address it was saved with: moving the scheme, host or port empties the field.
  const set: FormSetter<R> = (key, value) =>
    setForm((current) => {
      const next = { ...current, [key]: value }
      return followed !== null && next.apiKey === KEY_MASK && !sameDestination(followed.url, next.url) ? { ...next, apiKey: '' } : next
    })
  const addressMoved = followed !== null && !sameDestination(followed.url, form.url)

  const keyTyped = (form.apiKey ?? '').trim().length > 0 && form.apiKey !== KEY_MASK
  const payload = (): R => ({ ...form, name: form.name.trim(), url: form.url.trim(), apiKey: keyTyped ? (form.apiKey ?? '').trim() : KEY_MASK, versionName: form.versionName.trim() })

  // A saved app whose URL and key are untouched is read with its stored key: the key never comes back to the browser.
  const load = useMutation({
    mutationFn: () =>
      followed && !keyTyped && form.url.trim() === followed.url ? kind.api.preview(followed.id) : kind.importPreview({ url: form.url.trim(), apiKey: (form.apiKey ?? '').trim() }),
    onSuccess: (result) => {
      setPreview(result)
      // A new form takes the suggestions; an edited one keeps its mapping and only fills the gaps.
      const suggested = kind.suggest(result)
      setForm((current) => ({
        ...current,
        name: current.name.trim() ? current.name : `${kind.appName} ${result.suggestedVersionName}`,
        versionName: followed ? current.versionName : result.suggestedVersionName,
        profileMap: { ...suggested.profileMap, ...current.profileMap },
        rootFolderMap: { ...suggested.rootFolderMap, ...current.rootFolderMap },
      }))
    },
  })
  // An existing app loads its mapping data once, when the dialog opens.
  // biome-ignore lint/correctness/useExhaustiveDependencies: runs once, when the dialog opens
  useEffect(() => {
    if (followed) load.mutate()
  }, [])

  const save = useMutation({
    mutationFn: () => (followed ? kind.api.update(followed.id, payload()) : kind.api.add(payload())),
    onSuccess: () => {
      onSaved()
      onClose()
    },
  })
  const test = useMutation({
    mutationFn: () => (followed ? kind.api.testSaved(followed.id, payload()) : kind.api.test(payload())),
    onSuccess: (result: T) => toast.success(t(f('testOk'), { version: result.version ?? '?', ...kind.testCount(result) })),
    onError: (e) => toastError(e, t(f('testFailed'))),
  })

  const versionValid = slugPattern.test(form.versionName.trim())
  const mapped = useMemo(
    () => (preview ? mappingComplete(kind.mappingPreview(preview), form) : Object.keys(form.profileMap).length > 0 && Object.keys(form.rootFolderMap).length > 0),
    [kind, preview, form],
  )
  const connectable = form.url.trim().length > 0 && (keyTyped || followed !== null)
  const canSubmit = form.name.trim().length > 0 && connectable && versionValid && mapped

  const submit = (e: FormEvent) => {
    e.preventDefault()
    save.mutate()
  }

  const id = (name: string) => `${kind.idPrefix}-${name}`
  const ExtraToggles = kind.ExtraToggles

  return (
    <EntryDialog
      title={followed ? t(f('editTitle'), { name: followed.name }) : t(f('new'))}
      description={t(f('dialogHint'))}
      className="max-h-[90dvh] overflow-y-auto sm:max-w-3xl"
      formTestId={`followed-${kind.app}-form`}
      onClose={onClose}
      onSubmit={submit}
      error={save.error}
      footerStart={
        <TestButton onClick={() => test.mutate()} pending={test.isPending} disabled={!connectable} label={t(f('test'))} pendingLabel={t(f('testing'))} testId={`followed-${kind.app}-test`} />
      }
      submitLabel={t(f('save'))}
      submitDisabled={save.isPending || !canSubmit}
      submitTestId={`followed-${kind.app}-save`}
    >
      <div className="my-6 grid gap-4 sm:grid-cols-2">
        <div className="grid grid-cols-1 content-start gap-2">
          <Label htmlFor={id('name')}>{t(f('name'))}</Label>
          <Input id={id('name')} value={form.name} onChange={(e) => set('name', e.target.value)} placeholder={`${kind.appName} 4k`} autoFocus />
        </div>
        <div className="grid grid-cols-1 content-start gap-2">
          <Label htmlFor={id('version')}>{t(f('version'))}</Label>
          <Input id={id('version')} value={form.versionName} onChange={(e) => set('versionName', e.target.value)} aria-invalid={!versionValid} />
          <p className="text-xs text-muted-foreground">{versionValid ? t(f('versionHint')) : t('importRadarr.versionNameInvalid')}</p>
        </div>
        <div className="grid grid-cols-1 gap-2 sm:col-span-2">
          <Label htmlFor={id('url')}>{t(imp('url'))}</Label>
          <Input id={id('url')} value={form.url} onChange={(e) => set('url', e.target.value)} placeholder={kind.urlPlaceholder} />
        </div>
        <div className="grid grid-cols-1 gap-2 sm:col-span-2">
          <Label htmlFor={id('key')}>{t('importRadarr.apiKey')}</Label>
          <Input
            id={id('key')}
            type="password"
            value={form.apiKey ?? ''}
            onFocus={() => form.apiKey === KEY_MASK && set('apiKey', '')}
            onChange={(e) => set('apiKey', e.target.value)}
            placeholder={followed && !addressMoved ? t(f('keyKept')) : undefined}
            autoComplete="new-password"
          />
          <p className="text-xs text-muted-foreground">{followed ? (addressMoved && !keyTyped ? t(f('keyAddressChanged')) : t(f('keyHintSaved'))) : t(imp('apiKeyHint'))}</p>
        </div>

        <div className="flex flex-col gap-3 sm:col-span-2">
          <div className="flex flex-wrap items-center gap-3">
            <h3 className="font-medium">{t(f('mapping'))}</h3>
            <Button type="button" variant="outline" size="sm" onClick={() => load.mutate()} disabled={load.isPending || !connectable} data-testid={`followed-${kind.app}-load`}>
              <RefreshCwIcon className={load.isPending ? 'animate-spin' : undefined} />
              {preview ? t(f('reload')) : t(f('load'))}
            </Button>
          </div>
          <ErrorAlert error={load.error} fallback={t(imp('previewFailed'))} />
          {preview ? (
            <>
              <ProfileMappingTable preview={kind.mappingPreview(preview)} labels={labels} kind={kind.mappingKind} value={form.profileMap} onChange={(value) => set('profileMap', value)} />
              <RootFolderMappingTable preview={kind.mappingPreview(preview)} labels={labels} kind={kind.mappingKind} value={form.rootFolderMap} onChange={(value) => set('rootFolderMap', value)} />
              {!mapped && <p className="text-xs text-muted-foreground">{t(imp('mappingIncomplete'))}</p>}
            </>
          ) : (
            <p className="text-xs text-muted-foreground">{t(f('mappingHint'))}</p>
          )}
        </div>

        <WebhookHelp kind={kind} followed={followed} />

        <div className="flex flex-col gap-3 sm:col-span-2">
          <Toggle id={id('tags')} label={t('importRadarr.importTags')} checked={form.importTags} onChange={(value) => set('importTags', value)} />
          <Toggle id={id('monitored')} label={t(imp('keepMonitored'))} checked={form.keepMonitored} onChange={(value) => set('keepMonitored', value)} />
          {ExtraToggles && <ExtraToggles form={form} set={set} />}
          <Toggle id={id('enabled')} label={t(f('enabledToggle'))} hint={t(f('enabledHint'))} checked={form.enabled} onChange={(value) => set('enabled', value)} />
        </div>
      </div>
    </EntryDialog>
  )
}

/**
 * What to paste in Radarr or Sonarr → Settings → Connect → Webhook so a pass runs within seconds of an event instead of
 * at the next scheduled one. The address is Bigarr's as the app reaches it; the key is any Bigarr API key (Settings →
 * Connect).
 */
function WebhookHelp<F extends FollowedApp, R extends FollowedAppRequest, P extends { suggestedVersionName: string }, T extends { version: string | null }>({
  kind,
  followed,
}: {
  kind: FollowKind<F, R, P, T>
  followed: F | null
}) {
  const { t } = useTranslation()
  const { f } = followWords(kind.app)
  const url = followed ? `${window.location.origin}${kind.api.webhookPath(followed.id)}?apikey=YOUR_API_KEY` : null
  return (
    <div className="flex flex-col gap-2 sm:col-span-2" data-testid={`followed-${kind.app}-webhook-help`}>
      <h3 className="font-medium">{t(f('webhookTitle'))}</h3>
      {url ? (
        <>
          <div className="flex items-center gap-2">
            <code className="min-w-0 flex-1 rounded bg-muted px-2 py-1.5 text-xs break-all">{url}</code>
            <Button
              type="button"
              variant="outline"
              size="icon"
              aria-label={t(f('webhookCopy'))}
              onClick={() => {
                void navigator.clipboard?.writeText(url).then(() => toast.success(t(f('webhookCopied'))))
              }}
            >
              <CopyIcon />
            </Button>
          </div>
          <p className="text-xs text-muted-foreground">
            {t(f('webhookHint'))}{' '}
            <Link to="/settings/connect" className="underline underline-offset-4">
              {t('nav.settingsConnect')}
            </Link>
          </p>
        </>
      ) : (
        <p className="text-xs text-muted-foreground">{t(f('webhookAfterSave'))}</p>
      )}
    </div>
  )
}
