import { useDeferredValue, useState } from 'react'
import { useInfiniteQuery, useQuery } from '@tanstack/react-query'
import { DownloadIcon, PauseIcon, PlayIcon } from 'lucide-react'
import { useTranslation } from 'react-i18next'
import { logs, tasks, type LogLevel } from '@/api/client'
import { PageHeader } from '@/components/PageHeader'
import { Alert, AlertDescription } from '@/components/ui/alert'
import { Button } from '@/components/ui/button'
import { Input } from '@/components/ui/input'
import { Label } from '@/components/ui/label'
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select'
import { Skeleton } from '@/components/ui/skeleton'
import { formatBytes, formatDate } from '@/i18n'
import { LogEntries, logLevels } from './LogEntries'

const PageSize = 200

/** The app log: what the server wrote, newest first, live until paused; older pages on demand, a day's file to download. */
export function LogsPage() {
  const { t } = useTranslation()
  const [level, setLevel] = useState<LogLevel>('information')
  const [task, setTask] = useState('all')
  const [search, setSearch] = useState('')
  const [live, setLive] = useState(true)
  const deferredSearch = useDeferredValue(search.trim())

  const taskList = useQuery({ queryKey: ['tasks'], queryFn: tasks.list, staleTime: 60_000 })
  const files = useQuery({ queryKey: ['logs', 'files'], queryFn: logs.files, refetchInterval: live ? 60_000 : false })
  const list = useInfiniteQuery({
    queryKey: ['logs', level, task, deferredSearch],
    queryFn: ({ pageParam }) => logs.list({ level, search: deferredSearch, task: task === 'all' ? undefined : task, before: pageParam, limit: PageSize }),
    initialPageParam: undefined as string | undefined,
    getNextPageParam: (last) => (last.more && last.entries.length > 0 ? last.entries[last.entries.length - 1].time : undefined),
    refetchInterval: live ? 5_000 : false,
  })
  const entries = (list.data?.pages ?? []).flatMap((p) => p.entries)

  return (
    <>
      <PageHeader title={t('logs.title')}>
        <Button variant="outline" size="sm" className="ml-auto" onClick={() => setLive(!live)} data-testid="logs-live">
          {live ? <PauseIcon /> : <PlayIcon />}
          {live ? t('logs.pause') : t('logs.resume')}
        </Button>
      </PageHeader>
      <p className="max-w-3xl text-sm text-muted-foreground">{t('logs.hint')}</p>

      <div className="flex flex-wrap items-end gap-3">
        <div className="grid gap-1.5">
          <Label htmlFor="logs-level">{t('logs.level')}</Label>
          <Select value={level} onValueChange={(v) => setLevel(v as LogLevel)}>
            <SelectTrigger id="logs-level" className="min-w-40" data-testid="logs-level">
              <SelectValue />
            </SelectTrigger>
            <SelectContent>
              {logLevels.map((l) => (
                <SelectItem key={l} value={l}>
                  {t('logs.atLeast', { level: t(`logs.levels.${l}`) })}
                </SelectItem>
              ))}
            </SelectContent>
          </Select>
        </div>
        <div className="grid gap-1.5">
          <Label htmlFor="logs-task">{t('logs.task')}</Label>
          <Select value={task} onValueChange={setTask}>
            <SelectTrigger id="logs-task" className="min-w-48" data-testid="logs-task">
              <SelectValue />
            </SelectTrigger>
            <SelectContent>
              <SelectItem value="all">{t('logs.anyTask')}</SelectItem>
              {taskList.data?.map((x) => (
                <SelectItem key={x.name} value={x.name}>
                  {x.displayName}
                </SelectItem>
              ))}
            </SelectContent>
          </Select>
        </div>
        <div className="grid min-w-56 flex-1 gap-1.5">
          <Label htmlFor="logs-search">{t('logs.search')}</Label>
          <Input id="logs-search" value={search} onChange={(e) => setSearch(e.target.value)} placeholder={t('logs.searchPlaceholder')} data-testid="logs-search" />
        </div>
      </div>

      {list.isPending && (
        <div className="flex flex-col gap-2">
          <Skeleton className="h-6 w-full" />
          <Skeleton className="h-6 w-full" />
          <Skeleton className="h-6 w-full" />
        </div>
      )}
      {list.error && (
        <Alert variant="destructive">
          <AlertDescription>{t('common.unexpectedError')}</AlertDescription>
        </Alert>
      )}
      {list.data && entries.length === 0 && <p className="text-sm text-muted-foreground">{t('logs.empty')}</p>}
      {entries.length > 0 && <LogEntries entries={entries} testId="logs-entries" />}
      {list.hasNextPage && (
        <Button variant="outline" className="self-center" disabled={list.isFetchingNextPage} onClick={() => void list.fetchNextPage()}>
          {t('logs.older')}
        </Button>
      )}

      <section className="flex flex-col gap-2" data-testid="log-files">
        <h2 className="text-xl font-semibold tracking-tight">{t('logs.files')}</h2>
        <p className="max-w-3xl text-sm text-muted-foreground">{t('logs.filesHint')}</p>
        <ul className="flex flex-wrap gap-2">
          {files.data?.map((file) => (
            <li key={file.name}>
              <Button variant="outline" size="sm" asChild>
                <a href={logs.downloadUrl(file.name)} download>
                  <DownloadIcon />
                  {formatDate(file.date)}
                  {file.name.endsWith('.1.log') && <span className="text-muted-foreground">{t('logs.earlierPart')}</span>}
                  <span className="text-muted-foreground">{formatBytes(file.size)}</span>
                </a>
              </Button>
            </li>
          ))}
        </ul>
      </section>
    </>
  )
}
