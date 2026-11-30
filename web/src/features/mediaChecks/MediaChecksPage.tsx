import { useState, type ReactNode } from 'react'
import { useQuery } from '@tanstack/react-query'
import { Link, useNavigate, useSearch } from '@tanstack/react-router'
import { cn } from 'cn'
import { useTranslation } from 'react-i18next'
import { mediaChecks, type MediaCheckBucket, type MediaCheckSeries, type PopularH264, type SeasonGap, type SeasonMix, type SeriesCodecMix } from '@/api/client'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select'
import { Skeleton } from '@/components/ui/skeleton'
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from '@/components/ui/table'
import { WantedTitle } from '@/features/wanted/wantedTable'
import { formatBytes } from '@/i18n'
import { codecLabel, episodeRanges, isSeriesMediaCheck, MIN_VOTES_CHOICES, SERIES_MEDIA_CHECKS, YEARS_CHOICES, type SeriesMediaCheck } from './mediaChecksModel'

const oddStyle = 'border-amber-600/30 bg-amber-500/15 text-amber-700 dark:border-amber-400/30 dark:text-amber-300'

/**
 * Series media checks: lists computed from the media info Sonarr or ffprobe gave each episode file. Seasons mixing
 * codecs or release groups, series whose seasons are in different codecs. Read-only: each line links to the series,
 * where the search replaces the odd files.
 */
export function SeriesMediaChecksPage() {
  const { t } = useTranslation()
  const search = useSearch({ strict: false }) as { check?: string }
  const navigate = useNavigate()
  const check: SeriesMediaCheck = isSeriesMediaCheck(search.check) ? search.check : 'seasonCodecs'

  return (
    <div className="flex flex-col gap-4">
      <div className="flex flex-wrap items-center gap-3">
        <h1 className="text-2xl font-semibold tracking-tight">{t('mediaChecks.seriesTitle')}</h1>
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
      </div>
      <p className="max-w-3xl text-sm text-muted-foreground">{t(`mediaChecks.hints.${check}`)}</p>
      {check === 'seasonCodecs' && <SeasonCodecs />}
      {check === 'seasonGroups' && <SeasonGroups />}
      {check === 'seriesCodecs' && <SeriesCodecs />}
      {check === 'seasonGaps' && <SeasonGaps />}
    </div>
  )
}

/** Film media checks: recent popular films still in H.264, each linking to its film page. */
export function FilmMediaChecksPage() {
  const { t } = useTranslation()
  return (
    <div className="flex flex-col gap-4">
      <h1 className="text-2xl font-semibold tracking-tight">{t('mediaChecks.filmsTitle')}</h1>
      <p className="max-w-3xl text-sm text-muted-foreground">{t('mediaChecks.hints.popularH264')}</p>
      <PopularFilms />
    </div>
  )
}

function SeasonCodecs() {
  const { t } = useTranslation()
  const query = useQuery({ queryKey: ['mediaChecks', 'seasonCodecs'], queryFn: mediaChecks.seasonCodecs })
  return (
    <CheckTable loading={query.isPending} count={query.data?.items.length} unprobed={query.data?.filesWithoutMediaInfo}>
      <SeasonMixTable items={query.data?.items ?? []} label={(b) => (b.value ? codecLabel(b.value) : t('mediaChecks.unknownGroup'))} />
    </CheckTable>
  )
}

function SeasonGroups() {
  const { t } = useTranslation()
  const query = useQuery({ queryKey: ['mediaChecks', 'seasonGroups'], queryFn: mediaChecks.seasonGroups })
  return (
    <CheckTable loading={query.isPending} count={query.data?.items.length}>
      <SeasonMixTable items={query.data?.items ?? []} label={(b) => b.value ?? t('mediaChecks.unknownGroup')} />
    </CheckTable>
  )
}

function SeriesCodecs() {
  const { t } = useTranslation()
  const query = useQuery({ queryKey: ['mediaChecks', 'seriesCodecs'], queryFn: mediaChecks.seriesCodecs })
  return (
    <CheckTable loading={query.isPending} count={query.data?.items.length} unprobed={query.data?.filesWithoutMediaInfo}>
      <Table data-testid="media-checks-table">
        <TableHeader>
          <TableRow>
            <TableHead>{t('mediaChecks.series')}</TableHead>
            <TableHead>{t('mediaChecks.seasons')}</TableHead>
          </TableRow>
        </TableHeader>
        <TableBody>
          {query.data?.items.map((item) => (
            <SeriesCodecRow key={item.series.versionId} item={item} />
          ))}
        </TableBody>
      </Table>
    </CheckTable>
  )
}

function SeasonGaps() {
  const { t } = useTranslation()
  const query = useQuery({ queryKey: ['mediaChecks', 'seasonGaps'], queryFn: mediaChecks.seasonGaps })
  return (
    <CheckTable loading={query.isPending} count={query.data?.items.length}>
      <Table data-testid="media-checks-table">
        <TableHeader>
          <TableRow>
            <TableHead>{t('mediaChecks.series')}</TableHead>
            <TableHead>{t('mediaChecks.season')}</TableHead>
            <TableHead>{t('mediaChecks.missing')}</TableHead>
            <TableHead>{t('mediaChecks.present')}</TableHead>
          </TableRow>
        </TableHeader>
        <TableBody>
          {query.data?.items.map((item) => (
            <SeasonGapRow key={`${item.series.versionId}-${item.seasonNumber}`} item={item} />
          ))}
        </TableBody>
      </Table>
    </CheckTable>
  )
}

/** The missing episodes with their title; an unmonitored one is greyed out, since no search looks for it on its own. */
function SeasonGapRow({ item }: { item: SeasonGap }) {
  const { t } = useTranslation()
  return (
    <TableRow data-testid={`media-checks-row-${item.series.versionId}-${item.seasonNumber}`}>
      <TableCell className="align-top">
        <SeriesLink series={item.series} />
      </TableCell>
      <TableCell className="align-top whitespace-nowrap tabular-nums">{t('mediaChecks.seasonLong', { number: item.seasonNumber })}</TableCell>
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
    </TableRow>
  )
}

/** Each season's main codec; the seasons in the series' less common codec stand out, a season mixing codecs says so. */
function SeriesCodecRow({ item }: { item: SeriesCodecMix }) {
  const { t } = useTranslation()
  const counts = new Map<string, number>()
  for (const season of item.seasons) counts.set(season.codecs[0].value ?? '', (counts.get(season.codecs[0].value ?? '') ?? 0) + 1)
  const main = [...counts.entries()].sort((a, b) => b[1] - a[1])[0][0]
  return (
    <TableRow data-testid={`media-checks-row-${item.series.versionId}`}>
      <TableCell className="align-top">
        <SeriesLink series={item.series} />
      </TableCell>
      <TableCell className="align-top">
        <div className="flex flex-wrap gap-1.5">
          {item.seasons.map((season) => {
            const [first, ...others] = season.codecs
            return (
              <Badge key={season.seasonNumber} variant="outline" className={cn('gap-1', first.value !== main && oddStyle)} title={season.codecs.map((c) => `${codecLabel(c.value ?? '')}: ${episodeRanges(c.episodes)}`).join('\n')}>
                <span className="font-semibold">{t('mediaChecks.seasonShort', { number: String(season.seasonNumber).padStart(2, '0') })}</span>
                {codecLabel(first.value ?? '')}
                {others.length > 0 && <span className="text-muted-foreground">{t('mediaChecks.alsoCodecs', { codecs: others.map((c) => codecLabel(c.value ?? '')).join(', ') })}</span>}
              </Badge>
            )
          })}
        </div>
      </TableCell>
    </TableRow>
  )
}

function SeasonMixTable({ items, label }: { items: SeasonMix[]; label: (bucket: MediaCheckBucket) => string }) {
  const { t } = useTranslation()
  return (
    <Table data-testid="media-checks-table">
      <TableHeader>
        <TableRow>
          <TableHead>{t('mediaChecks.series')}</TableHead>
          <TableHead>{t('mediaChecks.season')}</TableHead>
          <TableHead>{t('mediaChecks.split')}</TableHead>
        </TableRow>
      </TableHeader>
      <TableBody>
        {items.map((item) => (
          <TableRow key={`${item.series.versionId}-${item.seasonNumber}`} data-testid={`media-checks-row-${item.series.versionId}-${item.seasonNumber}`}>
            <TableCell className="align-top">
              <SeriesLink series={item.series} />
            </TableCell>
            <TableCell className="align-top whitespace-nowrap tabular-nums">{t('mediaChecks.seasonLong', { number: item.seasonNumber })}</TableCell>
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
          </TableRow>
        ))}
      </TableBody>
    </Table>
  )
}

function PopularFilms() {
  const { t } = useTranslation()
  const [minVotes, setMinVotes] = useState<number>(1000)
  const [years, setYears] = useState<number>(10)
  const query = useQuery({ queryKey: ['mediaChecks', 'popularH264', minVotes, years], queryFn: () => mediaChecks.popularH264(minVotes, years) })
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
              <TableHead>{t('mediaChecks.film')}</TableHead>
              <TableHead>{t('mediaChecks.version')}</TableHead>
              <TableHead>{t('mediaChecks.file')}</TableHead>
              <TableHead className="text-right">{t('mediaChecks.votes')}</TableHead>
            </TableRow>
          </TableHeader>
          <TableBody>
            {query.data?.items.map((item) => (
              <PopularRow key={item.versionId} item={item} />
            ))}
          </TableBody>
        </Table>
      </CheckTable>
    </>
  )
}

function PopularRow({ item }: { item: PopularH264 }) {
  const { t } = useTranslation()
  return (
    <TableRow data-testid={`media-checks-film-${item.versionId}`}>
      <TableCell className="align-top">
        <Link to="/movies/$movieId" params={{ movieId: String(item.movieId) }} className="flex items-center gap-3 underline-offset-4 hover:underline">
          <WantedTitle posterUrl={item.posterUrl} title={item.title} year={item.year} />
        </Link>
      </TableCell>
      <TableCell className="align-top">{item.versionName}</TableCell>
      <TableCell className="align-top">
        <div className="flex flex-wrap items-center gap-1.5">
          <Badge variant="outline" className={oddStyle}>
            {item.codec}
          </Badge>
          {item.quality && <Badge variant="outline">{item.quality}</Badge>}
          {item.releaseGroup && <span className="text-sm text-muted-foreground">{item.releaseGroup}</span>}
        </div>
        <span className="mt-1 block text-xs text-muted-foreground tabular-nums">{formatBytes(item.size)}</span>
      </TableCell>
      <TableCell className="align-top text-right tabular-nums whitespace-nowrap">
        {item.tmdbVotes.toLocaleString()}
        <span className="block text-xs text-muted-foreground">{t('mediaChecks.rating', { rating: item.tmdbRating.toFixed(1) })}</span>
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
      {count ? <div className="overflow-x-auto rounded-lg border">{children}</div> : null}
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
