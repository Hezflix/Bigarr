import { type ReactNode, useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { Link } from '@tanstack/react-router'
import { cn } from 'cn'
import { RefreshCwIcon } from 'lucide-react'
import { useTranslation } from 'react-i18next'
import { shadow, type ShadowStatus } from '@/api/client'
import { PageHeader, PageTitle } from '@/components/PageHeader'
import { Pager } from '@/components/Pager'
import { TableFrame } from '@/components/TableFrame'
import { Alert, AlertDescription, AlertTitle } from '@/components/ui/alert'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select'
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from '@/components/ui/table'
import { Tooltip, TooltipContent, TooltipTrigger } from '@/components/ui/tooltip'
import { compareAgreement } from '@/features/activity/compareModel'
import { formatDateTime } from '@/i18n'

/**
 * What the Radarr and the Sonarr Compare pages draw the same way: the page itself (filters, alerts, outcome tiles,
 * table per version, pager) through `ComparePageShell`, and the rows' open state. The rows and their cards differ (a
 * film, or a show and its episodes) and stay with each page.
 */

export const comparePageSize = 50
const periods = [1, 7, 30, 90, 0] as const
const windows = [6, 24, 72] as const

/** The page shown, and a wrapper for the filters' setters: a filter that changes goes back to the first page. */
export function useComparePage() {
  const [page, setPage] = useState(1)
  const resetPage =
    <T,>(set: (value: T) => void) =>
    (value: T) => {
      set(value)
      setPage(1)
    }
  return { page, setPage, resetPage }
}

/** How far back to compare, in days; 0 is everything. */
export function ComparePeriodSelect({ value, onChange, testId }: { value: number; onChange: (days: number) => void; testId?: string }) {
  const { t } = useTranslation()
  return (
    <Select value={String(value)} onValueChange={(v) => onChange(Number(v))}>
      <SelectTrigger size="sm" aria-label={t('compare.period')} data-testid={testId}>
        <SelectValue />
      </SelectTrigger>
      <SelectContent>
        {periods.map((days) => (
          <SelectItem key={days} value={String(days)}>
            {days === 0 ? t('compare.periodAll') : t('compare.periodDays', { count: days })}
          </SelectItem>
        ))}
      </SelectContent>
    </Select>
  )
}

/** One version by its name, or all of them (`all`). */
export function CompareVersionSelect({ value, onChange, versions, testId }: { value: string; onChange: (version: string) => void; versions: readonly string[] | undefined; testId?: string }) {
  const { t } = useTranslation()
  return (
    <Select value={value} onValueChange={onChange}>
      <SelectTrigger size="sm" aria-label={t('compare.version')} data-testid={testId}>
        <SelectValue />
      </SelectTrigger>
      <SelectContent>
        <SelectItem value="all">{t('compare.allVersions')}</SelectItem>
        {versions?.map((name) => (
          <SelectItem key={name} value={name}>
            {name}
          </SelectItem>
        ))}
      </SelectContent>
    </Select>
  )
}

/** How many hours apart a grab and a pick may be and still be the same decision. */
export function CompareWindowSelect({ value, onChange }: { value: number; onChange: (hours: number) => void }) {
  const { t } = useTranslation()
  return (
    <Select value={String(value)} onValueChange={(v) => onChange(Number(v))}>
      <SelectTrigger size="sm" aria-label={t('compare.window')}>
        <SelectValue />
      </SelectTrigger>
      <SelectContent>
        {windows.map((hours) => (
          <SelectItem key={hours} value={String(hours)}>
            {t('compare.windowHours', { hours })}
          </SelectItem>
        ))}
      </SelectContent>
    </Select>
  )
}

/**
 * One tile per outcome: its count and what it means. A click filters the rows on it, a second click shows them all
 * again. `agreement` is the sentence under the tiles; `className` sets how many tiles a wide screen puts on a row.
 */
export function CompareSummary<O extends string>({
  outcomes,
  counts,
  active,
  onPick,
  styles,
  label,
  hint,
  agreement,
  className,
  testIdPrefix,
}: {
  outcomes: readonly O[]
  counts: Record<O, number>
  active: O | 'all'
  onPick: (value: O | 'all') => void
  styles: Record<O, string>
  label: (outcome: O) => string
  hint: (outcome: O) => string
  agreement: string
  className: string
  testIdPrefix: string
}) {
  return (
    <div className="flex flex-col gap-2" data-testid={`${testIdPrefix}-summary`}>
      <dl className={cn('grid grid-cols-2 gap-3', className)}>
        {outcomes.map((o) => (
          <button
            key={o}
            type="button"
            onClick={() => onPick(active === o ? 'all' : o)}
            className={cn('rounded-lg border p-3 text-left transition-colors hover:bg-muted/50', active === o && 'ring-2 ring-ring')}
            aria-pressed={active === o}
          >
            <dt className="flex items-center gap-2 text-xs text-muted-foreground">
              <span className={cn('inline-block size-2 rounded-full border', styles[o])} />
              {label(o)}
            </dt>
            <dd className="text-2xl font-semibold tabular-nums">{counts[o]}</dd>
            <dd className="text-xs text-muted-foreground">{hint(o)}</dd>
          </button>
        ))}
      </dl>
      <p className="text-sm text-muted-foreground" data-testid={`${testIdPrefix}-agreement`}>
        {agreement}
      </p>
    </div>
  )
}

/** The outcome counts per version, one line each; the pages show it once there is more than one version. */
export function CompareByVersion<O extends string>({
  rows,
  outcomes,
  label,
  testId,
}: {
  rows: readonly { versionName: string; counts: Record<O, number> }[]
  outcomes: readonly O[]
  label: (outcome: O) => string
  testId: string
}) {
  const { t } = useTranslation()
  return (
    <TableFrame className="sm:max-w-2xl" testId={testId}>
      <Table>
        <TableHeader>
          <TableRow>
            <TableHead>{t('compare.version')}</TableHead>
            {outcomes.map((o) => (
              <TableHead key={o} className="text-right">
                {label(o)}
              </TableHead>
            ))}
          </TableRow>
        </TableHeader>
        <TableBody>
          {rows.map((v) => (
            <TableRow key={v.versionName}>
              <TableCell>
                <Badge variant="secondary">{v.versionName}</Badge>
              </TableCell>
              {outcomes.map((o) => (
                <TableCell key={o} className="text-right tabular-nums">
                  {v.counts[o]}
                </TableCell>
              ))}
            </TableRow>
          ))}
        </TableBody>
      </Table>
    </TableFrame>
  )
}

/** Which rows of a compare table are open, by row key; a click toggles one. */
export function useExpandedRows() {
  const [open, setOpen] = useState<Set<string>>(new Set())
  const toggle = (key: string) =>
    setOpen((current) => {
      const next = new Set(current)
      if (next.has(key)) next.delete(key)
      else next.add(key)
      return next
    })
  return { open, toggle }
}

/** What both compare endpoints answer: a page of rows, the outcome counts, and the range they cover. */
export type ComparePageData<O extends string, R> = {
  from: string | null
  windowHours: number
  shadowEnabled: boolean
  versions: string[]
  summary: Record<O, number> & { same: number; different: number; total: number }
  byVersion: { versionName: string; counts: Record<O, number> }[]
  rows: R[]
  total: number
}

export type CompareFetch<O extends string, R> = (query: { days: number; windowHours: number; page: number; pageSize: number; version?: string; outcome?: O }) => Promise<ComparePageData<O, R>>

/**
 * Activity → Compare, for films or series: the filters, the alerts when shadow mode is off or nothing is followed, the
 * outcome tiles, the counts per version, the range line, the rows and the pager. Each kind brings its texts, its
 * outcomes, its table, and the few places where its page is drawn differently (see the props).
 */
export function ComparePageShell<O extends string, R>({
  title,
  intro,
  queryKey,
  fetch,
  outcomes,
  appOnly,
  styles,
  outcomeLabel,
  outcomeHint,
  agreement,
  summaryClassName,
  testIdPrefix,
  shadowOffTitle,
  noApp,
  empty,
  controlsInHeader,
  windowHint,
  outcomeTabs,
  skeleton,
  table,
}: {
  title: string
  intro: string
  /** The first part of the compare query key. */
  queryKey: string
  fetch: CompareFetch<O, R>
  outcomes: readonly O[]
  /** What the followed application grabbed alone: the agreement counts it among its grabs. */
  appOnly: O
  styles: Record<O, string>
  outcomeLabel: (outcome: O) => string
  outcomeHint: (outcome: O) => string
  agreement: (figures: { percent: number | null; same: number; grabs: number }) => string
  summaryClassName: string
  testIdPrefix: string
  shadowOffTitle: string
  /** The alert when no Radarr or Sonarr is followed. */
  noApp: { has: (status: ShadowStatus) => boolean; title: string; hint: string; to: '/settings/followed-radarrs' | '/settings/followed-sonarrs'; link: string }
  /** The text when the period holds no row at all. */
  empty: string
  /** The filters on the title's line (films) or on a line of their own (series). */
  controlsInHeader: boolean
  /** A tooltip on the window select, when given. */
  windowHint?: string
  /** A tab per outcome next to the range line (films). */
  outcomeTabs: boolean
  skeleton: ReactNode
  table: (rows: R[]) => ReactNode
}) {
  const { t } = useTranslation()
  const [days, setDays] = useState<number>(30)
  const [windowHours, setWindowHours] = useState<number>(24)
  const [version, setVersion] = useState<string>('all')
  const [outcome, setOutcome] = useState<O | 'all'>('all')
  const { page, setPage, resetPage } = useComparePage()

  const query = useQuery({
    queryKey: [queryKey, days, windowHours, version, outcome, page],
    queryFn: () => fetch({ days, windowHours, page, pageSize: comparePageSize, version: version === 'all' ? undefined : version, outcome: outcome === 'all' ? undefined : outcome }),
    refetchInterval: 60_000,
  })
  const status = useQuery({ queryKey: ['shadow'], queryFn: shadow.status, staleTime: 60_000 })

  const data = query.data
  const pages = data ? Math.max(1, Math.ceil(data.total / comparePageSize)) : 1
  // The agreement is over the followed application's grabs: how many Bigarr would have made too.
  const { grabs, percent } = compareAgreement(data?.summary ?? { same: 0, different: 0 }, data?.summary[appOnly] ?? 0)

  const windowSelect = <CompareWindowSelect value={windowHours} onChange={resetPage(setWindowHours)} />
  const controls = (
    <div className={cn(controlsInHeader && 'ml-auto', 'flex flex-wrap items-center gap-2')}>
      <ComparePeriodSelect value={days} onChange={resetPage(setDays)} testId={`${testIdPrefix}-period`} />
      <CompareVersionSelect value={version} onChange={resetPage(setVersion)} versions={data?.versions} testId={`${testIdPrefix}-version`} />
      {windowHint ? (
        <Tooltip>
          <TooltipTrigger asChild>
            <span>{windowSelect}</span>
          </TooltipTrigger>
          <TooltipContent className="max-w-xs">{windowHint}</TooltipContent>
        </Tooltip>
      ) : (
        windowSelect
      )}
      <Button type="button" variant="outline" size="sm" onClick={() => void query.refetch()} disabled={query.isFetching} aria-label={t('compare.refresh')}>
        <RefreshCwIcon className={query.isFetching ? 'animate-spin' : undefined} />
      </Button>
    </div>
  )
  const range = data && (
    <span className="text-xs text-muted-foreground">
      {data.from ? t('compare.since', { date: formatDateTime(data.from) }) : t('compare.periodAll')} · {t('compare.windowHours', { hours: data.windowHours })}
    </span>
  )

  return (
    <>
      {controlsInHeader ? (
        <PageHeader title={title}>{controls}</PageHeader>
      ) : (
        <>
          <PageTitle>{title}</PageTitle>
          {controls}
        </>
      )}
      <p className="max-w-3xl text-sm text-muted-foreground">{intro}</p>

      {data && !data.shadowEnabled && (
        <Alert className="max-w-3xl">
          <AlertTitle>{shadowOffTitle}</AlertTitle>
          <AlertDescription>{t('compare.shadowOffHint')}</AlertDescription>
        </Alert>
      )}
      {status.data && !noApp.has(status.data) && (
        <Alert className="max-w-3xl">
          <AlertTitle>{noApp.title}</AlertTitle>
          <AlertDescription>
            <span>
              {noApp.hint}{' '}
              <Link to={noApp.to} className="underline underline-offset-4">
                {noApp.link}
              </Link>
            </span>
          </AlertDescription>
        </Alert>
      )}

      {query.isPending && skeleton}

      {data && (
        <>
          <CompareSummary<O>
            outcomes={outcomes}
            counts={data.summary}
            active={outcome}
            onPick={resetPage(setOutcome)}
            styles={styles}
            label={outcomeLabel}
            hint={outcomeHint}
            agreement={agreement({ percent, same: data.summary.same, grabs })}
            className={summaryClassName}
            testIdPrefix={testIdPrefix}
          />

          {data.byVersion.length > 1 && <CompareByVersion<O> rows={data.byVersion} outcomes={outcomes} label={outcomeLabel} testId={`${testIdPrefix}-by-version`} />}

          {outcomeTabs ? (
            <div className="flex flex-wrap items-center gap-2">
              <div className="flex flex-wrap rounded-md border p-0.5" role="tablist" aria-label={t('compare.outcome')}>
                {(['all', ...outcomes] as const).map((value) => (
                  <Button
                    key={value}
                    type="button"
                    role="tab"
                    aria-selected={outcome === value}
                    variant={outcome === value ? 'secondary' : 'ghost'}
                    size="sm"
                    onClick={() => resetPage(setOutcome)(value)}
                    data-testid={`${testIdPrefix}-filter-${value}`}
                  >
                    {value === 'all' ? t('compare.all') : outcomeLabel(value)}
                    <span className="text-xs text-muted-foreground tabular-nums">{value === 'all' ? data.summary.total : data.summary[value]}</span>
                  </Button>
                ))}
              </div>
              {range}
            </div>
          ) : (
            range
          )}

          {data.rows.length === 0 ? <p className="text-sm text-muted-foreground">{data.summary.total === 0 ? empty : t('compare.emptyFiltered')}</p> : table(data.rows)}

          <Pager className="justify-start" page={page} pages={pages} onPage={setPage} />
        </>
      )}
    </>
  )
}
