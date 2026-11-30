import type { ReactNode } from 'react'
import { ClapperboardIcon, TvIcon } from 'lucide-react'
import { useTranslation } from 'react-i18next'
import type { FilmFileStep, SeriesFilmFileInfo, SeriesFilmReviewRow } from '@/api/client'
import { Badge } from '@/components/ui/badge'
import { formatBytes, formatDate } from '@/i18n'
import { cn } from '@/lib/utils'
import { channelLayout } from './episodeColumns'

/** Which file stays when the special and the film both have one. */
export type Keep = 'film' | 'special'

/** The plan linking runs for the chosen side: the special's file only when that choice exists. */
export function planFor(row: SeriesFilmReviewRow, keep: Keep): FilmFileStep[] {
  return keep === 'special' && row.keepSpecialPlan ? row.keepSpecialPlan : row.plan
}

function resolution(file: SeriesFilmFileInfo): string | null {
  return file.width && file.height ? `${file.width}×${file.height}` : null
}

function audio(file: SeriesFilmFileInfo): string | null {
  return [file.audioCodec, channelLayout(file.audioChannels)].filter(Boolean).join(' ') || null
}

/** "Bluray-1080p · 1920×1080 · HEVC · 4.2 GB · GRP": what tells two files apart at a glance. */
export function fileSummary(file: SeriesFilmFileInfo): string {
  return [file.quality, resolution(file), file.videoCodec?.toUpperCase(), file.dynamicRange, formatBytes(file.size), file.releaseGroup].filter(Boolean).join(' · ')
}

/**
 * One line per side. When both have a file, each line is a radio: the one kept. In the table the lines are cut to
 * one line each; on a card (`wrap`) they wrap, so nothing is hidden on a phone.
 */
export function FilesCell({ row, keep, onKeep, wrap = false }: { row: SeriesFilmReviewRow; keep: Keep; onKeep: (keep: Keep) => void; wrap?: boolean }) {
  const { t } = useTranslation()
  const special = row.specialFiles[0]
  const specialText = special
    ? `${special.isFilmLink ? t('specialsFilms.facts.isFilmLink') : fileSummary(special)}${row.specialFiles.length > 1 ? ` ${t('specialsFilms.moreVersions', { count: row.specialFiles.length - 1 })}` : ''}`
    : t('specialsFilms.noFile')
  const filmText = row.filmFile ? fileSummary(row.filmFile) : t('specialsFilms.noFile')
  const choice = row.keepSpecialPlan !== null
  const name = `keep-${wrap ? 'card' : 'row'}-${row.episodeId}`
  return (
    <span className="flex flex-col gap-0.5 text-xs" data-testid="specials-films-files">
      <FileLine side="special" text={specialText} empty={!special} choice={choice} kept={keep === 'special'} name={name} wrap={wrap} onKeep={onKeep} />
      <FileLine side="film" text={filmText} empty={!row.filmFile} choice={choice} kept={keep === 'film'} name={name} wrap={wrap} onKeep={onKeep} />
    </span>
  )
}

function FileLine({
  side,
  text,
  empty,
  choice,
  kept,
  name,
  wrap,
  onKeep,
}: {
  side: Keep
  text: string
  empty: boolean
  choice: boolean
  kept: boolean
  name: string
  wrap: boolean
  onKeep: (keep: Keep) => void
}) {
  const { t } = useTranslation()
  const fit = wrap ? 'min-w-0 break-words' : 'truncate'
  const align = wrap ? 'items-start' : 'items-center'
  const nudge = wrap ? 'mt-0.5' : undefined
  const Icon = side === 'film' ? ClapperboardIcon : TvIcon
  const label = t(`specialsFilms.side.${side}`)
  if (!choice) {
    return (
      <span className={cn('flex gap-1.5', align, empty && 'text-muted-foreground')}>
        <Icon className={cn('size-3.5 shrink-0 text-muted-foreground', nudge)} aria-label={label} />
        <span className={fit}>{text}</span>
      </span>
    )
  }
  return (
    <label className={cn('flex cursor-pointer gap-1.5', align)} title={t('specialsFilms.keep.choose')} data-keep={side}>
      <input type="radio" name={name} checked={kept} onChange={() => onKeep(side)} aria-label={t(`specialsFilms.keep.${side}`)} className={cn('size-3 shrink-0 accent-primary', nudge)} />
      <Icon className={cn('size-3.5 shrink-0 text-muted-foreground', nudge)} aria-label={label} />
      <span className={cn(fit, !kept && 'text-muted-foreground line-through')}>{text}</span>
    </label>
  )
}

/** Both sides in full, side by side: what each file is and where it sits, to choose which one stays. */
export function FileCompare({ row, keep, onKeep }: { row: SeriesFilmReviewRow; keep: Keep; onKeep: (keep: Keep) => void }) {
  const { t } = useTranslation()
  const choice = row.keepSpecialPlan !== null
  return (
    <div className="grid gap-2 sm:grid-cols-2" data-testid="specials-films-compare">
      <Side
        name={`keep-${row.episodeId}`}
        icon={<TvIcon className="size-4" />}
        title={t('specialsFilms.side.special')}
        subtitle={`${row.seriesTitle} ${row.label}`}
        files={row.specialFiles}
        state={choice ? (keep === 'special' ? 'kept' : 'recycled') : null}
        onPick={choice ? () => onKeep('special') : undefined}
      />
      <Side
        name={`keep-${row.episodeId}`}
        icon={<ClapperboardIcon className="size-4" />}
        title={t('specialsFilms.side.film')}
        subtitle={row.filmTitle ? (row.filmYear ? `${row.filmTitle} (${row.filmYear})` : row.filmTitle) : `TMDB ${row.tmdbId ?? '—'}`}
        files={row.filmFile ? [row.filmFile] : []}
        state={choice ? (keep === 'film' ? 'kept' : 'recycled') : null}
        onPick={choice ? () => onKeep('film') : undefined}
      />
    </div>
  )
}

function Side({
  name,
  icon,
  title,
  subtitle,
  files,
  state,
  onPick,
}: {
  name: string
  icon: ReactNode
  title: string
  subtitle: string
  files: SeriesFilmFileInfo[]
  state: 'kept' | 'recycled' | null
  onPick?: () => void
}) {
  const { t } = useTranslation()
  const heading = (
    <>
      {icon}
      {title}
      {state && (
        <Badge variant={state === 'kept' ? 'secondary' : 'outline'} className={cn('ml-auto', state === 'recycled' && 'text-muted-foreground')}>
          {t(`specialsFilms.keep.${state}`)}
        </Badge>
      )}
    </>
  )
  return (
    <div className={cn('flex min-w-0 flex-col gap-0.5 rounded-md border p-2.5', state === 'kept' && 'border-primary ring-1 ring-primary', state === 'recycled' && 'opacity-80')} data-side-state={state ?? undefined}>
      {onPick ? (
        <label className="flex cursor-pointer flex-wrap items-center gap-1.5 text-sm font-medium">
          <input type="radio" name={name} checked={state === 'kept'} onChange={onPick} className="size-3.5 accent-primary" />
          {heading}
        </label>
      ) : (
        <span className="flex flex-wrap items-center gap-1.5 text-sm font-medium">{heading}</span>
      )}
      <span className="block truncate text-xs text-muted-foreground">{subtitle}</span>
      {files.length === 0 ? <span className="block pt-1 text-xs text-muted-foreground">{t('specialsFilms.noFile')}</span> : files.map((f) => <Facts key={f.path} file={f} />)}
    </div>
  )
}

function Facts({ file }: { file: SeriesFilmFileInfo }) {
  const { t } = useTranslation()
  const rows: [string, string | null][] = [
    [t('specialsFilms.facts.version'), file.version],
    [t('specialsFilms.facts.quality'), file.quality],
    [t('specialsFilms.facts.resolution'), resolution(file)],
    [t('specialsFilms.facts.video'), [file.videoCodec?.toUpperCase(), file.dynamicRange].filter(Boolean).join(' · ') || null],
    [t('specialsFilms.facts.audio'), audio(file)],
    [t('specialsFilms.facts.languages'), file.languages.filter((l) => l !== 'Unknown').join(', ') || null],
    [t('specialsFilms.facts.group'), file.releaseGroup],
    [t('specialsFilms.facts.runtime'), file.runTimeMinutes ? t('seriesFilms.minutes', { count: file.runTimeMinutes }) : null],
    [t('specialsFilms.facts.size'), formatBytes(file.size)],
    [t('specialsFilms.facts.added'), formatDate(file.dateAdded)],
  ]
  return (
    <span className="flex flex-col gap-1 pt-1.5">
      {file.isFilmLink && <span className="text-xs text-muted-foreground">{t('specialsFilms.facts.isFilmLink')}</span>}
      <dl className="grid grid-cols-[auto_1fr] gap-x-3 gap-y-0.5 text-xs">
        {rows
          .filter(([, value]) => value)
          .map(([label, value]) => (
            <div key={label} className="contents">
              <dt className="text-muted-foreground">{label}</dt>
              <dd className="tabular-nums">{value}</dd>
            </div>
          ))}
      </dl>
      <span className="break-all font-mono text-[11px] text-muted-foreground">{file.path}</span>
    </span>
  )
}

/** The file operations, one per line, in plain words, with where each file comes from and where it goes. */
export function Plan({ steps }: { steps: FilmFileStep[] }) {
  const { t } = useTranslation()
  return (
    <ol className="flex flex-col gap-1.5 text-xs" data-testid="specials-films-plan">
      {steps.map((step, i) => (
        <li
          key={`${step.kind}|${step.version ?? ''}|${step.from ?? ''}|${step.to ?? ''}`}
          className={cn('flex gap-2', step.kind === 'linkError' && 'text-destructive', (step.kind === 'filmFileWins' || step.kind === 'recycleFilmFile') && 'text-amber-700 dark:text-amber-300')}
          data-kind={step.kind}
        >
          <span className="w-4 shrink-0 text-right tabular-nums text-muted-foreground">{i + 1}.</span>
          <span className="flex min-w-0 flex-col gap-0.5">
            <span>{t(`specialsFilms.step.${step.kind}`, { version: step.version ?? '', note: step.note ?? '' })}</span>
            {step.from && <PathLine label={t('specialsFilms.plan.from')} path={step.from} />}
            {step.to && <PathLine label={t('specialsFilms.plan.to')} path={step.to} />}
          </span>
        </li>
      ))}
    </ol>
  )
}

function PathLine({ label, path }: { label: string; path: string }) {
  return (
    <span className="flex gap-1.5 text-[11px] text-muted-foreground">
      <span className="w-8 shrink-0">{label}</span>
      <span className="break-all font-mono">{path}</span>
    </span>
  )
}
