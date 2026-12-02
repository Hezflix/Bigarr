import { useEffect, useRef, useState, type FormEvent } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { cn } from 'cn'
import { PencilLineIcon, SearchIcon } from 'lucide-react'
import { useTranslation } from 'react-i18next'
import { toast } from 'sonner'
import { queue, search, series as seriesApi, type Series, type SeriesRelease, type SeriesVersion } from '@/api/client'
import { Alert, AlertDescription } from '@/components/ui/alert'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import { Dialog, DialogContent, DialogDescription, DialogHeader, DialogTitle } from '@/components/ui/dialog'
import { DropdownMenuItem, DropdownMenuSeparator } from '@/components/ui/dropdown-menu'
import { Input } from '@/components/ui/input'
import { SortableHead as SharedSortableHead } from '@/components/SortableHead'
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from '@/components/ui/table'
import { Tooltip, TooltipContent, TooltipTrigger } from '@/components/ui/tooltip'
import type { GrabOverride } from '@/features/search/grabOverride'
import { grabObjections, languagesComparator, qualityComparator } from '@/features/search/grabRules'
import { IndexerPicker, useIndexerPick } from '@/features/search/IndexerPicker'
import { FitCell } from '@/features/search/ReasonsDisplay'
import { ShowQueriesToggle, SearchQueriesPanel, useShowQueries } from '@/features/search/SearchQueriesPanel'
import {
  commonComparators,
  grabRequest,
  GrabSplitButton,
  IndexerErrors,
  IndexerSizePeersCells,
  isGrabbable,
  QualityLanguagesFormatsCells,
  ReleaseTitleCell,
  SearchSkeleton,
  sortReleases,
  temporaryStyle,
  useReleaseSort,
  VerdictIcon,
} from '@/features/search/releaseTable'
import { versionFits } from '@/features/search/rejectionReasons'
import { PickBadges, pickedRowClass, PicksBanner, releaseKey, useFlashRow } from '@/features/search/releasePicks'
import { pickKey } from '@/features/search/searchIndexers'
import { formatAge } from '@/i18n'

import { type PendingSeriesGrab, SeriesGrabDialog } from './SeriesGrabDialog'
import { OnDiskSize } from './OnDiskSize'
import { directGrabEpisodeIds, pickableEpisodes, prefillEpisodeIds, scopeSizes, type SeriesSearchScope } from './seriesGrabScope'
import { errorMessage } from '@/lib/errorMessage'
import { toastError } from '@/lib/toastError'

export type { SeriesSearchScope }

type SortKey = keyof typeof commonComparators | 'episodes' | 'quality' | 'languages' | 'score'

const SortableHead = (props: Omit<Parameters<typeof SharedSortableHead<SortKey | 'fit'>>[0], 'testIdPrefix'>) => <SharedSortableHead testIdPrefix="series-sort" {...props} />

const fitsAny = (release: SeriesRelease) => release.matchesSeries && release.episodes.length > 0 && release.versions.some((v) => v.approved)

/**
 * Interactive search for a series (Sonarr's manual search): an episode, a season (packs and single episodes together)
 * or the whole series, every release mapped to episodes and judged by every version, rejections spelled out. Every grab
 * asks for its episodes, started from Bigarr's match (or the search scope when there is none): the scope decides what is
 * listed, never what a release goes to. In shadow mode the grab is recorded as a pick.
 */
export function SeriesSearchDialog({ series, scope, onClose }: { series: Series; scope: SeriesSearchScope; onClose: () => void }) {
  const { t } = useTranslation()
  const queryClient = useQueryClient()
  const indexerPick = useIndexerPick()
  // The search as run: its text and the indexers picked (undefined: every one). The dialog searches on opening, once the
  // indexer list says which ones this tab left out.
  const [submitted, setSubmitted] = useState<{ text: string; ids: number[] | undefined } | null>(null)
  useEffect(() => {
    if (indexerPick.ready && submitted === null) setSubmitted({ text: '', ids: indexerPick.ids })
  }, [indexerPick.ready, indexerPick.ids, submitted])
  const [text, setText] = useState('')
  const [sort, onSort] = useReleaseSort<SortKey>()
  const [pending, setPending] = useState<PendingSeriesGrab | null>(null)
  // The dialog stays open after a grab: a grabbed row cannot be grabbed twice, the others can. What was picked comes
  // back with the results (picks), for this dialog's grabs and earlier ones.
  const [grabbed, setGrabbed] = useState<Map<string, { version: string; shadow: boolean }>>(new Map())
  const episodes = useQuery({ queryKey: ['seriesEpisodes', series.id], queryFn: () => seriesApi.episodes(series.id) })
  const files = useQuery({ queryKey: ['seriesFiles', series.id], queryFn: () => seriesApi.files(series.id) })
  const [showQueries, setShowQueries] = useShowQueries()
  const results = useRef<HTMLDivElement>(null)
  const [flash, setFlash] = useFlashRow(results)
  const scopeKey = scope.kind === 'episode' ? `e${scope.episodeId}` : scope.kind === 'season' ? `s${scope.season}${scope.orderSeason ? 'o' : ''}` : 'all'
  const query = useQuery({
    queryKey: ['seriesSearch', series.id, scopeKey, submitted?.text ?? '', pickKey(submitted?.ids)],
    queryFn: () =>
      search.series(series.id, scope.kind === 'episode' ? { episodeId: scope.episodeId } : scope.kind === 'season' ? { season: scope.season, orderSeason: scope.orderSeason } : {}, {
        query: submitted?.text || undefined,
        includeQueries: showQueries,
        indexerIds: submitted?.ids,
      }),
    enabled: submitted !== null,
    staleTime: Number.POSITIVE_INFINITY,
    retry: false,
  })

  const versionById = new Map(series.versions.map((v) => [v.id, v]))
  const sizes = files.data && episodes.data ? scopeSizes(files.data.files, episodes.data, scope) : undefined
  const defaultVersion = series.versions.find((v) => v.isDefault) ?? series.versions[0]
  // Where the grab button sends a release, and so the score shown and sorted on: the suggested version, else the default.
  const targetOf = (release: SeriesRelease) => versionById.get(release.suggestedVersionId ?? -1) ?? defaultVersion
  const scoreOf = (release: SeriesRelease) => release.versions.find((v) => v.versionId === targetOf(release)?.id)?.customFormatScore ?? 0
  const comparators: Record<SortKey, (a: SeriesRelease, b: SeriesRelease) => number> = {
    ...commonComparators,
    episodes: (a, b) => a.episodes.length - b.episodes.length,
    quality: qualityComparator,
    languages: languagesComparator,
    score: (a, b) => scoreOf(a) - scoreOf(b),
  }

  const grab = useMutation({
    mutationFn: ({ release, versionId, episodeIds, override }: { release: SeriesRelease; versionId: number; episodeIds: number[]; override: GrabOverride }) =>
      queue.grab({ ...grabRequest(release, versionId), episodeIds, numbering: release.numbering, ...override }),
    onSuccess: async (result, { release, versionId }) => {
      const version = versionById.get(versionId)?.name ?? ''
      setGrabbed((current) => new Map(current).set(releaseKey(release), { version, shadow: result.shadow }))
      if (result.shadow) toast.success(t('search.picked', { title: release.title, version }))
      else toast.success(t('search.grabbed', { title: release.title, version, client: result.downloadClient ?? '' }))
      await queryClient.invalidateQueries({ queryKey: ['seriesEpisodes', series.id] })
      await queryClient.invalidateQueries({ queryKey: ['seriesDetail', series.id] })
      await queryClient.invalidateQueries({ queryKey: ['queue'] })
      await queryClient.invalidateQueries({ queryKey: ['history'] })
      await query.refetch()
      setFlash(releaseKey(release))
    },
    onError: (e) => toastError(e, t('search.grabFailed')),
  })

  // The grab button sends a release to Bigarr's match right away, whatever the version's verdict: the row already shows
  // it. It asks first only when the episodes are the user's to pick (mapped to no episode, another show, or an episode
  // the version cannot take), prefilled with the match or the scope's episodes (none for the whole series), the reasons
  // listed in the same dialog. "Override and grab…" always opens the dialog, its quality and languages folded.
  const requestGrab = (release: SeriesRelease, versionId: number, ask = false) => {
    const pickable = pickableEpisodes(episodes.data ?? [], versionId)
    const direct = directGrabEpisodeIds(release, pickable)
    if (!ask && direct) {
      grab.mutate({ release, versionId, episodeIds: direct, override: {} })
      return
    }

    const mapped = release.episodes.length > 0
    const decision = release.versions.find((v) => v.versionId === versionId)
    setPending({
      title: release.title,
      version: versionById.get(versionId)?.name ?? '',
      reasons: grabObjections(release.matchesSeries && mapped, release.rejections, decision, t('search.noVerdict')),
      episodes: pickable,
      prefill: prefillEpisodeIds(release, scope, pickable),
      matched: mapped ? (release.episodesLabel ?? null) : null,
      release,
      go: (episodeIds, override) => grab.mutate({ release, versionId, episodeIds, override }),
    })
  }

  const run = (nextText: string) => {
    if (submitted && nextText === submitted.text && pickKey(indexerPick.ids) === pickKey(submitted.ids)) {
      void query.refetch()
      return
    }

    queryClient.removeQueries({ queryKey: ['seriesSearch', series.id, scopeKey, nextText, pickKey(indexerPick.ids)], exact: true })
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

  const data = query.data
  const releases = data ? sortReleases(data.releases, sort, comparators) : []
  const fitsOf = (release: SeriesRelease) => versionFits(release.versions, release.rejections.map((r) => r.reason), t('search.reasons.release'))
  const acceptable = series.versions.map((v) => ({
    version: v,
    count: data?.releases.filter((r) => r.matchesSeries && r.episodes.length > 0 && r.versions.some((d) => d.versionId === v.id && d.approved)).length ?? 0,
  }))

  return (
    <Dialog open onOpenChange={(open) => !open && onClose()}>
      <DialogContent className="flex max-h-[90dvh] flex-col sm:max-w-[min(98vw,112rem)]" data-testid="series-search">
        <DialogHeader>
          <DialogTitle>
            {t('seriesSearch.title', { what: scope.label, series: series.title })}
            <OnDiskSize sizes={sizes && series.versions.map((v) => ({ version: v.name, size: sizes.get(v.id) ?? 0 }))} testId="series-search-size" />
          </DialogTitle>
          <DialogDescription>{t(`seriesSearch.hint.${scope.kind}`)}</DialogDescription>
        </DialogHeader>

        <search>
          <form onSubmit={submit} className="flex flex-wrap items-center gap-2">
            <Input
              value={text}
              onChange={(e) => setText(e.target.value)}
              placeholder={t('seriesSearch.queryPlaceholder')}
              aria-label={t('search.queryLabel')}
              maxLength={200}
              className="w-72"
              data-testid="series-search-query"
            />
            <IndexerPicker pick={indexerPick} testId="series-search-indexers" />
            <Button type="submit" disabled={query.isFetching || indexerPick.none || !indexerPick.ready} title={indexerPick.none ? t('searchIndexers.noneHint') : undefined} data-testid="series-search-run">
              <SearchIcon className={query.isFetching ? 'animate-pulse' : undefined} />
              {query.isFetching ? t('search.searching') : t('search.searchAgain')}
            </Button>
            {data && (
              <p className="text-xs text-muted-foreground">
                {t('search.summary', { releases: data.releases.length, indexers: data.indexersQueried })}{' '}
                {acceptable.map(({ version, count }) => t('search.acceptableFor', { count, version: version.name })).join(' · ')}
              </p>
            )}
            <ShowQueriesToggle checked={showQueries} onChange={setShowQueries} testId="series-search-show-queries" />
          </form>
        </search>

        {(query.isFetching || submitted === null) && !data && <SearchSkeleton />}

        {query.error && (
          <Alert variant="destructive">
            <AlertDescription>{errorMessage(query.error, t('search.failed'))}</AlertDescription>
          </Alert>
        )}

        {data && <IndexerErrors errors={data.indexerErrors} />}

        {data && showQueries && <SearchQueriesPanel queries={data.queries} />}

        {data?.query && <p className="text-sm">{t('seriesSearch.textResults', { query: data.query })}</p>}
        {data?.orderFallback && (
          <p className="text-sm text-muted-foreground" data-testid="series-search-order-fallback">
            {t('seriesSearch.orderFallback')}
          </p>
        )}

        {data && <PicksBanner releases={releases} onShow={setFlash} />}

        {data &&
          (releases.length === 0 ? (
            <p className="text-sm text-muted-foreground">{t('search.noResults')}</p>
          ) : (
            <div ref={results} className="min-h-0 flex-1 overflow-auto rounded-lg border">
              <Table data-testid="series-search-results">
                <TableHeader className="sticky top-0 z-10 bg-background">
                  <TableRow>
                    <SortableHead column="age" sort={sort} onSort={onSort}>
                      {t('search.age')}
                    </SortableHead>
                    <SortableHead column="title" sort={sort} onSort={onSort}>
                      {t('search.release')}
                    </SortableHead>
                    <SortableHead column="episodes" sort={sort} onSort={onSort}>
                      {t('seriesSearch.episodes')}
                    </SortableHead>
                    <SortableHead column="indexer" sort={sort} onSort={onSort}>
                      {t('search.indexer')}
                    </SortableHead>
                    <SortableHead column="size" sort={sort} onSort={onSort}>
                      {t('search.size')}
                    </SortableHead>
                    <SortableHead column="peers" sort={sort} onSort={onSort}>
                      {t('search.peers')}
                    </SortableHead>
                    <SortableHead column="quality" sort={sort} onSort={onSort}>
                      {t('search.quality')}
                    </SortableHead>
                    <SortableHead column="languages" sort={sort} onSort={onSort}>
                      {t('search.languages')}
                    </SortableHead>
                    <SortableHead column="score" sort={sort} onSort={onSort} title={t('search.scoreSort')}>
                      {t('search.formats')}
                    </SortableHead>
                    <SortableHead column="fit" sort={sort} onSort={onSort} title={t('search.fitSort')}>
                      {t('search.fit')}
                    </SortableHead>
                    <TableHead className="text-right">{t('search.grab')}</TableHead>
                  </TableRow>
                </TableHeader>
                <TableBody>
                  {releases.map((release) => (
                    <ReleaseRow
                      key={releaseKey(release)}
                      flash={flash}
                      release={release}
                      fits={fitsOf(release)}
                      versions={series.versions}
                      target={targetOf(release)}
                      grabbing={grab.isPending && grab.variables?.release.guid === release.guid && grab.variables.release.indexerId === release.indexerId}
                      grabbed={grabbed.get(releaseKey(release))}
                      episodesLoaded={episodes.isSuccess}
                      onGrab={(versionId) => requestGrab(release, versionId)}
                      onOverride={(versionId) => requestGrab(release, versionId, true)}
                    />
                  ))}
                </TableBody>
              </Table>
            </div>
          ))}
        <SeriesGrabDialog pending={pending} onClose={() => setPending(null)} />
      </DialogContent>
    </Dialog>
  )
}

function ReleaseRow({
  flash,
  release,
  fits,
  versions,
  target,
  grabbing,
  grabbed,
  episodesLoaded,
  onGrab,
  onOverride,
}: {
  /** The row lit for a moment: just grabbed, or asked for from the picks banner. */
  flash: string | null
  release: SeriesRelease
  fits: ReturnType<typeof versionFits>
  versions: SeriesVersion[]
  target: SeriesVersion | undefined
  grabbing: boolean
  /** Grabbed (or picked, in shadow mode) from this dialog. */
  grabbed: { version: string; shadow: boolean } | undefined
  /** The series' episodes are there to pick from. */
  episodesLoaded: boolean
  onGrab: (versionId: number) => void
  /** Opens the grab with the quality and languages to set, for the suggested version. */
  onOverride: (versionId: number) => void
}) {
  const { t } = useTranslation()
  const good = fitsAny(release)
  const mapped = release.episodes.length > 0
  const grabbable = episodesLoaded && isGrabbable(release) && !grabbed
  const details = [release.releaseGroup, release.isRepack ? t('search.repack') : null].filter((d): d is string => !!d)
  const decisionFor = (versionId: number) => release.versions.find((v) => v.versionId === versionId)
  const targetDecision = target ? decisionFor(target.id) : undefined
  const accepted = release.matchesSeries && !!targetDecision?.approved
  const grabTip = grabbed
    ? t(grabbed.shadow ? 'seriesSearch.pickedFor' : 'seriesSearch.grabbedFor', { version: grabbed.version })
    : !isGrabbable(release)
      ? t('search.grabNoLink')
      : !mapped
        ? t('seriesSearch.grabUnmapped', { version: target?.name ?? '' })
        : accepted
          ? t('seriesSearch.grabFor', { version: target?.name ?? '', episodes: release.episodesLabel ?? '' })
          : t('search.grabAnyway', { version: target?.name ?? '' })

  return (
    <TableRow
      className={cn(!good && 'text-muted-foreground', pickedRowClass(release, flash))}
      data-fits={good}
      data-picked={(release.picks ?? []).length > 0}
      data-release-key={releaseKey(release)}
      data-testid="series-release"
    >
      <TableCell className="align-top whitespace-nowrap">
        <Tooltip>
          <TooltipTrigger asChild>
            <span>{formatAge(release.publishDate)}</span>
          </TooltipTrigger>
          <TooltipContent>{new Date(release.publishDate).toLocaleString()}</TooltipContent>
        </Tooltip>
      </TableCell>
      <ReleaseTitleCell release={release} good={good} details={details} className="min-w-[17rem]" badges={false} extra={<PickBadges release={release} />} />
      <TableCell className="align-top whitespace-nowrap" data-testid="release-episodes">
        {mapped ? (
          <span className="flex flex-col items-start gap-1">
            {release.fullSeason && <Badge variant="outline">{t('seriesSearch.pack')}</Badge>}
            <span className="text-xs tabular-nums">{release.episodesLabel}</span>
            {release.numbering && release.numbering !== 'tvdb' && (
              <Badge variant="outline" title={t(`seriesSearch.numberingHint.${release.numbering}`)} data-testid="release-numbering">
                {t(`seriesSearch.numbering.${release.numbering}`)}
              </Badge>
            )}
            {release.held && (
              <Badge variant="outline" className={temporaryStyle} data-testid="release-held">
                {t('seriesSearch.held')}
              </Badge>
            )}
          </span>
        ) : (
          <span className="text-xs">—</span>
        )}
      </TableCell>
      <IndexerSizePeersCells release={release} />
      <QualityLanguagesFormatsCells release={release} score={targetDecision?.customFormatScore} scoreVersion={target?.name} />
      <FitCell fits={fits} matches={release.matchesSeries} testId="series-release-fit" />
      <TableCell className="align-top">
        <GrabSplitButton
          accepted={accepted}
          tip={grabTip}
          targetName={target?.name}
          grabbing={grabbing}
          disabled={grabbing || !grabbable || !target}
          menuDisabled={grabbing || !grabbable}
          onGrab={() => target && onGrab(target.id)}
          testId="series-grab"
          menuClassName="min-w-56"
        >
          {versions.map((v) => (
            <DropdownMenuItem key={v.id} onSelect={() => onGrab(v.id)}>
              <VerdictIcon decision={decisionFor(v.id)} />
              <span className={cn(v.id === target?.id && 'font-medium')}>{v.name}</span>
              <span className="ml-auto pl-4 text-xs text-muted-foreground">
                {[v.isDefault ? t('search.defaultVersion') : null, v.id === target?.id ? t('search.suggested') : null].filter(Boolean).join(' · ')}
              </span>
            </DropdownMenuItem>
          ))}
          <DropdownMenuSeparator />
          <DropdownMenuItem disabled={!target} onSelect={() => target && onOverride(target.id)} data-testid="series-grab-override">
            <PencilLineIcon />
            {t('grabOverride.menu')}
          </DropdownMenuItem>
        </GrabSplitButton>
      </TableCell>
    </TableRow>
  )
}
