import { useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { cn } from 'cn'
import { ChevronRightIcon } from 'lucide-react'
import { useTranslation } from 'react-i18next'
import { tasks, type ScheduledTask } from '@/api/client'
import { Dialog, DialogContent, DialogDescription, DialogHeader, DialogTitle } from '@/components/ui/dialog'
import { Skeleton } from '@/components/ui/skeleton'
import { formatDateTime } from '@/i18n'
import { LevelBadge, LogEntries } from './LogEntries'

/** A task's last runs, newest first and open, each with everything logged while it ran. */
export function TaskLogsDialog({ task, onClose }: { task: ScheduledTask; onClose: () => void }) {
  const { t } = useTranslation()
  const runs = useQuery({ queryKey: ['tasks', task.name, 'logs'], queryFn: () => tasks.logs(task.name), refetchInterval: task.running ? 3_000 : false })
  const [closed, setClosed] = useState<Set<string>>(new Set())
  const [opened, setOpened] = useState<Set<string>>(new Set())
  const isOpen = (runId: string, index: number) => (index === 0 ? !closed.has(runId) : opened.has(runId))
  const toggle = (runId: string, index: number) => {
    const [set, update] = index === 0 ? [closed, setClosed] : [opened, setOpened]
    const next = new Set(set)
    if (next.has(runId)) next.delete(runId)
    else next.add(runId)
    update(next)
  }

  return (
    <Dialog open onOpenChange={(next) => !next && onClose()}>
      <DialogContent className="flex max-h-[90dvh] flex-col sm:max-w-5xl" data-testid="task-logs">
        <DialogHeader className="pr-8 text-left">
          <DialogTitle className="text-base">{t('taskLogs.title', { name: task.displayName })}</DialogTitle>
          <DialogDescription className="text-xs">{t('taskLogs.hint')}</DialogDescription>
        </DialogHeader>
        <div className="flex min-h-32 flex-col gap-2 overflow-y-auto">
          {runs.isPending ? (
            <Skeleton className="h-16 w-full" />
          ) : runs.data && runs.data.length > 0 ? (
            runs.data.map((run, index) => (
              <section key={run.runId} data-testid="task-run">
                <button
                  type="button"
                  className="flex w-full items-center gap-2 rounded-md px-2 py-1.5 text-left text-sm hover:bg-muted"
                  onClick={() => toggle(run.runId, index)}
                  aria-expanded={isOpen(run.runId, index)}
                >
                  <ChevronRightIcon className={cn('size-4 shrink-0 transition-transform', isOpen(run.runId, index) && 'rotate-90')} />
                  <span className="font-medium">{formatDateTime(run.startedAt)}</span>
                  <LevelBadge level={run.highestLevel} />
                  <span className="text-muted-foreground">{t('taskLogs.entries', { count: run.entries.length })}</span>
                </button>
                {isOpen(run.runId, index) && <LogEntries entries={run.entries} showTask={false} />}
              </section>
            ))
          ) : (
            <p className="text-sm text-muted-foreground">{runs.isError ? t('common.unexpectedError') : t('taskLogs.empty')}</p>
          )}
        </div>
      </DialogContent>
    </Dialog>
  )
}
