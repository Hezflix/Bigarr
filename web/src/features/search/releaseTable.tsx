import { useEffect, useState, type FormEvent, type ReactNode } from 'react'
import { type QueryFunctionContext, useQuery, useQueryClient } from '@tanstack/react-query'
import { cn } from 'cn'
import type { TFunction } from 'i18next'
import { CheckIcon, ChevronDownIcon, ClockIcon, DownloadIcon, ExternalLinkIcon, XIcon } from 'lucide-react'
import { useTranslation } from 'react-i18next'
import { toast } from 'sonner'
import type { GrabRequest, GrabResult, Release, VersionDecision } from '@/api/client'
import { SortableHead } from '@/components/SortableHead'
import { Alert, AlertDescription } from '@/components/ui/alert'
import {
  AlertDialog,
  AlertDialogAction,
  AlertDialogCancel,
  AlertDialogContent,
  AlertDialogDescription,
  AlertDialogFooter,
  AlertDialogHeader,
  AlertDialogTitle,
} from '@/components/ui/alert-dialog'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import { DropdownMenu, DropdownMenuContent, DropdownMenuItem, DropdownMenuLabel, DropdownMenuTrigger } from '@/components/ui/dropdown-menu'
import { Input } from '@/components/ui/input'
import { Skeleton } from '@/components/ui/skeleton'
import { TableCell, TableHead, TableHeader, TableRow } from '@/components/ui/table'
import { Tooltip, TooltipContent, TooltipTrigger } from '@/components/ui/tooltip'
import { IndexerPicker, useIndexerPick } from '@/features/search/IndexerPicker'
import { ReasonText } from '@/features/search/ReasonsDisplay'
import { pickKey } from '@/features/search/searchIndexers'
import { formatAge, formatBytes } from '@/i18n'

/** What the film and series searches render the same way: the parts of a release that do not depend on what it is a release of. */

export const approvedStyle = 'border-emerald-600/30 bg-emerald-500/15 text-emerald-700 dark:border-emerald-400/30 dark:text-emerald-300'
export const temporaryStyle = 'border-amber-600/30 bg-amber-500/15 text-amber-700 dark:border-amber-400/30 dark:text-amber-300'

/** The fields both kinds of release share. */
type ReleaseCommon = Pick<
  Release,
  | 'guid'
  | 'title'
  | 'indexerId'
  | 'indexer'
  | 'protocol'
  | 'size'
  | 'seeders'
  | 'leechers'
  | 'publishDate'
  | 'downloadUrl'
  | 'magnetUrl'
  | 'infoUrl'
  | 'infoHash'
  | 'flags'
  | 'quality'
  | 'resolution'
  | 'revisionVersion'
  | 'languages'
  | 'customFormats'
>

/** "fit" is the server's ranking (best first, fixed direction, like Radarr's release weight); the others toggle. */
type Sort<K extends string> = { key: K | 'fit'; direction: 'asc' | 'desc' }

const collator = new Intl.Collator(undefined, { sensitivity: 'base', numeric: true })

type CommonSortKey = 'age' | 'title' | 'indexer' | 'size' | 'peers'

/** Ascending comparators; ties keep the server's ranking (the sort is stable). */
export const commonComparators: Record<CommonSortKey, (a: ReleaseCommon, b: ReleaseCommon) => number> = {
  age: (a, b) => Date.parse(b.publishDate) - Date.parse(a.publishDate),
  title: (a, b) => collator.compare(a.title, b.title),
  indexer: (a, b) => collator.compare(a.indexer, b.indexer),
  size: (a, b) => a.size - b.size,
  peers: (a, b) => (a.seeders ?? -1) - (b.seeders ?? -1),
}

export function sortReleases<R, K extends string>(releases: R[], sort: Sort<K>, comparators: Record<K, (a: R, b: R) => number>): R[] {
  if (sort.key === 'fit') return releases
  const compare = comparators[sort.key]
  const sign = sort.direction === 'asc' ? 1 : -1
  return [...releases].sort((a, b) => sign * compare(a, b))
}

/** The server's ranking first; a click on a column sorts by it, a second click reverses it. */
export function useReleaseSort<K extends string>() {
  const [sort, setSort] = useState<Sort<K>>({ key: 'fit', direction: 'asc' })
  const onSort = (key: K | 'fit') =>
    setSort((current) => (key === 'fit' ? { key, direction: 'asc' } : current.key === key ? { key, direction: current.direction === 'asc' ? 'desc' : 'asc' } : { key, direction: 'asc' }))
  return [sort, onSort] as const
}

/** ✓ accepted, clock when only temporary reasons stand in the way, ✗ otherwise. */
function VerdictIcon({ decision }: { decision: VersionDecision | undefined }) {
  if (!decision) return <span className="size-3.5" />
  if (decision.approved) return <CheckIcon className="size-3.5 text-emerald-600 dark:text-emerald-400" aria-hidden="true" />
  if (decision.rejections.every((r) => r.temporary)) return <ClockIcon className="size-3.5 text-amber-600 dark:text-amber-400" aria-hidden="true" />
  return <XIcon className="size-3.5 text-red-600 dark:text-red-400" aria-hidden="true" />
}

export function SearchSkeleton() {
  return (
    <div className="flex flex-col gap-2">
      <Skeleton className="h-8 w-full" />
      <Skeleton className="h-8 w-full" />
      <Skeleton className="h-8 w-2/3" />
    </div>
  )
}

export function IndexerErrors({ errors }: { errors: { indexerId: number; indexer: string; message: string }[] }) {
  if (errors.length === 0) return null
  return (
    <Alert>
      <AlertDescription>
        <ul className="flex flex-col gap-1">
          {errors.map((e) => (
            <li key={e.indexerId}>
              <span className="font-medium">{e.indexer}</span>: {e.message}
            </li>
          ))}
        </ul>
      </AlertDescription>
    </Alert>
  )
}

export const isGrabbable = (release: ReleaseCommon) => release.protocol === 'torrent' && (!!release.downloadUrl || !!release.magnetUrl || !!release.infoHash)

/** The release as the search returned it (the search keeps no state), for the version picked. */
export function grabRequest(release: ReleaseCommon, versionId: number): GrabRequest {
  return {
    versionId,
    indexerId: release.indexerId,
    guid: release.guid,
    title: release.title,
    downloadUrl: release.downloadUrl,
    magnetUrl: release.magnetUrl,
    infoHash: release.infoHash,
    size: release.size,
    seeders: release.seeders,
    flags: release.flags,
    protocol: release.protocol,
    indexer: release.indexer,
    publishDate: release.publishDate,
    infoUrl: release.infoUrl,
  }
}

/** Title (linked to the indexer's page when there is one), then quality, flags, custom formats and the caller's details. */
export function ReleaseTitleCell({
  release,
  good,
  details,
  className,
  badges = true,
  extra,
}: {
  release: ReleaseCommon
  good: boolean
  details: string[]
  className: string
  /** False when quality and custom formats have their own columns. */
  badges?: boolean
  /** Shown first in the badge line (what was done with the release). */
  extra?: ReactNode
}) {
  const { t } = useTranslation()
  const flags = release.flags === 'none' ? [] : release.flags.split(', ')
  return (
    <TableCell className={cn('align-top whitespace-normal', className)}>
      <span className={cn('flex items-start gap-1 break-all', good && 'font-medium text-foreground')}>
        {release.infoUrl ? (
          <a href={release.infoUrl} target="_blank" rel="noreferrer" className="inline-flex items-center gap-1 underline-offset-4 hover:underline">
            {release.title}
            <ExternalLinkIcon className="size-3 shrink-0" />
          </a>
        ) : (
          release.title
        )}
      </span>
      <span className="mt-1 flex flex-wrap items-center gap-1">
        {extra}
        {badges && <Badge variant="secondary">{release.quality}</Badge>}
        {flags.map((flag) => (
          <Badge key={flag} variant="outline">
            {t(`search.flags.${flag}`, { defaultValue: flag })}
          </Badge>
        ))}
        {badges && release.customFormats.map((format) => <FormatBadge key={format} format={format} />)}
        {details.length > 0 && <span className="text-xs text-muted-foreground">{details.join(' · ')}</span>}
      </span>
    </TableCell>
  )
}

export function IndexerSizePeersCells({ release }: { release: ReleaseCommon }) {
  return (
    <>
      <TableCell className="align-top whitespace-nowrap">{release.indexer}</TableCell>
      <TableCell className="align-top whitespace-nowrap">{formatBytes(release.size)}</TableCell>
      <TableCell className="align-top whitespace-nowrap">
        {release.seeders ?? '—'} <span className="text-muted-foreground">/ {release.leechers ?? '—'}</span>
      </TableCell>
    </>
  )
}

/** The grab button for the suggested version, and beside it the menu to send the release elsewhere (its items are the caller's). */
export function GrabSplitButton({
  accepted,
  tip,
  targetName,
  grabbing,
  disabled,
  menuDisabled,
  onGrab,
  testId,
  menuTestId,
  menuClassName,
  children,
}: {
  accepted: boolean
  tip: string
  targetName: string | undefined
  grabbing: boolean
  disabled: boolean
  menuDisabled: boolean
  onGrab: () => void
  testId: string
  menuTestId?: string
  menuClassName: string
  children: ReactNode
}) {
  const { t } = useTranslation()
  return (
    <div className="flex justify-end">
      <Tooltip>
        <TooltipTrigger asChild>
          <span>
            <Button type="button" variant={accepted ? 'default' : 'outline'} size="sm" className="max-w-40 rounded-r-none" onClick={onGrab} disabled={disabled} aria-label={tip} data-testid={testId}>
              <DownloadIcon className={grabbing ? 'animate-pulse' : undefined} />
              <span className="truncate">{targetName}</span>
            </Button>
          </span>
        </TooltipTrigger>
        <TooltipContent>{tip}</TooltipContent>
      </Tooltip>
      <DropdownMenu>
        <DropdownMenuTrigger asChild>
          <Button
            type="button"
            variant={accepted ? 'default' : 'outline'}
            size="sm"
            className="rounded-l-none border-l-0 px-1.5"
            disabled={menuDisabled}
            aria-label={t('search.grabTo')}
            data-testid={menuTestId}
          >
            <ChevronDownIcon />
          </Button>
        </DropdownMenuTrigger>
        <DropdownMenuContent align="end" className={menuClassName}>
          <DropdownMenuLabel>{t('search.grabTo')}</DropdownMenuLabel>
          {children}
        </DropdownMenuContent>
      </DropdownMenu>
    </div>
  )
}

function FormatBadge({ format }: { format: string }) {
  return (
    <Badge variant="outline" className="border-violet-600/30 bg-violet-500/10 text-violet-700 dark:border-violet-400/30 dark:text-violet-300">
      {format}
    </Badge>
  )
}

/** Quality, languages, then the custom formats with the score the target version's profile gives them. */
export function QualityLanguagesFormatsCells({ release, score, scoreVersion }: { release: ReleaseCommon; score: number | undefined; scoreVersion: string | undefined }) {
  const { t } = useTranslation()
  return (
    <>
      <TableCell className="align-top whitespace-nowrap" data-testid="release-quality">
        <Badge variant="secondary">{release.quality}</Badge>
      </TableCell>
      <TableCell className="align-top text-xs" data-testid="release-languages">
        {release.languages.length > 0 ? release.languages.join(', ') : <span className="text-muted-foreground">—</span>}
      </TableCell>
      <TableCell className="min-w-[8rem] align-top whitespace-normal" data-testid="release-formats">
        <span className="flex flex-wrap items-center gap-1">
          {release.customFormats.length === 0 && !score && <span className="text-muted-foreground">—</span>}
          {score !== undefined && (release.customFormats.length > 0 || score !== 0) && (
            <span className="text-xs font-medium tabular-nums" title={scoreVersion ? t('search.scoreFor', { version: scoreVersion }) : undefined}>
              {score > 0 ? `+${score}` : score}
            </span>
          )}
          {release.customFormats.map((format) => (
            <FormatBadge key={format} format={format} />
          ))}
        </span>
      </TableCell>
    </>
  )
}

/** A rejected release grabbed on purpose: the reasons, asked once before it goes. */
export type PendingGrab = { title: string; version: string; reasons: string[]; go: () => void }

/** Why the search would not pick a release, as the confirmations list them. */
export function GrabReasons({ reasons }: { reasons: string[] }) {
  const { t } = useTranslation()
  return (
    <div className="flex flex-col gap-2 text-sm" data-testid="grab-reasons">
      <p>{t('search.confirmReasons')}</p>
      <ul className="flex flex-col gap-0.5">
        {reasons.map((reason) => (
          <li key={reason}>
            <ReasonText reason={reason} />
          </li>
        ))}
      </ul>
    </div>
  )
}

export function GrabConfirmDialog({ pending, onClose }: { pending: PendingGrab | null; onClose: () => void }) {
  const { t } = useTranslation()
  return (
    <AlertDialog open={pending !== null} onOpenChange={(open) => !open && onClose()}>
      {pending && (
        <AlertDialogContent data-testid="grab-confirm">
          <AlertDialogHeader>
            <AlertDialogTitle>{t('search.confirmTitle', { version: pending.version })}</AlertDialogTitle>
            <AlertDialogDescription className="break-all">{pending.title}</AlertDialogDescription>
          </AlertDialogHeader>
          <GrabReasons reasons={pending.reasons} />
          <AlertDialogFooter>
            <AlertDialogCancel>{t('common.cancel')}</AlertDialogCancel>
            <AlertDialogAction
              onClick={() => {
                pending.go()
                onClose()
              }}
              data-testid="grab-confirm-go"
            >
              {t('search.confirmGrab')}
            </AlertDialogAction>
          </AlertDialogFooter>
        </AlertDialogContent>
      )}
    </AlertDialog>
  )
}

/** A search as run: its text ('' is the item's own search) and the indexers picked (undefined: every one). */
export type SubmittedSearch = { text: string; ids: number[] | undefined }

/**
 * The search box's state and the search it runs: the text typed, the indexers picked, the search last submitted and
 * its query, keyed `[...keyPrefix, text, indexers]`. `initial` is the search shown on mount (null: nothing searched
 * yet); `startOnReady` searches with no text once the indexer list says which ones this tab left out.
 */
export function useSearchRun<T>({
  keyPrefix,
  fetch,
  initial,
  startOnReady = false,
}: {
  keyPrefix: readonly unknown[]
  /** Reading the context's `signal` makes the search stop when its page is left. */
  fetch: (submitted: SubmittedSearch | null, context: QueryFunctionContext) => Promise<T>
  initial?: () => SubmittedSearch | null
  startOnReady?: boolean
}) {
  const queryClient = useQueryClient()
  const indexerPick = useIndexerPick()
  // null: nothing searched yet. Text '' is the item's own search, anything else the user's text.
  const [submitted, setSubmitted] = useState<SubmittedSearch | null>(initial ?? null)
  useEffect(() => {
    if (startOnReady && indexerPick.ready && submitted === null) setSubmitted({ text: '', ids: indexerPick.ids })
  }, [startOnReady, indexerPick.ready, indexerPick.ids, submitted])
  const [text, setText] = useState(submitted?.text ?? '')
  const query = useQuery({
    queryKey: [...keyPrefix, submitted?.text ?? '', pickKey(submitted?.ids)],
    queryFn: (context) => fetch(submitted, context),
    enabled: submitted !== null,
    staleTime: Number.POSITIVE_INFINITY,
    retry: false,
  })

  // Every click searches again: grabs and imports since the last results change the verdicts. The indexers picked
  // apply from the next click on.
  const isSubmitted = (nextText: string) => submitted !== null && submitted.text === nextText && pickKey(submitted.ids) === pickKey(indexerPick.ids)
  const run = (nextText: string) => {
    if (isSubmitted(nextText)) {
      void query.refetch()
      return
    }
    queryClient.removeQueries({ queryKey: [...keyPrefix, nextText, pickKey(indexerPick.ids)], exact: true })
    setSubmitted({ text: nextText, ids: indexerPick.ids })
  }
  // A new pick of indexers, once it has settled, searches again with the text last searched: no click needed.
  // biome-ignore lint/correctness/useExhaustiveDependencies: only a settled pick runs it
  useEffect(() => {
    if (indexerPick.settledKey === null || submitted === null || indexerPick.none || indexerPick.settledKey === pickKey(submitted.ids)) return
    run(submitted.text)
  }, [indexerPick.settledKey])
  const submit = (e: FormEvent) => {
    e.preventDefault()
    run(text.trim())
  }
  return { indexerPick, submitted, text, setText, query, isSubmitted, run, submit }
}

/** The search box: the text, the indexers, the button, then the caller's own controls. Test ids are `<testIdPrefix>-query`, `-indexers`, `-run`. */
export function SearchForm({
  run,
  testIdPrefix,
  placeholder,
  className,
  disabled = false,
  icon,
  label,
  children,
}: {
  run: Pick<ReturnType<typeof useSearchRun>, 'indexerPick' | 'text' | 'setText' | 'query' | 'submit'>
  testIdPrefix: string
  placeholder: string
  className?: string
  /** Besides a search running and no indexer picked. */
  disabled?: boolean
  icon: ReactNode
  label: string
  children?: ReactNode
}) {
  const { t } = useTranslation()
  const { indexerPick, text, setText, query, submit } = run
  return (
    <search className={className}>
      <form onSubmit={submit} className="flex flex-wrap items-center gap-2">
        <Input
          value={text}
          onChange={(e) => setText(e.target.value)}
          placeholder={placeholder}
          aria-label={t('search.queryLabel')}
          maxLength={200}
          className="w-72"
          data-testid={`${testIdPrefix}-query`}
        />
        <IndexerPicker pick={indexerPick} testId={`${testIdPrefix}-indexers`} />
        <Button
          type="submit"
          disabled={query.isFetching || disabled || indexerPick.none || !indexerPick.ready}
          title={indexerPick.none ? t('searchIndexers.noneHint') : undefined}
          data-testid={`${testIdPrefix}-run`}
        >
          {icon}
          {label}
        </Button>
        {children}
      </form>
    </search>
  )
}

/** How many releases came back from how many indexers, and how many each version accepts among those `matches` keeps. */
export function SearchSummary<R extends { versions: VersionDecision[] }>({
  releases,
  indexersQueried,
  versions,
  matches,
}: {
  releases: R[]
  indexersQueried: number
  versions: { id: number; name: string }[]
  matches: (release: R) => boolean
}) {
  const { t } = useTranslation()
  const acceptable = versions.map((v) => ({
    version: v,
    count: releases.filter((r) => matches(r) && r.versions.some((d) => d.versionId === v.id && d.approved)).length,
  }))
  return (
    <p className="text-xs text-muted-foreground">
      {t('search.summary', { releases: releases.length, indexers: indexersQueried })}{' '}
      {acceptable.map(({ version, count }) => t('search.acceptableFor', { count, version: version.name })).join(' · ')}
    </p>
  )
}

/**
 * The results' header: age, title, indexer, size, peers, fit and grab, sortable but the last. `afterTitle` and
 * `beforeFit` hold the caller's own columns. Sort test ids are `<testIdPrefix>-<column>`.
 */
export function ReleaseTableHeader<K extends string>({
  testIdPrefix,
  sort,
  onSort,
  afterTitle,
  beforeFit,
}: {
  testIdPrefix: string
  sort: Sort<K | CommonSortKey>
  onSort: (key: K | CommonSortKey | 'fit') => void
  afterTitle?: ReactNode
  beforeFit?: ReactNode
}) {
  const { t } = useTranslation()
  return (
    <TableHeader className="sticky top-0 z-10 bg-background">
      <TableRow>
        <SortableHead<K | CommonSortKey | 'fit'> testIdPrefix={testIdPrefix} column="age" sort={sort} onSort={onSort}>
          {t('search.age')}
        </SortableHead>
        <SortableHead<K | CommonSortKey | 'fit'> testIdPrefix={testIdPrefix} column="title" sort={sort} onSort={onSort}>
          {t('search.release')}
        </SortableHead>
        {afterTitle}
        <SortableHead<K | CommonSortKey | 'fit'> testIdPrefix={testIdPrefix} column="indexer" sort={sort} onSort={onSort}>
          {t('search.indexer')}
        </SortableHead>
        <SortableHead<K | CommonSortKey | 'fit'> testIdPrefix={testIdPrefix} column="size" sort={sort} onSort={onSort}>
          {t('search.size')}
        </SortableHead>
        <SortableHead<K | CommonSortKey | 'fit'> testIdPrefix={testIdPrefix} column="peers" sort={sort} onSort={onSort}>
          {t('search.peers')}
        </SortableHead>
        {beforeFit}
        <SortableHead<K | CommonSortKey | 'fit'> testIdPrefix={testIdPrefix} column="fit" sort={sort} onSort={onSort} title={t('search.fitSort')}>
          {t('search.fit')}
        </SortableHead>
        <TableHead className="text-right">{t('search.grab')}</TableHead>
      </TableRow>
    </TableHeader>
  )
}

/** How old the release is; the tooltip shows `exact`, the date as the caller writes it. */
export function ReleaseAgeCell({ publishDate, exact }: { publishDate: string; exact: string }) {
  return (
    <TableCell className="align-top whitespace-nowrap">
      <Tooltip>
        <TooltipTrigger asChild>
          <span>{formatAge(publishDate)}</span>
        </TooltipTrigger>
        <TooltipContent>{exact}</TooltipContent>
      </Tooltip>
    </TableCell>
  )
}

/** One version in the grab menu: its verdict, its name (bold when it is the target), then the caller's note. */
export function VersionMenuItem({
  name,
  decision,
  isTarget,
  note,
  disabled,
  testId,
  onSelect,
}: {
  name: string
  decision: VersionDecision | undefined
  isTarget: boolean
  note: string
  disabled?: boolean
  testId?: string
  onSelect: () => void
}) {
  return (
    <DropdownMenuItem disabled={disabled} onSelect={onSelect} data-testid={testId}>
      <VerdictIcon decision={decision} />
      <span className={cn(isTarget && 'font-medium')}>{name}</span>
      <span className="ml-auto pl-4 text-xs text-muted-foreground">{note}</span>
    </DropdownMenuItem>
  )
}

/** The toast after a grab. Shadow mode: the release is recorded as Bigarr's pick, nothing reaches a client. */
export function toastGrabbed(t: TFunction, result: GrabResult, title: string, version: string) {
  if (result.shadow) toast.success(t('search.picked', { title, version }))
  else toast.success(t('search.grabbed', { title, version, client: result.downloadClient ?? '' }))
}
