import { useEffect, useRef, useState } from 'react'
import { useMutation, useQueryClient } from '@tanstack/react-query'
import { cn } from 'cn'
import { CopyPlusIcon, LoaderCircleIcon, PencilLineIcon } from 'lucide-react'
import { useTranslation } from 'react-i18next'
import { TableFrame } from '@/components/TableFrame'
import { queue, search, type Movie, type Release, type Version } from '@/api/client'
import { ErrorAlert } from '@/components/ErrorAlert'
import { Button } from '@/components/ui/button'
import { DropdownMenuItem, DropdownMenuSeparator } from '@/components/ui/dropdown-menu'
import { Table, TableBody, TableCell, TableRow } from '@/components/ui/table'
import { OneShotGrabDialog } from '@/features/search/OneShotGrabDialog'
import { GrabOverrideDialog } from '@/features/search/GrabOverrideDialog'
import type { GrabOverride } from '@/features/search/grabOverride'
import { grabObjections } from '@/features/search/grabRules'
import { FitCell } from '@/features/search/ReasonsDisplay'
import { InteractiveSearchIcon } from '@/features/search/SearchButtons'
import { ShowQueriesToggle, SearchQueriesPanel, useShowQueries } from '@/features/search/SearchQueriesPanel'
import {
  commonComparators,
  GrabConfirmDialog,
  grabRequest,
  GrabSplitButton,
  IndexerErrors,
  IndexerSizePeersCells,
  isGrabbable,
  type PendingGrab,
  ReleaseAgeCell,
  ReleaseTableHeader,
  ReleaseTitleCell,
  SearchForm,
  SearchSkeleton,
  SearchSummary,
  sortReleases,
  type SubmittedSearch,
  toastGrabbed,
  useReleaseSort,
  useSearchRun,
  VersionMenuItem,
} from '@/features/search/releaseTable'
import { versionFits } from '@/features/search/rejectionReasons'
import { PickBadges, pickedRowClass, PicksBanner, releaseKey, useFlashRow } from '@/features/search/releasePicks'
import { pickKey } from '@/features/search/searchIndexers'
import { type RunningSearch, withProgress } from '@/features/search/searchProgress'
import { useSteadyResults } from '@/features/search/useSteadyResults'
import { formatDateTime } from '@/i18n'
import { toastError } from '@/lib/toastError'

type SortKey = keyof typeof commonComparators

/** The film is acceptable for at least one version, and the release is the film. */
function fitsAny(release: Release) {
  return release.matchesMovie && release.versions.some((v) => v.approved)
}

/** The last search shown for this film, so a remount (navigating away and back) shows it again with its text and indexers. */
function cachedSearch(queryClient: ReturnType<typeof useQueryClient>, movieId: number): SubmittedSearch | null {
  const latest = queryClient
    .getQueryCache()
    .findAll({ queryKey: ['search', movieId] })
    .filter((q) => q.state.data !== undefined)
    .sort((a, b) => b.state.dataUpdatedAt - a.state.dataUpdatedAt)[0]
  if (!latest) return null
  const ids = String(latest.queryKey[3] ?? 'all')
  return { text: String(latest.queryKey[2] ?? ''), ids: ids === 'all' ? undefined : ids.split(',').filter(Boolean).map(Number) }
}

/**
 * Interactive search for one film: every indexer once, every release judged by every version. The
 * version is chosen when grabbing; each release suggests the one it fits. A typed text replaces the film's ids and
 * titles for films listed under another name; the releases are still judged against this film's versions.
 */
export function InteractiveSearch({ movie, runRequest = 0 }: { movie: Movie; /** Bumped from the page's header button: search now and scroll here. */ runRequest?: number }) {
  const { t } = useTranslation()
  const queryClient = useQueryClient()
  const [showQueries, setShowQueries] = useShowQueries()
  const runKey = (search: SubmittedSearch | null) => `${movie.id}|${pickKey(search?.ids)}|${search?.text ?? ''}`
  // What the indexers have brought while others are still being asked.
  const [running, setRunning] = useState<RunningSearch | null>(null)
  // Text '' is the film's own search (ids and titles), anything else the user's text.
  const searchRun = useSearchRun({
    keyPrefix: ['search', movie.id],
    fetch: (submitted, context) => {
      const run = { key: runKey(submitted), text: submitted?.text ?? '' }
      setRunning(null)
      return search.movie(movie.id, { query: run.text || undefined, includeQueries: showQueries, indexerIds: submitted?.ids }, context.signal, (line) =>
        setRunning((current) => withProgress(current, line, run)),
      )
    },
    initial: () => cachedSearch(queryClient, movie.id),
  })
  const { submitted, text, setText, query, isSubmitted, run } = searchRun
  // A first search shows what has arrived. A repeated one keeps the previous complete list until the new one is complete.
  const progress = !query.data && submitted && running?.key === runKey(submitted) ? running : null
  const latest = query.data ? { view: query.data, partial: false } : progress && progress.waiting.length < progress.asked ? { view: progress.view, partial: true } : undefined
  const results = useRef<HTMLDivElement>(null)
  const { shown, behind, showLatest } = useSteadyResults(latest, results)
  const [sort, onSort] = useReleaseSort<SortKey>()
  const [oneShot, setOneShot] = useState<{ release: Release; profileId: number } | null>(null)
  const [pending, setPending] = useState<PendingGrab | null>(null)
  const [overriding, setOverriding] = useState<{ release: Release; versionId: number | undefined } | null>(null)
  const section = useRef<HTMLElement>(null)
  // The row just grabbed, or asked for from the picks banner: scrolled to and lit for a moment.
  const [flash, setFlash] = useFlashRow(section)
  const lastRun = useRef(runRequest)
  // biome-ignore lint/correctness/useExhaustiveDependencies: only a new request from the header runs it, with the text as it is then
  useEffect(() => {
    if (runRequest === lastRun.current) return
    lastRun.current = runRequest
    section.current?.scrollIntoView({ behavior: 'smooth', block: 'start' })
    scrollOnResults.current = true
    run(text.trim())
  }, [runRequest])
  // The page is often too short to bring the section to the top before the results arrive: scroll again once the first do.
  const nothingYet = query.isFetching && !(shown?.partial && shown.view.releases.length > 0)
  const scrollOnResults = useRef(false)
  useEffect(() => {
    if (nothingYet || !scrollOnResults.current) return
    scrollOnResults.current = false
    section.current?.scrollIntoView({ behavior: 'smooth', block: 'start' })
  }, [nothingYet])

  const versionById = new Map(movie.versions.map((v) => [v.id, v]))
  const defaultVersion = movie.versions.find((v) => v.isDefault) ?? movie.versions[0]

  const grab = useMutation({
    mutationFn: ({ release, versionId, override }: { release: Release; versionId: number; override?: GrabOverride }) =>
      queue.grab({ ...grabRequest(release, versionId), ...override }),
    onSuccess: async (result, { release, versionId }) => {
      toastGrabbed(t, result, release.title, versionById.get(versionId)?.name ?? '')
      await queryClient.invalidateQueries({ queryKey: ['movie', movie.id] })
      await queryClient.invalidateQueries({ queryKey: ['movies'] })
      await queryClient.invalidateQueries({ queryKey: ['queue'] })
      await queryClient.invalidateQueries({ queryKey: ['history'] })
      // While the first search still runs, its complete list will tell of this grab.
      if (query.data) await query.refetch()
      setFlash(releaseKey(release))
    },
    onError: (e) => toastError(e, t('search.grabFailed')),
  })

  // The grab button grabs right away, whatever the version's verdict: the row already shows it, as on the series side.
  // Only a release that is not this film asks first, with every reason listed.
  const requestGrab = (release: Release, versionId: number) => {
    const go = () => grab.mutate({ release, versionId })
    if (release.matchesMovie) {
      go()
      return
    }

    const decision = release.versions.find((v) => v.versionId === versionId)
    const reasons = grabObjections(release.matchesMovie, release.rejections, decision, t('search.noVerdict'))
    setPending({ title: release.title, version: versionById.get(versionId)?.name ?? '', reasons, go })
  }

  const data = shown?.view
  const releases = data ? sortReleases(data.releases, sort, commonComparators) : []
  const fitsOf = (release: Release) => versionFits(release.versions, release.matchesMovie ? [] : release.rejections.map((r) => t('search.notThisFilm', { reason: r.reason })), t('search.reasons.release'))

  return (
    <section ref={section} className="flex scroll-mt-4 flex-col gap-3" data-testid="interactive-search">
      <div className="flex flex-wrap items-center gap-3">
        <h2 className="text-xl font-semibold tracking-tight">{t('search.title')}</h2>
        <SearchForm
          run={searchRun}
          testIdPrefix="search"
          placeholder={t('search.queryPlaceholder')}
          className="ml-auto"
          disabled={movie.versions.length === 0}
          icon={<InteractiveSearchIcon className={query.isFetching ? 'animate-pulse' : undefined} aria-hidden="true" />}
          label={query.isFetching ? t('search.searching') : isSubmitted(text.trim()) ? t('search.searchAgain') : t('search.search')}
        />
        <ShowQueriesToggle checked={showQueries} onChange={setShowQueries} testId="search-show-queries" />
      </div>

      {submitted === null && <p className="text-sm text-muted-foreground">{t('search.hint')}</p>}

      {(progress || behind) && (
        <SearchProgressLine running={query.isFetching ? progress : null} failed={query.isError} more={behind && latest ? latest.view.releases.length - (data?.releases.length ?? 0) : null} onShow={showLatest} />
      )}

      {query.isFetching && !data && <SearchSkeleton />}

      {!data && <ErrorAlert error={query.error} fallback={t('search.failed')} />}

      {data && (
        <div ref={results} className="flex flex-col gap-3">
          {data.query && (
            <p className="text-sm" data-testid="search-text-note">
              {t('search.textResults', { query: data.query })}{' '}
              <Button
                type="button"
                variant="link"
                className="h-auto p-0"
                onClick={() => {
                  setText('')
                  run('')
                }}
              >
                {t('search.searchFilm')}
              </Button>
            </p>
          )}

          <SearchSummary releases={data.releases} indexersQueried={data.indexersQueried} versions={movie.versions} matches={(r) => r.matchesMovie} />

          <IndexerErrors errors={data.indexerErrors} />

          {showQueries && !shown?.partial && <SearchQueriesPanel queries={data.queries} />}

          <PicksBanner releases={releases} onShow={setFlash} />

          {releases.length === 0 && shown?.partial && query.isFetching ? (
            <SearchSkeleton />
          ) : releases.length === 0 ? (
            <p className="text-sm text-muted-foreground">{t('search.noResults')}</p>
          ) : (
            <TableFrame className="max-h-[32rem] overflow-y-auto">
              <Table data-testid="search-results">
                <ReleaseTableHeader testIdPrefix="sort" sort={sort} onSort={onSort} />
                <TableBody>
                  {releases.map((release) => {
                    const target = versionById.get(release.suggestedVersionId ?? -1) ?? defaultVersion
                    return (
                      <ReleaseRow
                        key={releaseKey(release)}
                        flash={flash}
                        release={release}
                        fits={fitsOf(release)}
                        versions={movie.versions}
                        target={target}
                        grabbing={grab.isPending && grab.variables?.release.guid === release.guid && grab.variables.release.indexerId === release.indexerId}
                        onGrab={(versionId) => requestGrab(release, versionId)}
                        onGrabOneShot={() => setOneShot({ release, profileId: target?.qualityProfileId ?? defaultVersion?.qualityProfileId ?? 0 })}
                        onOverride={() => setOverriding({ release, versionId: target?.id })}
                      />
                    )
                  })}
                </TableBody>
              </Table>
            </TableFrame>
          )}

          <p className="text-xs text-muted-foreground">{t('search.grabHint')}</p>

          <ErrorAlert error={query.error} fallback={t('search.failed')} />
        </div>
      )}

      <GrabConfirmDialog pending={pending} onClose={() => setPending(null)} />
      {overriding && (
        <GrabOverrideDialog
          release={overriding.release}
          versions={movie.versions}
          defaultVersionId={overriding.versionId}
          onGrab={(versionId, override) => grab.mutate({ release: overriding.release, versionId, override })}
          onClose={() => setOverriding(null)}
        />
      )}
      {oneShot && <OneShotGrabDialog movie={movie} release={oneShot.release} defaultProfileId={oneShot.profileId} onClose={() => setOneShot(null)} />}
    </section>
  )
}

/**
 * Above a list that is not complete: who is still being asked, and the way to what the list holds back while the user is
 * on it. One line of a fixed height, so the rows below never move because of it.
 */
function SearchProgressLine({ running, failed, more, onShow }: { running: RunningSearch | null; failed: boolean; /** Releases held back; null when none is. */ more: number | null; onShow: () => void }) {
  const { t } = useTranslation()
  const text = running
    ? t('search.waitingFor', { answered: running.asked - running.waiting.length, asked: running.asked, names: running.waiting.join(', ') })
    : t(failed ? 'search.stoppedEarly' : 'search.allAnswered')
  return (
    <div className="flex h-8 items-center gap-2 text-sm" data-testid="search-progress">
      {running && <LoaderCircleIcon className="size-4 shrink-0 animate-spin text-muted-foreground" aria-hidden="true" />}
      <p className="min-w-0 truncate" title={text} role="status">
        {text}
      </p>
      {more !== null && (
        <Button type="button" variant="outline" size="sm" className="shrink-0" title={t('search.heldHint')} onClick={onShow} data-testid="search-show-latest">
          {more > 0 ? t('search.showMore', { count: more }) : t('search.showLatest')}
        </Button>
      )}
    </div>
  )
}

function ReleaseRow({
  flash,
  release,
  fits,
  versions,
  target,
  grabbing,
  onGrab,
  onGrabOneShot,
  onOverride,
}: {
  /** The row lit for a moment: just grabbed, or asked for from the picks banner. */
  flash: string | null
  release: Release
  fits: ReturnType<typeof versionFits>
  versions: Version[]
  /** Where the grab button sends the release: the version that accepts it, or the closest. */
  target: Version | undefined
  grabbing: boolean
  onGrab: (versionId: number) => void
  /** Creates a one-shot version for this release and grabs it there. */
  onGrabOneShot: () => void
  /** Grabs it as the user says it is: version, quality, languages. */
  onOverride: () => void
}) {
  const { t } = useTranslation()
  const good = fitsAny(release)
  const grabbable = isGrabbable(release)
  const details = [
    release.edition,
    release.releaseGroup,
    release.languages.length > 0 ? release.languages.join(', ') : null,
    release.isRepack ? t('search.repack') : null,
  ].filter((d): d is string => !!d)
  const decisionFor = (versionId: number) => release.versions.find((v) => v.versionId === versionId)
  const targetDecision = target ? decisionFor(target.id) : undefined
  const targetBusy = target?.status === 'downloading'
  const accepted = release.matchesMovie && !!targetDecision?.approved

  const grabTip = !grabbable
    ? t('search.grabNoLink')
    : targetBusy
      ? t('search.grabBlockedFor', { version: target?.name ?? '' })
      : !release.matchesMovie
        ? t('search.grabMismatch', { version: target?.name ?? '' })
        : accepted
          ? t('search.grabFor', { version: target?.name ?? '' })
          : t('search.grabAnyway', { version: target?.name ?? '' })

  return (
    <TableRow className={cn(!good && 'text-muted-foreground', pickedRowClass(release, flash))} data-fits={good} data-picked={(release.picks ?? []).length > 0} data-release-key={releaseKey(release)}>
      <ReleaseAgeCell publishDate={release.publishDate} exact={formatDateTime(release.publishDate)} />
      <ReleaseTitleCell release={release} good={good} details={details} className="min-w-[24rem]" extra={<PickBadges release={release} />} />
      <IndexerSizePeersCells release={release} />
      <FitCell fits={fits} matches={release.matchesMovie} testId="release-fit" />
      <TableCell className="align-top">
        <GrabSplitButton
          accepted={accepted}
          tip={grabTip}
          targetName={target?.name}
          grabbing={grabbing}
          disabled={grabbing || targetBusy || !grabbable || !target}
          menuDisabled={grabbing || !grabbable}
          onGrab={() => target && onGrab(target.id)}
          testId="grab"
          menuTestId="grab-menu"
          menuClassName="min-w-64"
        >
          {versions.map((v) => {
            const busy = v.status === 'downloading'
            return (
              <VersionMenuItem
                key={v.id}
                name={v.name}
                decision={decisionFor(v.id)}
                isTarget={v.id === target?.id}
                note={
                  busy
                    ? t('search.activeDownload')
                    : [v.isDefault ? t('search.defaultVersion') : null, v.mode === 'oneShot' ? t('versions.oneShot').toLowerCase() : null, v.id === target?.id ? t('search.suggested') : null]
                        .filter(Boolean)
                        .join(' · ')
                }
                disabled={busy}
                testId="grab-version"
                onSelect={() => onGrab(v.id)}
              />
            )
          })}
          <DropdownMenuSeparator />
          <DropdownMenuItem onSelect={onOverride} data-testid="grab-override">
            <PencilLineIcon />
            {t('grabOverride.menu')}
          </DropdownMenuItem>
          <DropdownMenuItem onSelect={onGrabOneShot} data-testid="grab-oneshot">
            <CopyPlusIcon />
            {t('search.grabOneShot')}
          </DropdownMenuItem>
        </GrabSplitButton>
      </TableCell>
    </TableRow>
  )
}
