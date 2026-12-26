import { useMemo, useState, type ReactNode } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Link, useNavigate, useSearch } from '@tanstack/react-router'
import { cn } from 'cn'
import { ChevronDownIcon, LayersIcon } from 'lucide-react'
import { useTranslation } from 'react-i18next'
import type { ParseKeys } from 'i18next'
import { TableFrame } from '@/components/TableFrame'
import { PageHeader, PageTitle } from '@/components/PageHeader'
import { mediaChecks, series as seriesApi, type MediaCheckBucket, type MediaCheckSeries, type PopularH264, type SeasonGap, type SeasonMix, type SeriesCodecMix } from '@/api/client'
import { SortableHead } from '@/components/SortableHead'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select'
import { Skeleton } from '@/components/ui/skeleton'
import { Table, TableCell, TableHead, TableHeader, TableRow } from '@/components/ui/table'
import { AutomaticSearchButton, InteractiveSearchButton, InteractiveSearchIcon } from '@/features/search/SearchButtons'
import { SeasonAlignDialog } from '@/features/series/SeasonAlignDialog'
import { toastEpisodeSearch } from '@/features/series/useEpisodeAutomaticSearch'
import { WantedTitle } from '@/features/wanted/wantedTable'
import { episodeCode } from '@/lib/episodeCode'
import { formatBytes } from '@/i18n'
import { CheckRows } from './CheckRows'
import { popularKey, popularSize, seasonGapSize, seasonKey, seasonMixSize, seriesCodecKey, seriesCodecSize } from './checkRowsModel'
import {
  codecLabel,
  episodeRanges,
  isSeriesMediaCheck,
  mainCodec,
  MIN_VOTES_CHOICES,
  nextPopularSort,
  nextSeasonGapSort,
  nextSeasonMixSort,
  nextSeriesCodecSort,
  POPULAR_DEFAULT_SORT,
  type PopularSort,
  type PopularSortKey,
  type SeasonGapSortKey,
  type SeasonMixSortKey,
  type SeriesCodecSortKey,
  SERIES_MEDIA_CHECKS,
  type Sort,
  sortPopular,
  sortSeasonGaps,
  sortSeasonMixes,
  sortSeriesCodecs,
  YEARS_CHOICES,
  type SeriesMediaCheck,
} from './mediaChecksModel'
import { FilmSearchDialog, SeriesSearchLoader, type SeriesSearchAsk } from './mediaChecksSearch'
import { toastError } from '@/lib/toastError'

const oddStyle = 'border-amber-600/30 bg-amber-500/15 text-amber-700 dark:border-amber-400/30 dark:text-amber-300'

/**
 * Series media checks: lists computed from the episode files and their media info (Sonarr's or ffprobe's). Seasons
 * mixing codecs or release groups, series whose seasons are in different codecs, seasons missing an episode. Each line
 * links to the series and has its searches: interactive for the codecs (season, or episode by episode), "Align season"
 * for the groups, automatic and interactive for the missing episodes.
 */
export function SeriesMediaChecksPage() {
  const { t } = useTranslation()
  const search = useSearch({ strict: false }) as { check?: string }
  const navigate = useNavigate()
  const check: SeriesMediaCheck = isSeriesMediaCheck(search.check) ? search.check : 'seasonCodecs'

  return (
    <div className="flex flex-col gap-4">
      <PageHeader title={t('mediaChecks.seriesTitle')}>
        <div className="flex flex-wrap rounded-md border p-0.5" role="tablist" aria-label={t('mediaChecks.seriesTitle')}>
          {SERIES_MEDIA_CHECKS.map((value) => (
            <Button
              key={value}
              type="button"
              role="tab"
              aria-selected={check === value}
              variant={check === value ? 'secondary' : 'ghost'}
              size="sm"
              onClick={() => void navigate({ to: '/series/media-checks', search: { check: value }, replace: true })}
              data-testid={`media-checks-tab-${value}`}
            >
              {t(`mediaChecks.tabs.${value}`)}
            </Button>
          ))}
        </div>
      </PageHeader>
      <p className="max-w-3xl text-sm text-muted-foreground">{t(`mediaChecks.hints.${check}`)}</p>
      {check === 'seasonCodecs' && <SeasonCodecs />}
      {check === 'seasonGroups' && <SeasonGroups />}
      {check === 'seriesCodecs' && <SeriesCodecs />}
      {check === 'seasonGaps' && <SeasonGaps />}
    </div>
  )
}

/** Film media checks: recent popular films still in H.264, each linking to its film page, with its interactive search. */
export function FilmMediaChecksPage() {
  const { t } = useTranslation()
  return (
    <div className="flex flex-col gap-4">
      <PageTitle>{t('mediaChecks.filmsTitle')}</PageTitle>
      <p className="max-w-3xl text-sm text-muted-foreground">{t('mediaChecks.hints.popularH264')}</p>
      <PopularFilms />
    </div>
  )
}

/** The series' interactive search dialog a row asked for, and the setter the rows call. */
function useSeriesSearchAsk(): [ReactNode, (ask: SeriesSearchAsk) => void] {
  const [ask, setAsk] = useState<SeriesSearchAsk | null>(null)
  const dialog = ask ? <SeriesSearchLoader ask={ask} onClose={() => setAsk(null)} /> : null
  return [dialog, setAsk]
}

function SeasonCodecs() {
  const query = useQuery({ queryKey: ['mediaChecks', 'seasonCodecs'], queryFn: mediaChecks.seasonCodecs })
  return (
    <CheckTable loading={query.isPending} count={query.data?.items.length} unprobed={query.data?.filesWithoutMediaInfo}>
      <SeasonMixTable items={query.data?.items ?? []} mode="codec" />
    </CheckTable>
  )
}

function SeasonGroups() {
  const query = useQuery({ queryKey: ['mediaChecks', 'seasonGroups'], queryFn: mediaChecks.seasonGroups })
  return (
    <CheckTable loading={query.isPending} count={query.data?.items.length}>
      <SeasonMixTable items={query.data?.items ?? []} mode="group" />
    </CheckTable>
  )
}

const SERIES_CODEC_COLUMNS: readonly SortColumn<SeriesCodecSortKey>[] = [
  { key: 'series', label: 'mediaChecks.series' },
  { key: 'seasons', label: 'mediaChecks.seasons' },
]

function SeriesCodecs() {
  const { t } = useTranslation()
  const query = useQuery({ queryKey: ['mediaChecks', 'seriesCodecs'], queryFn: mediaChecks.seriesCodecs })
  const [dialog, ask] = useSeriesSearchAsk()
  const [sort, setSort] = useState<Sort<SeriesCodecSortKey> | null>(null)
  const sorted = useMemo(() => sortSeriesCodecs(query.data?.items ?? [], sort), [query.data, sort])
  return (
    <CheckTable loading={query.isPending} count={query.data?.items.length} unprobed={query.data?.filesWithoutMediaInfo}>
      <Table data-testid="media-checks-table">
        <TableHeader>
          <TableRow>
            <SortHeads columns={SERIES_CODEC_COLUMNS} sort={sort} onSort={(k) => setSort((s) => nextSeriesCodecSort(s, k))} />
            <TableHead className="w-0 text-right">{t('mediaChecks.actions')}</TableHead>
          </TableRow>
        </TableHeader>
        <CheckRows items={sorted} rowKey={seriesCodecKey} size={seriesCodecSize} columns={SERIES_CODEC_COLUMNS.length + 1}>
          {(item) => <SeriesCodecRow item={item} onSearch={ask} />}
        </CheckRows>
      </Table>
      {dialog}
    </CheckTable>
  )
}

const SEASON_GAP_COLUMNS: readonly SortColumn<SeasonGapSortKey>[] = [
  { key: 'series', label: 'mediaChecks.series' },
  { key: 'season', label: 'mediaChecks.season' },
  { key: 'missing', label: 'mediaChecks.missing' },
  { key: 'present', label: 'mediaChecks.present' },
]

function SeasonGaps() {
  const { t } = useTranslation()
  const query = useQuery({ queryKey: ['mediaChecks', 'seasonGaps'], queryFn: mediaChecks.seasonGaps })
  const [dialog, ask] = useSeriesSearchAsk()
  const [sort, setSort] = useState<Sort<SeasonGapSortKey> | null>(null)
  const sorted = useMemo(() => sortSeasonGaps(query.data?.items ?? [], sort), [query.data, sort])
  return (
    <CheckTable loading={query.isPending} count={query.data?.items.length}>
      <Table data-testid="media-checks-table">
        <TableHeader>
          <TableRow>
            <SortHeads columns={SEASON_GAP_COLUMNS} sort={sort} onSort={(k) => setSort((s) => nextSeasonGapSort(s, k))} />
            <TableHead className="w-0 text-right">{t('mediaChecks.actions')}</TableHead>
          </TableRow>
        </TableHeader>
        <CheckRows items={sorted} rowKey={seasonKey} size={seasonGapSize} columns={SEASON_GAP_COLUMNS.length + 1}>
          {(item) => <SeasonGapRow item={item} onSearch={ask} />}
        </CheckRows>
      </Table>
      {dialog}
    </CheckTable>
  )
}

/**
 * The missing episodes with their title; an unmonitored one is greyed out, since no search looks for it on its own.
 * "Search" runs the automatic search of every missing episode of the row now, monitored or not; the interactive
 * search opens on the season.
 */
function SeasonGapRow({ item, onSearch }: { item: SeasonGap; onSearch: (ask: SeriesSearchAsk) => void }) {
  const { t } = useTranslation()
  const queryClient = useQueryClient()
  const season = t('mediaChecks.seasonLong', { number: item.seasonNumber })
  const search = useMutation({
    mutationFn: () => seriesApi.searchEpisodes(item.series.seriesId, item.series.versionId, item.missing.map((e) => e.episodeId)),
    onSuccess: (result) => {
      toastEpisodeSearch(t, [result])
      void queryClient.invalidateQueries({ queryKey: ['queue'] })
    },
    onError: (e) => toastError(e, t('search.failed')),
  })
  return (
    <TableRow data-testid={`media-checks-row-${item.series.versionId}-${item.seasonNumber}`}>
      <TableCell className="align-top">
        <SeriesLink series={item.series} />
      </TableCell>
      <TableCell className="align-top whitespace-nowrap tabular-nums">{season}</TableCell>
      <TableCell className="align-top">
        <ul className="flex flex-col gap-1">
          {item.missing.map((episode) => (
            <li key={episode.episodeId} className="flex flex-wrap items-baseline gap-2 text-sm">
              <Badge variant="outline" className={cn('tabular-nums', episode.monitored && oddStyle)}>
                {episodeRanges([episode.episodeNumber])}
              </Badge>
              <span className={cn(!episode.monitored && 'text-muted-foreground')}>{episode.title}</span>
              {!episode.monitored && <span className="text-xs text-muted-foreground">{t('mediaChecks.unmonitored')}</span>}
            </li>
          ))}
        </ul>
      </TableCell>
      <TableCell className="align-top text-sm tabular-nums">{episodeRanges(item.present)}</TableCell>
      <TableCell className="align-top">
        <div className="flex justify-end gap-1">
          <AutomaticSearchButton
            iconOnly
            target={t('mediaChecks.missingTarget', { count: item.missing.length, season, series: item.series.title })}
            hint={t('mediaChecks.searchMissingHint', { count: item.missing.length })}
            onClick={() => search.mutate()}
            pending={search.isPending}
            data-testid="media-checks-search-missing"
          />
          <InteractiveSearchButton
            iconOnly
            target={`${item.series.title} · ${season}`}
            onClick={() => onSearch({ seriesId: item.series.seriesId, scope: { kind: 'season', season: item.seasonNumber, label: season, orderSeason: item.series.orderSeasons } })}
            data-testid="media-checks-interactive"
          />
        </div>
      </TableCell>
    </TableRow>
  )
}

/**
 * Each season's main codec; the seasons in the series' less common codec stand out, a season mixing codecs says so.
 * A season's chip opens its interactive search; unfolding the row lists every episode, each with its own.
 */
function SeriesCodecRow({ item, onSearch }: { item: SeriesCodecMix; onSearch: (ask: SeriesSearchAsk) => void }) {
  const { t } = useTranslation()
  const [open, setOpen] = useState(false)
  const main = mainCodec(item.seasons)
  const searchSeason = (seasonNumber: number) => {
    const label = t('mediaChecks.seasonLong', { number: seasonNumber })
    onSearch({ seriesId: item.series.seriesId, scope: { kind: 'season', season: seasonNumber, label, orderSeason: item.series.orderSeasons } })
  }
  return (
    <>
      <TableRow data-testid={`media-checks-row-${item.series.versionId}`} className={cn(open && 'border-b-0')}>
        <TableCell className="align-top">
          <SeriesLink series={item.series} />
        </TableCell>
        <TableCell className="align-top">
          <div className="flex flex-wrap gap-1.5">
            {item.seasons.map((season) => {
              const [first, ...others] = season.codecs
              return (
                <button
                  key={season.seasonNumber}
                  type="button"
                  onClick={() => searchSeason(season.seasonNumber)}
                  className={cn(
                    'inline-flex items-center gap-1 rounded-md border px-2 py-0.5 text-xs transition-colors hover:bg-accent focus-visible:ring-2 focus-visible:ring-ring focus-visible:outline-none',
                    first.value !== main && oddStyle,
                  )}
                  title={season.codecs.map((c) => `${codecLabel(c.value ?? '')}: ${episodeRanges(c.episodes)}`).join('\n')}
                  aria-label={t('mediaChecks.searchSeasonNamed', { season: t('mediaChecks.seasonLong', { number: season.seasonNumber }) })}
                  data-testid="media-checks-season-chip"
                >
                  <InteractiveSearchIcon className="size-3" aria-hidden="true" />
                  <span className="font-semibold">{t('mediaChecks.seasonShort', { number: String(season.seasonNumber).padStart(2, '0') })}</span>
                  {codecLabel(first.value ?? '')}
                  {others.length > 0 && <span className="text-muted-foreground">{t('mediaChecks.alsoCodecs', { codecs: others.map((c) => codecLabel(c.value ?? '')).join(', ') })}</span>}
                </button>
              )
            })}
          </div>
        </TableCell>
        <TableCell className="align-top">
          <div className="flex justify-end">
            <ExpandButton open={open} onToggle={() => setOpen((o) => !o)} />
          </div>
        </TableCell>
      </TableRow>
      {open && (
        <TableRow data-testid={`media-checks-episodes-${item.series.versionId}`}>
          <TableCell colSpan={3} className="bg-muted/30">
            <p className="mb-2 text-xs text-muted-foreground">{t('mediaChecks.episodesHint')}</p>
            <div className="flex flex-col gap-2">
              {item.seasons.map((season) => (
                <div key={season.seasonNumber} className="flex flex-wrap items-center gap-1.5">
                  <span className="w-20 shrink-0 text-xs font-medium tabular-nums">{t('mediaChecks.seasonLong', { number: season.seasonNumber })}</span>
                  <InteractiveSearchButton
                    size="sm"
                    className="h-6 px-2 text-xs"
                    label={t('mediaChecks.searchSeason')}
                    hint={t('mediaChecks.searchSeasonHint')}
                    onClick={() => searchSeason(season.seasonNumber)}
                    data-testid="media-checks-season-search"
                  />
                  <EpisodeChips
                    seasonNumber={season.seasonNumber}
                    buckets={season.codecs}
                    main={main}
                    onSearch={(scope) => onSearch({ seriesId: item.series.seriesId, scope })}
                  />
                </div>
              ))}
            </div>
          </TableCell>
        </TableRow>
      )}
    </>
  )
}

/**
 * Codecs or groups of a season, the main one first. The codec rows open the season's interactive search, and unfold to
 * every episode with its codec and its own interactive search; the group rows open "Align season".
 */
const SEASON_MIX_COLUMNS: readonly SortColumn<SeasonMixSortKey>[] = [
  { key: 'series', label: 'mediaChecks.series' },
  { key: 'season', label: 'mediaChecks.season' },
  { key: 'split', label: 'mediaChecks.split' },
]

function SeasonMixTable({ items, mode }: { items: SeasonMix[]; mode: 'codec' | 'group' }) {
  const { t } = useTranslation()
  const [dialog, ask] = useSeriesSearchAsk()
  const [sort, setSort] = useState<Sort<SeasonMixSortKey> | null>(null)
  const sorted = useMemo(() => sortSeasonMixes(items, sort), [items, sort])
  return (
    <>
      <Table data-testid="media-checks-table">
        <TableHeader>
          <TableRow>
            <SortHeads columns={SEASON_MIX_COLUMNS} sort={sort} onSort={(k) => setSort((s) => nextSeasonMixSort(s, k))} />
            <TableHead className="w-0 text-right">{t('mediaChecks.actions')}</TableHead>
          </TableRow>
        </TableHeader>
        <CheckRows items={sorted} rowKey={seasonKey} size={seasonMixSize} columns={SEASON_MIX_COLUMNS.length + 1}>
          {(item) => <SeasonMixRow item={item} mode={mode} onSearch={ask} />}
        </CheckRows>
      </Table>
      {dialog}
    </>
  )
}

function SeasonMixRow({ item, mode, onSearch }: { item: SeasonMix; mode: 'codec' | 'group'; onSearch: (ask: SeriesSearchAsk) => void }) {
  const { t } = useTranslation()
  const queryClient = useQueryClient()
  const [open, setOpen] = useState(false)
  const [aligning, setAligning] = useState(false)
  const season = t('mediaChecks.seasonLong', { number: item.seasonNumber })
  const label = (bucket: MediaCheckBucket) => (bucket.value === null ? t('mediaChecks.unknownGroup') : mode === 'codec' ? codecLabel(bucket.value) : bucket.value)
  return (
    <>
      <TableRow data-testid={`media-checks-row-${item.series.versionId}-${item.seasonNumber}`} className={cn(open && 'border-b-0')}>
        <TableCell className="align-top">
          <SeriesLink series={item.series} />
        </TableCell>
        <TableCell className="align-top whitespace-nowrap tabular-nums">{season}</TableCell>
        <TableCell className="align-top">
          <ul className="flex flex-col gap-1">
            {item.buckets.map((bucket, index) => (
              <li key={bucket.value ?? ''} className="flex flex-wrap items-baseline gap-2 text-sm">
                <Badge variant="outline" className={cn(index > 0 && bucket.value !== null && oddStyle)}>
                  {label(bucket)}
                </Badge>
                <span className="text-muted-foreground tabular-nums">{t('mediaChecks.files', { count: bucket.files })}</span>
                <span className="tabular-nums">{episodeRanges(bucket.episodes)}</span>
              </li>
            ))}
          </ul>
        </TableCell>
        <TableCell className="align-top">
          <div className="flex justify-end gap-1">
            {mode === 'group' ? (
              <Button type="button" variant="outline" size="sm" onClick={() => setAligning(true)} data-testid="media-checks-align">
                <LayersIcon aria-hidden="true" />
                {t('mediaChecks.align')}
              </Button>
            ) : (
              <>
                <InteractiveSearchButton
                  size="sm"
                  label={t('mediaChecks.searchSeason')}
                  hint={t('mediaChecks.searchSeasonHint')}
                  onClick={() => onSearch({ seriesId: item.series.seriesId, scope: { kind: 'season', season: item.seasonNumber, label: season, orderSeason: item.series.orderSeasons } })}
                  data-testid="media-checks-interactive"
                />
                <ExpandButton open={open} onToggle={() => setOpen((o) => !o)} />
              </>
            )}
          </div>
        </TableCell>
      </TableRow>
      {open && (
        <TableRow data-testid={`media-checks-episodes-${item.series.versionId}-${item.seasonNumber}`}>
          <TableCell colSpan={4} className="bg-muted/30">
            <p className="mb-2 text-xs text-muted-foreground">{t('mediaChecks.episodesHint')}</p>
            <EpisodeChips
              seasonNumber={item.seasonNumber}
              buckets={item.buckets}
              main={item.buckets[0]?.value ?? ''}
              onSearch={(scope) => onSearch({ seriesId: item.series.seriesId, scope })}
            />
          </TableCell>
        </TableRow>
      )}
      {aligning && (
        <SeasonAlignDialog
          seriesId={item.series.seriesId}
          versionId={item.series.versionId}
          versionName={item.series.versionName}
          seasonNumber={item.seasonNumber}
          seasonName={`${item.series.title} · ${season}`}
          open
          onOpenChange={(next) => !next && setAligning(false)}
          onDone={() => void queryClient.invalidateQueries({ queryKey: ['mediaChecks'] })}
        />
      )}
    </>
  )
}

/** Every episode of the buckets in episode order, with its codec; the odd ones stand out. Each opens its own interactive search. */
function EpisodeChips({
  seasonNumber,
  buckets,
  main,
  onSearch,
}: {
  seasonNumber: number
  buckets: MediaCheckBucket[]
  main: string
  onSearch: (scope: { kind: 'episode'; episodeId: number; label: string }) => void
}) {
  const { t } = useTranslation()
  const episodes = buckets
    .flatMap((b) => b.episodes.map((number, i) => ({ number, id: b.episodeIds[i], codec: b.value ?? '' })))
    .filter((e) => e.id !== undefined)
    .sort((a, b) => a.number - b.number)
  return (
    <div className="flex flex-wrap gap-1.5">
      {episodes.map((e) => {
        const code = episodeCode(seasonNumber, e.number)
        return (
          <button
            key={e.id}
            type="button"
            onClick={() => onSearch({ kind: 'episode', episodeId: e.id, label: code })}
            className={cn(
              'inline-flex items-center gap-1 rounded-md border bg-background px-2 py-0.5 text-xs tabular-nums transition-colors hover:bg-accent focus-visible:ring-2 focus-visible:ring-ring focus-visible:outline-none',
              e.codec !== main && oddStyle,
            )}
            aria-label={t('mediaChecks.searchEpisodeNamed', { episode: code })}
            data-testid="media-checks-episode-chip"
          >
            <InteractiveSearchIcon className="size-3" aria-hidden="true" />
            <span className="font-medium">{code.slice(-3)}</span>
            {codecLabel(e.codec)}
          </button>
        )
      })}
    </div>
  )
}

function ExpandButton({ open, onToggle }: { open: boolean; onToggle: () => void }) {
  const { t } = useTranslation()
  return (
    <Button type="button" variant="ghost" size="icon" className="size-7" onClick={onToggle} aria-expanded={open} aria-label={t(open ? 'mediaChecks.hideEpisodes' : 'mediaChecks.showEpisodes')} data-testid="media-checks-expand">
      <ChevronDownIcon className={cn('transition-transform', open && 'rotate-180')} aria-hidden="true" />
    </Button>
  )
}

/** A sortable column: its sort key, its header, and whether it holds numbers (against the right edge). */
type SortColumn<K extends string> = { key: K; label: ParseKeys; right?: boolean }

/** A table's sortable headers, in order. */
function SortHeads<K extends string>({ columns, sort, onSort }: { columns: readonly SortColumn<K>[]; sort: Sort<K> | null; onSort: (key: K) => void }) {
  const { t } = useTranslation()
  return columns.map(({ key, label, right }) => (
    <SortableHead key={key} column={key} sort={sort} onSort={onSort} className={right ? 'text-right' : undefined} title={t('mediaChecks.sortBy', { column: t(label) })} testIdPrefix="media-checks-sort">
      {t(label)}
    </SortableHead>
  ))
}

/** The popular films table's sortable columns, in order. */
const POPULAR_COLUMNS: readonly SortColumn<PopularSortKey>[] = [
  { key: 'title', label: 'mediaChecks.film' },
  { key: 'version', label: 'mediaChecks.version' },
  { key: 'codec', label: 'mediaChecks.codec' },
  { key: 'quality', label: 'mediaChecks.quality' },
  { key: 'group', label: 'mediaChecks.group' },
  { key: 'size', label: 'mediaChecks.size', right: true },
  { key: 'votes', label: 'mediaChecks.votes', right: true },
  { key: 'rating', label: 'mediaChecks.tmdbRating', right: true },
]

function PopularFilms() {
  const { t } = useTranslation()
  const [minVotes, setMinVotes] = useState<number>(1000)
  const [years, setYears] = useState<number>(10)
  const query = useQuery({ queryKey: ['mediaChecks', 'popularH264', minVotes, years], queryFn: () => mediaChecks.popularH264(minVotes, years) })
  const [sort, setSort] = useState<PopularSort>(POPULAR_DEFAULT_SORT)
  const sorted = useMemo(() => sortPopular(query.data?.items ?? [], sort), [query.data, sort])
  return (
    <>
      <div className="flex flex-wrap items-center gap-2" data-testid="media-checks-popular-options">
        <NumberSelect label={t('mediaChecks.minVotes')} value={minVotes} onChange={setMinVotes} options={MIN_VOTES_CHOICES} format={(n) => n.toLocaleString()} />
        <NumberSelect label={t('mediaChecks.released')} value={years} onChange={setYears} options={YEARS_CHOICES} format={(n) => t('mediaChecks.lastYears', { count: n })} />
      </div>
      <CheckTable loading={query.isPending} count={query.data?.items.length}>
        <Table data-testid="media-checks-table">
          <TableHeader>
            <TableRow>
              <SortHeads columns={POPULAR_COLUMNS} sort={sort} onSort={(k) => setSort((s) => nextPopularSort(s, k))} />
              <TableHead className="w-0 text-right">{t('mediaChecks.actions')}</TableHead>
            </TableRow>
          </TableHeader>
          <CheckRows items={sorted} rowKey={popularKey} size={popularSize} columns={POPULAR_COLUMNS.length + 1}>
            {(item) => <PopularRow item={item} />}
          </CheckRows>
        </Table>
      </CheckTable>
    </>
  )
}

function PopularRow({ item }: { item: PopularH264 }) {
  const [searching, setSearching] = useState(false)
  return (
    <TableRow data-testid={`media-checks-film-${item.versionId}`}>
      <TableCell className="align-top">
        <Link to="/movies/$movieId" params={{ movieId: String(item.movieId) }} className="flex items-center gap-3 underline-offset-4 hover:underline">
          <WantedTitle posterUrl={item.posterUrl} title={item.title} year={item.year} />
        </Link>
      </TableCell>
      <TableCell className="align-top">{item.versionName}</TableCell>
      <TableCell className="align-top">
        <Badge variant="outline" className={oddStyle}>
          {item.codec}
        </Badge>
      </TableCell>
      <TableCell className="align-top">{item.quality && <Badge variant="outline">{item.quality}</Badge>}</TableCell>
      <TableCell className="align-top text-muted-foreground">{item.releaseGroup}</TableCell>
      <TableCell className="align-top text-right tabular-nums whitespace-nowrap">{formatBytes(item.size)}</TableCell>
      <TableCell className="align-top text-right tabular-nums whitespace-nowrap">{item.tmdbVotes.toLocaleString()}</TableCell>
      <TableCell className="align-top text-right tabular-nums">{item.tmdbRating.toFixed(1)}</TableCell>
      <TableCell className="align-top">
        <div className="flex justify-end">
          <InteractiveSearchButton iconOnly target={item.title} onClick={() => setSearching(true)} data-testid="media-checks-film-interactive" />
        </div>
        {searching && <FilmSearchDialog movieId={item.movieId} title={item.title} onClose={() => setSearching(false)} />}
      </TableCell>
    </TableRow>
  )
}

function SeriesLink({ series }: { series: MediaCheckSeries }) {
  return (
    <Link to="/series/$seriesId" params={{ seriesId: String(series.seriesId) }} className="flex items-center gap-3 underline-offset-4 hover:underline">
      <WantedTitle posterUrl={series.posterUrl} title={series.title} year={series.year} />
      <span className="text-xs text-muted-foreground">{series.versionName}</span>
    </Link>
  )
}

/** Loading, empty, or the count, the note about files not read yet, and the table. */
function CheckTable({ loading, count, unprobed, children }: { loading: boolean; count: number | undefined; unprobed?: number; children: ReactNode }) {
  const { t } = useTranslation()
  if (loading) {
    return (
      <div className="flex flex-col gap-2">
        <Skeleton className="h-8 w-full" />
        <Skeleton className="h-8 w-full" />
      </div>
    )
  }

  return (
    <>
      <p className="text-sm text-muted-foreground" data-testid="media-checks-count">
        {count ? t('mediaChecks.count', { count }) : t('mediaChecks.empty')}
        {unprobed ? ` ${t('mediaChecks.unprobed', { count: unprobed })}` : null}
      </p>
      {count ? <TableFrame>{children}</TableFrame> : null}
    </>
  )
}

function NumberSelect({ label, value, onChange, options, format }: { label: string; value: number; onChange: (value: number) => void; options: readonly number[]; format: (value: number) => string }) {
  return (
    <Select value={String(value)} onValueChange={(v) => onChange(Number(v))}>
      <SelectTrigger size="sm" aria-label={label} className="min-w-40">
        <span className="text-muted-foreground">{label}:</span>
        <SelectValue />
      </SelectTrigger>
      <SelectContent>
        {options.map((option) => (
          <SelectItem key={option} value={String(option)}>
            {format(option)}
          </SelectItem>
        ))}
      </SelectContent>
    </Select>
  )
}
