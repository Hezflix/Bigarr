import { useState } from 'react'
import { cn } from 'cn'
import { ChevronRightIcon } from 'lucide-react'
import { useTranslation } from 'react-i18next'
import type { LogEntry, LogLevel } from '@/api/client'
import { Badge } from '@/components/ui/badge'

export const logLevels: LogLevel[] = ['trace', 'debug', 'information', 'warning', 'error', 'critical']

export const levelStyles: Record<LogLevel, string> = {
  trace: 'border-border bg-muted text-muted-foreground',
  debug: 'border-border bg-muted text-muted-foreground',
  information: 'border-blue-600/30 bg-blue-500/10 text-blue-700 dark:border-blue-400/30 dark:text-blue-300',
  warning: 'border-amber-600/30 bg-amber-500/15 text-amber-700 dark:border-amber-400/30 dark:text-amber-300',
  error: 'border-red-600/30 bg-red-500/10 text-red-700 dark:border-red-400/30 dark:text-red-300',
  critical: 'border-red-700/40 bg-red-600/20 text-red-800 dark:border-red-400/40 dark:text-red-200',
}

// Day first and a 24-hour clock, like the rest of the app (i18n/index.ts), down to the millisecond.
const timeFormat = new Intl.DateTimeFormat('en-GB', { hour: '2-digit', minute: '2-digit', second: '2-digit', fractionalSecondDigits: 3, hourCycle: 'h23' })
const dayFormat = new Intl.DateTimeFormat('en-GB', { day: '2-digit', month: '2-digit' })

/** 21:05:03.412 today, 08/12 21:05:03.412 before: a log line needs the seconds, and the day when it is not today's. */
export function formatLogTime(iso: string): string {
  const date = new Date(iso)
  const time = timeFormat.format(date)
  return new Date().toDateString() === date.toDateString() ? time : `${dayFormat.format(date)} ${time}`
}

export function LevelBadge({ level }: { level: LogLevel }) {
  const { t } = useTranslation()
  return (
    <Badge variant="outline" className={cn('font-mono text-[0.7rem] uppercase', levelStyles[level])}>
      {t(`logs.levels.${level}`)}
    </Badge>
  )
}

/** "Bigarr.Api.Features.Search.RssSyncJob" reads as "RssSyncJob"; the full name stays in the tooltip. */
const shortCategory = (category: string) => category.slice(category.lastIndexOf('.') + 1)

/** The entries as a dense list, one line each; an entry with an exception opens on click to show it. */
export function LogEntries({ entries, showTask = true, testId }: { entries: LogEntry[]; showTask?: boolean; testId?: string }) {
  return (
    <ol className="divide-y rounded-md border font-mono text-xs" data-testid={testId}>
      {/* The time has the tick: two lines share it only when one logger wrote the same message twice in a tick. */}
      {entries.map((entry) => (
        <LogLine key={`${entry.time}|${entry.category}|${entry.message}`} entry={entry} showTask={showTask} />
      ))}
    </ol>
  )
}

function LogLine({ entry, showTask }: { entry: LogEntry; showTask: boolean }) {
  const [open, setOpen] = useState(false)
  const expandable = entry.exception !== null
  return (
    <li className={cn('px-3 py-1.5', (entry.level === 'error' || entry.level === 'critical') && 'bg-red-500/5')} data-testid="log-entry">
      <div className="flex flex-wrap items-baseline gap-x-3 gap-y-1">
        <span className="whitespace-nowrap text-muted-foreground">{formatLogTime(entry.time)}</span>
        <LevelBadge level={entry.level} />
        <span className="text-muted-foreground" title={entry.category}>
          {shortCategory(entry.category)}
        </span>
        {showTask && entry.task && <span className="rounded bg-muted px-1.5 text-muted-foreground">{entry.task}</span>}
        <span className="min-w-0 basis-full whitespace-pre-wrap break-words font-sans text-sm sm:basis-auto sm:flex-1">
          {expandable ? (
            <button type="button" className="inline-flex items-start gap-1 text-left hover:underline" onClick={() => setOpen(!open)} aria-expanded={open}>
              <ChevronRightIcon className={cn('mt-0.5 size-3.5 shrink-0 transition-transform', open && 'rotate-90')} />
              {entry.message}
            </button>
          ) : (
            entry.message
          )}
        </span>
      </div>
      {open && entry.exception && <pre className="mt-2 max-h-96 overflow-auto rounded bg-muted p-2 whitespace-pre text-[0.7rem]">{entry.exception}</pre>}
    </li>
  )
}
