import { useState, type FormEvent } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { FlaskConicalIcon, PencilIcon, PlusIcon, Trash2Icon } from 'lucide-react'
import type { TFunction } from 'i18next'
import { useTranslation } from 'react-i18next'
import { toast } from 'sonner'
import { TableFrame } from '@/components/TableFrame'
import { PageHeader } from '@/components/PageHeader'
import { downloadClients, KEY_MASK, type DownloadClient, type DownloadClientImplementation, type DownloadClientRequest, type DownloadClientTestResult } from '@/api/client'
import { IconAction } from '@/components/IconAction'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import { Toggle } from '@/components/Toggle'
import { Input } from '@/components/ui/input'
import { Label } from '@/components/ui/label'
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select'
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from '@/components/ui/table'
import { toastError } from '@/lib/toastError'
import { EmptyRow, EnabledBadge, EntryDialog, RemoveDialog, TestButton, useRemoval } from '@/features/settings/crud'

const implementations: DownloadClientImplementation[] = ['qBittorrent', 'mock']

const emptyForm = (): DownloadClientRequest => ({
  name: '',
  implementation: 'qBittorrent',
  enabled: true,
  host: '',
  port: 8080,
  useSsl: false,
  urlBase: '',
  username: '',
  password: '',
  category: 'bigarr-movies',
  seriesCategory: 'bigarr-tv',
  addPaused: false,
  priority: 1,
})

const toForm = (client: DownloadClient): DownloadClientRequest => ({
  name: client.name,
  implementation: client.implementation,
  enabled: client.enabled,
  host: client.host ?? '',
  port: client.port || 8080,
  useSsl: client.useSsl,
  urlBase: client.urlBase ?? '',
  username: client.username ?? '',
  password: client.password ?? '',
  category: client.category,
  seriesCategory: client.seriesCategory,
  addPaused: client.addPaused,
  priority: client.priority,
})

function testSummary(t: TFunction, result: DownloadClientTestResult): string {
  return t(result.categoryCreated ? 'downloadClients.testOkCreated' : 'downloadClients.testOk', { version: result.version, category: result.category })
}

/** Where grabs go: qBittorrent instances and the category Bigarr owns in each. */
export function DownloadClientsPage() {
  const { t } = useTranslation()
  const queryClient = useQueryClient()
  const list = useQuery({ queryKey: ['downloadClients'], queryFn: downloadClients.list })
  const [editing, setEditing] = useState<DownloadClient | 'new' | null>(null)
  const invalidate = () => queryClient.invalidateQueries({ queryKey: ['downloadClients'] })

  const removal = useRemoval<DownloadClient>({ remove: downloadClients.remove, onRemoved: invalidate, failed: t('downloadClients.removeFailed') })
  const test = useMutation({
    mutationFn: (id: number) => downloadClients.testSaved(id),
    onSuccess: (result) => toast.success(testSummary(t, result)),
    onError: (e) => toastError(e, t('downloadClients.testFailed')),
  })

  return (
    <>
      <PageHeader title={t('downloadClients.title')}>
        <Button type="button" size="sm" className="ml-auto" onClick={() => setEditing('new')} data-testid="add-download-client">
          <PlusIcon />
          {t('downloadClients.add')}
        </Button>
      </PageHeader>
      <p className="max-w-3xl text-sm text-muted-foreground">{t('downloadClients.hint')}</p>

      <TableFrame>
        <Table data-testid="download-clients-table">
          <TableHeader>
            <TableRow>
              <TableHead>{t('downloadClients.name')}</TableHead>
              <TableHead>{t('downloadClients.implementation')}</TableHead>
              <TableHead>{t('downloadClients.categories')}</TableHead>
              <TableHead>{t('downloadClients.priority')}</TableHead>
              <TableHead>{t('downloadClients.state')}</TableHead>
              <TableHead className="text-right">{t('versions.actions')}</TableHead>
            </TableRow>
          </TableHeader>
          <TableBody>
            {list.data?.map((client) => (
              <TableRow key={client.id} data-testid={`download-client-${client.id}`}>
                <TableCell className="align-top">
                  <span className="font-medium">{client.name}</span>
                  {client.host && (
                    <span className="block text-xs text-muted-foreground">
                      {client.useSsl ? 'https' : 'http'}://{client.host}:{client.port}
                      {client.urlBase ?? ''}
                    </span>
                  )}
                </TableCell>
                <TableCell className="align-top">{t(`downloadClients.implementations.${client.implementation}`)}</TableCell>
                <TableCell className="align-top">
                  <div className="flex flex-wrap gap-1">
                    <Badge variant="secondary" title={t('downloadClients.category')}>
                      {client.category}
                    </Badge>
                    <Badge variant="outline" title={t('downloadClients.seriesCategory')}>{client.seriesCategory}</Badge>
                  </div>
                </TableCell>
                <TableCell className="align-top">{client.priority}</TableCell>
                <TableCell className="align-top">
                  <EnabledBadge enabled={client.enabled} on={t('downloadClients.enabled')} off={t('downloadClients.disabled')} />
                </TableCell>
                <TableCell className="align-top">
                  <div className="flex items-center justify-end gap-1">
                    <IconAction label={t('downloadClients.test')} onClick={() => test.mutate(client.id)} disabled={test.isPending}>
                      <FlaskConicalIcon className={test.isPending && test.variables === client.id ? 'animate-pulse' : undefined} />
                    </IconAction>
                    <IconAction label={t('downloadClients.edit')} onClick={() => setEditing(client)}>
                      <PencilIcon />
                    </IconAction>
                    <IconAction label={t('downloadClients.delete')} onClick={() => removal.ask(client)} destructive>
                      <Trash2Icon />
                    </IconAction>
                  </div>
                </TableCell>
              </TableRow>
            ))}
            {list.data?.length === 0 && (
              <EmptyRow colSpan={6}>{t('downloadClients.empty')}</EmptyRow>
            )}
          </TableBody>
        </Table>
      </TableFrame>

      {editing !== null && (
        <DownloadClientDialog
          key={editing === 'new' ? 'new' : editing.id}
          client={editing === 'new' ? null : editing}
          onClose={() => setEditing(null)}
          onSaved={() => void invalidate()}
        />
      )}

      <RemoveDialog
        removal={removal}
        title={t('downloadClients.deleteTitle')}
        description={t('downloadClients.confirmDelete', { name: removal.pending?.name ?? '' })}
        confirmLabel={t('downloadClients.delete')}
      />
    </>
  )
}

function DownloadClientDialog({ client, onClose, onSaved }: { client: DownloadClient | null; onClose: () => void; onSaved: () => void }) {
  const { t } = useTranslation()
  const [form, setForm] = useState<DownloadClientRequest>(client ? toForm(client) : emptyForm())
  // The stored password is only kept for the address it was saved with: moving the host, port or scheme empties the field.
  const sameAddress = (f: DownloadClientRequest) =>
    client === null || ((f.host ?? '').trim().toLowerCase() === (client.host ?? '').toLowerCase() && f.port === (client.port || 8080) && f.useSsl === client.useSsl)
  const set = <K extends keyof DownloadClientRequest>(key: K, value: DownloadClientRequest[K]) =>
    setForm((f) => {
      const next = { ...f, [key]: value }
      return next.password === KEY_MASK && !sameAddress(next) ? { ...next, password: '' } : next
    })
  const addressMoved = client?.password != null && !sameAddress(form)
  const isQbt = form.implementation === 'qBittorrent'

  const payload = (): DownloadClientRequest => ({
    ...form,
    name: form.name.trim(),
    host: isQbt ? form.host?.trim() || null : null,
    urlBase: isQbt ? form.urlBase?.trim() || null : null,
    username: isQbt ? form.username?.trim() || null : null,
    password: isQbt ? form.password || null : null,
    category: form.category.trim(),
    seriesCategory: form.seriesCategory.trim(),
  })

  const save = useMutation({
    mutationFn: () => (client ? downloadClients.update(client.id, payload()) : downloadClients.add(payload())),
    onSuccess: () => {
      onSaved()
      onClose()
    },
  })
  const test = useMutation({
    mutationFn: () => downloadClients.test(payload(), client?.id),
    onSuccess: (result) => toast.success(testSummary(t, result)),
    onError: (e) => toastError(e, t('downloadClients.testFailed')),
  })

  const submit = (e: FormEvent) => {
    e.preventDefault()
    save.mutate()
  }

  const canSubmit = form.name.trim().length > 0 && form.category.trim().length > 0 && form.seriesCategory.trim().length > 0 && form.seriesCategory.trim() !== form.category.trim() && (!isQbt || (form.host ?? '').trim().length > 0)
  const number = (value: string, fallback: number) => (value === '' ? fallback : Number(value))

  return (
    <EntryDialog
      title={client ? t('downloadClients.editTitle', { name: client.name }) : t('downloadClients.new')}
      formTestId="download-client-form"
      onClose={onClose}
      onSubmit={submit}
      error={save.error}
      footerStart={<TestButton onClick={() => test.mutate()} pending={test.isPending} disabled={!canSubmit} label={t('downloadClients.test')} pendingLabel={t('downloadClients.testing')} testId="download-client-test" />}
      submitLabel={t('downloadClients.save')}
      submitDisabled={save.isPending || !canSubmit}
      submitTestId="download-client-save"
    >
      <div className="my-6 grid gap-4 sm:grid-cols-2">
        <div className="grid grid-cols-1 content-start gap-2">
          <Label htmlFor="dc-name">{t('downloadClients.name')}</Label>
          <Input id="dc-name" value={form.name} onChange={(e) => set('name', e.target.value)} placeholder="qBittorrent" autoFocus />
        </div>

        <div className="grid grid-cols-1 content-start gap-2">
          <Label htmlFor="dc-implementation">{t('downloadClients.implementation')}</Label>
          <Select value={form.implementation} onValueChange={(value) => set('implementation', value as DownloadClientImplementation)}>
            <SelectTrigger id="dc-implementation" className="w-full">
              <SelectValue />
            </SelectTrigger>
            <SelectContent>
              {implementations.map((i) => (
                <SelectItem key={i} value={i}>
                  {t(`downloadClients.implementations.${i}`)}
                </SelectItem>
              ))}
            </SelectContent>
          </Select>
          {!isQbt && <p className="text-xs text-muted-foreground">{t('downloadClients.mockHint')}</p>}
        </div>

        {isQbt && (
          <>
            <div className="grid grid-cols-1 content-start gap-2">
              <Label htmlFor="dc-host">{t('downloadClients.host')}</Label>
              <Input id="dc-host" value={form.host ?? ''} onChange={(e) => set('host', e.target.value)} placeholder="qbittorrent" />
              <p className="text-xs text-muted-foreground">{t('downloadClients.hostHint')}</p>
            </div>
            <div className="grid grid-cols-2 gap-4">
              <div className="grid grid-cols-1 content-start gap-2">
                <Label htmlFor="dc-port">{t('downloadClients.port')}</Label>
                <Input id="dc-port" type="number" min={1} max={65535} value={form.port} onChange={(e) => set('port', number(e.target.value, 8080))} />
              </div>
              <div className="grid grid-cols-1 content-start gap-2">
                <Label htmlFor="dc-urlbase">{t('downloadClients.urlBase')}</Label>
                <Input id="dc-urlbase" value={form.urlBase ?? ''} onChange={(e) => set('urlBase', e.target.value)} placeholder="/qbittorrent" />
              </div>
            </div>
            <div className="grid grid-cols-1 content-start gap-2">
              <Label htmlFor="dc-username">{t('downloadClients.username')}</Label>
              <Input id="dc-username" value={form.username ?? ''} onChange={(e) => set('username', e.target.value)} autoComplete="off" />
            </div>
            <div className="grid grid-cols-1 content-start gap-2">
              <Label htmlFor="dc-password">{t('downloadClients.password')}</Label>
              <Input
                id="dc-password"
                type="password"
                value={form.password ?? ''}
                onChange={(e) => set('password', e.target.value)}
                onFocus={() => form.password === KEY_MASK && set('password', '')}
                autoComplete="new-password"
              />
              <p className="text-xs text-muted-foreground">{addressMoved && !form.password ? t('downloadClients.passwordAddressChanged') : t('downloadClients.passwordHint')}</p>
            </div>
          </>
        )}

        <div className="grid grid-cols-1 content-start gap-2">
          <Label htmlFor="dc-category">{t('downloadClients.category')}</Label>
          <Input id="dc-category" value={form.category} onChange={(e) => set('category', e.target.value)} placeholder="bigarr-movies" />
          <p className="text-xs text-muted-foreground">{t('downloadClients.categoryHint')}</p>
        </div>

        <div className="grid grid-cols-1 content-start gap-2">
          <Label htmlFor="dc-series-category">{t('downloadClients.seriesCategory')}</Label>
          <Input id="dc-series-category" value={form.seriesCategory} onChange={(e) => set('seriesCategory', e.target.value)} placeholder="bigarr-tv" />
          <p className="text-xs text-muted-foreground">{t('downloadClients.seriesCategoryHint')}</p>
        </div>

        <div className="grid grid-cols-1 content-start gap-2">
          <Label htmlFor="dc-priority">{t('downloadClients.priority')}</Label>
          <Input id="dc-priority" type="number" min={1} max={50} value={form.priority} onChange={(e) => set('priority', number(e.target.value, 1))} />
          <p className="text-xs text-muted-foreground">{t('downloadClients.priorityHint')}</p>
        </div>

        <div className="flex flex-col gap-3 sm:col-span-2">
          <Toggle id="dc-enabled" label={t('downloadClients.enabledToggle')} checked={form.enabled} onChange={(v) => set('enabled', v)} />
          {isQbt && <Toggle id="dc-ssl" label={t('downloadClients.useSsl')} checked={form.useSsl} onChange={(v) => set('useSsl', v)} />}
          <Toggle id="dc-paused" label={t('downloadClients.addPaused')} checked={form.addPaused} onChange={(v) => set('addPaused', v)} />
        </div>
      </div>
    </EntryDialog>
  )
}
