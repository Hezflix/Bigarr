import { useRef, useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { cn } from 'cn'
import { PencilLineIcon, SearchIcon } from 'lucide-react'
import { useTranslation } from 'react-i18next'
import { queue, search, series as seriesApi, type Series, type SeriesRelease, type SeriesVersion } from '@/api/client'
import { ErrorAlert } from '@/components/ErrorAlert'
import { Badge } from '@/components/ui/badge'
import { Dialog, DialogContent, DialogDescription, DialogHeader, DialogTitle } from '@/components/ui/dialog'
import { DropdownMenuItem, DropdownMenuSeparator } from '@/components/ui/dropdown-menu'
import { SortableHead as SharedSortableHead } from '@/components/SortableHead'
import { Table, TableCell, TableRow } from '@/components/ui/table'
import type { GrabOverride } from '@/features/search/grabOverride'
import { grabObjections, languagesComparator, qualityComparator } from '@/features/search/grabRules'
import { FitCell } from '@/features/search/ReasonsDisplay'
import { ReleaseRows } from '@/features/search/ReleaseRows'
import { seriesWidths } from '@/features/search/releaseRowsModel'
import { ShowQueriesToggle, SearchQueriesPanel, useShowQueries } from '@/features/search/SearchQueriesPanel'
import {
  commonComparators,
  grabRequest,
  GrabSplitButton,
  IndexerErrors,
  IndexerSizePeersCells,
  isGrabbable,
  QualityLanguagesFormatsCells,
  ReleaseAgeCell,
  ReleaseTableHeader,
  ReleaseTitleCell,
  SearchForm,
  SearchSkeleton,
  SearchSummary,
  sortReleases,
  temporaryStyle,
  toastGrabbed,
  useReleaseSort,
  useSearchRun,
  VersionMenuItem,
} from '@/features/search/releaseTable'
import { versionFits } from '@/features/search/rejectionReasons'
import { PickBadges, pickedRowClass, PicksBanner, releaseKey, useFlashRow } from '@/features/search/releasePicks'

import { type PendingSeriesGrab, SeriesGrabDialog } from './SeriesGrabDialog'
import { OnDiskSize } from './OnDiskSize'
import { directGrabEpisodeIds, pickableEpisodes, prefillEpisodeIds, scopeSizes, type SeriesSearchScope } from './seriesGrabScope'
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
  const [showQueries, setShowQueries] = useShowQueries()
  const scopeKey = scope.kind === 'episode' ? `e${scope.episodeId}` : scope.kind === 'season' ? `s${scope.season}${scope.orderSeason ? 'o' : ''}` : 'all'
  // The dialog searches on opening, once the indexer list says which ones this tab left out.
  const searchRun = useSearchRun({
    keyPrefix: ['seriesSearch', series.id, scopeKey],
    fetch: (submitted) =>
      search.series(series.id, scope.kind === 'episode' ? { episodeId: scope.episodeId } : scope.kind === 'season' ? { season: scope.season, orderSeason: scope.orderSeason } : {}, {
        query: submitted?.text || undefined,
        includeQueries: showQueries,
        indexerIds: submitted?.ids,
      }),
    startOnReady: true,
  })
  const { submitted, query } = searchRun
  const [sort, onSort] = useReleaseSort<SortKey>()
  const [pending, setPending] = useState<PendingSeriesGrab | null>(null)
  // The dialog stays open after a grab: a grabbed row cannot be grabbed twice, the others can. What was picked comes
  // back with the results (picks), for this dialog's grabs and earlier ones.
  const [grabbed, setGrabbed] = useState<Map<string, { version: string; shadow: boolean }>>(new Map())
  const episodes = useQuery({ queryKey: ['seriesEpisodes', series.id], queryFn: () => seriesApi.episodes(series.id) })
  const files = useQuery({ queryKey: ['seriesFiles', series.id], queryFn: () => seriesApi.files(series.id) })
  const results = useRef<HTMLDivElement>(null)
  const [flash, setFlash] = useFlashRow(results)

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
      toastGrabbed(t, result, release.title, version)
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

  const data = query.data
  const releases = data ? sortReleases(data.releases, sort, comparators) : []
  const fitsOf = (release: SeriesRelease) => versionFits(release.versions, release.rejections.map((r) => r.reason), t('search.reasons.release'))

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

        <SearchForm
          run={searchRun}
          testIdPrefix="series-search"
          placeholder={t('seriesSearch.queryPlaceholder')}
          icon={<SearchIcon className={query.isFetching ? 'animate-pulse' : undefined} />}
          label={query.isFetching ? t('search.searching') : t('search.searchAgain')}
        >
          {data && (
            <SearchSummary
              releases={data.releases}
              indexersQueried={data.indexersQueried}
              versions={series.versions}
              matches={(r) => r.matchesSeries && r.episodes.length > 0}
            />
          )}
          <ShowQueriesToggle checked={showQueries} onChange={setShowQueries} testId="series-search-show-queries" />
        </SearchForm>

        {(query.isFetching || submitted === null) && !data && <SearchSkeleton />}

        <ErrorAlert error={query.error} fallback={t('search.failed')} />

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
                <ReleaseTableHeader
                  testIdPrefix="series-sort"
                  sort={sort}
                  onSort={onSort}
                  afterTitle={
                    <SortableHead column="episodes" sort={sort} onSort={onSort}>
                      {t('seriesSearch.episodes')}
                    </SortableHead>
                  }
                  beforeFit={
                    <>
                      <SortableHead column="quality" sort={sort} onSort={onSort}>
                        {t('search.quality')}
                      </SortableHead>
                      <SortableHead column="languages" sort={sort} onSort={onSort}>
                        {t('search.languages')}
                      </SortableHead>
                      <SortableHead column="score" sort={sort} onSort={onSort} title={t('search.scoreSort')}>
                        {t('search.formats')}
                      </SortableHead>
                    </>
                  }
                />
                <ReleaseRows items={releases} widths={seriesWidths} flash={flash} columns={11}>
                  {(release) => (
                    <ReleaseRow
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
                  )}
                </ReleaseRows>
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
      <ReleaseAgeCell publishDate={release.publishDate} exact={new Date(release.publishDate).toLocaleString()} />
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
            <VersionMenuItem
              key={v.id}
              name={v.name}
              decision={decisionFor(v.id)}
              isTarget={v.id === target?.id}
              note={[v.isDefault ? t('search.defaultVersion') : null, v.id === target?.id ? t('search.suggested') : null].filter(Boolean).join(' · ')}
              onSelect={() => onGrab(v.id)}
            />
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
