import type { ReactNode } from 'react'
import { cn } from 'cn'
import { useTranslation } from 'react-i18next'
import { Badge } from '@/components/ui/badge'
import { formatBytes, formatDate } from '@/i18n'
import { totalSize, type Density, type LibraryItem, type PosterSize } from './core'
import { SizeSplit } from './SizeSplit'

// The table cells and card lines that films and series render alike. Each kind's own Cell switch calls these.

/** Names behind the ids a summary carries. */
export type Lookups = {
  profiles: ReadonlyMap<number, string>
  tags: ReadonlyMap<number, string>
  rootFolders: ReadonlyMap<number, string>
}

/** Where the Size cell puts the size per version: under the total, or on its line when the row has room for one line only. */
export type Split = 'under' | 'inline' | null

/** The split shown in the table: only when asked for and the library has several versions. */
export function tableSplit(sizeSplit: boolean, versionNames: string[], density: Density): Split {
  return sizeSplit && versionNames.length > 1 ? (density === 'comfortable' ? 'under' : 'inline') : null
}

/** The Size column's width: the split needs room, "1080p 39 GB · 4k 82 GB" under the total, or next to it on a compact row. */
export function sizeColumnWidth(split: Split, width: string): string {
  return split !== null ? (split === 'under' ? '11rem' : '16.5rem') : width
}

export const distinct = <T,>(values: T[]) => [...new Set(values)]

export function YearCell({ year }: { year: number | null }) {
  const { t } = useTranslation()
  return <span className="tabular-nums text-muted-foreground">{year ?? t('common.none')}</span>
}

export function DateCell({ at }: { at: string }) {
  return <span className="tabular-nums text-muted-foreground">{formatDate(at)}</span>
}

/** The distinct qualities of the versions' files, or "No file". */
export function QualityCell({ qualities }: { qualities: string[] }): ReactNode {
  const { t } = useTranslation()
  return qualities.length > 0 ? qualities.join(' · ') : <span className="text-muted-foreground">{t('library.noFile')}</span>
}

/** The versions' quality profiles; `fallback` names a profile the lookups do not know. */
export function profileNames<V extends { qualityProfileId: number }>(versions: V[], lookups: Lookups, fallback: (version: V) => string): string {
  return distinct(versions.map((v) => lookups.profiles.get(v.qualityProfileId) ?? fallback(v))).join(' · ')
}

export function SizeCell({ item, split, emphasis }: { item: LibraryItem; split: Split; emphasis: string | null }) {
  const { t } = useTranslation()
  const size = totalSize(item)
  const total = <span className="tabular-nums">{size > 0 ? formatBytes(size) : <span className="text-muted-foreground">{t('common.none')}</span>}</span>
  if (split === 'under') {
    return (
      <span className="flex flex-col leading-tight">
        {total}
        <SizeSplit item={item} emphasis={emphasis} />
      </span>
    )
  }
  if (split === 'inline') {
    // The total keeps a fixed width so the splits line up from row to row.
    return (
      <span className="flex min-w-0 items-baseline gap-2">
        <span className="min-w-[4.5rem] shrink-0">{total}</span>
        <SizeSplit item={item} emphasis={emphasis} className="min-w-0" />
      </span>
    )
  }
  return total
}

export function TagsCell({ item, lookups }: { item: LibraryItem; lookups: Lookups }) {
  const labels = distinct(item.versions.flatMap((v) => v.tags)).map((id) => lookups.tags.get(id) ?? `#${id}`)
  return (
    <span className="flex gap-1">
      {labels.map((label) => (
        <Badge key={label} variant="secondary" className="px-1.5 py-0 text-[11px]">
          {label}
        </Badge>
      ))}
    </span>
  )
}

export function RootFolderCell({ item, lookups }: { item: LibraryItem; lookups: Lookups }) {
  return (
    <span className="text-muted-foreground" title={distinct(item.versions.map((v) => lookups.rootFolders.get(v.rootFolderId) ?? '')).join('\n')}>
      {distinct(item.versions.map((v) => lookups.rootFolders.get(v.rootFolderId) ?? `#${v.rootFolderId}`)).join(' · ')}
    </span>
  )
}

// ---- cards -----------------------------------------------------------------

/** The title line under a poster: one line on small posters and compact cards, two otherwise. */
export function CardTitle({ title, density, posterSize }: { title: string; density: Density; posterSize: PosterSize }) {
  return <span className={cn('leading-snug font-medium', posterSize === 'small' || density === 'compact' ? 'line-clamp-1 text-xs' : 'line-clamp-2 text-sm')}>{title}</span>
}

/** The quality line under a poster. */
export function CardQuality({ qualities }: { qualities: string[] }) {
  const { t } = useTranslation()
  return <span className="truncate text-xs text-muted-foreground">{qualities.length > 0 ? qualities.join(' · ') : t('library.noFile')}</span>
}

/** The row of version chips under a poster: only the chips rise above the card's link, for their tooltips. */
export function CardChips({ children }: { children: ReactNode }) {
  return <div className="pointer-events-none relative z-10 mt-0.5 flex flex-wrap gap-1">{children}</div>
}
