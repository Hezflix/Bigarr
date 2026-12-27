import type { Release, SeriesRelease } from '@/api/client'
import { releaseKey } from '@/features/search/releasePicks'
import { formatAge, formatBytes } from '@/i18n'

/** Up to this many releases, the table mounts them all: it is quick, and the browser's find-in-page reaches every row. */
export const ALL_MOUNTED = 100

const letterWidth = (letter: string) => (/[iljtfrI .,:;'|!()[\]-]/.test(letter) ? 0.5 : /[mwMW]/.test(letter) ? 1.5 : /[A-Z]/.test(letter) ? 1.2 : 1)
const asciiWidths = Array.from({ length: 128 }, (_, code) => letterWidth(String.fromCharCode(code)))

/** How wide a text is, in digits: near enough to tell which of two is the wider, without laying them out. */
export function textWidth(text: string): number {
  let width = 0
  for (let i = 0; i < text.length; i++) width += asciiWidths[text.charCodeAt(i)] ?? 1
  return width
}

/** A line of badges and texts: each takes its text, its padding and the gap to the next. */
const lineWidth = (parts: readonly (string | null | undefined | false)[]) => parts.reduce((sum, part) => (part ? sum + textWidth(part) + 3 : sum), 0)

const longest = (widths: readonly number[]) => widths.reduce((a, b) => Math.max(a, b), 0)

type AnyRelease = Release | SeriesRelease

/** What a row takes before it is mounted, in pixels: its title and badges on one line each, or one line per version. */
export const rowHeight = (release: AnyRelease) => 17 + Math.max(46, release.versions.length * 24 - 4)

/** What both searches' rows show, column by column: the texts that can set a column's width. */
const commonWidths = (release: AnyRelease) => [
  textWidth(formatAge(release.publishDate)),
  textWidth(release.title),
  textWidth(release.indexer),
  textWidth(formatBytes(release.size)),
  textWidth(`${release.seeders ?? '—'} / ${release.leechers ?? '—'}`),
  // The button to the reasons comes after the longest line.
  longest(release.versions.map((v) => textWidth(v.versionName) + (v.customFormatScore === 0 ? 0 : textWidth(` · Score ${v.customFormatScore}`)))) + (release.versions.every((v) => v.approved) ? 0 : 4),
  textWidth(release.versions.find((v) => v.versionId === release.suggestedVersionId)?.versionName ?? ''),
]

const flagsOf = (release: AnyRelease) => (release.flags === 'none' ? [] : release.flags.split(', '))
const picksOf = (release: AnyRelease) => (release.picks ?? []).map((p) => `${p.versionName} · ${p.kind}   `)

export const filmWidths = (release: Release): number[] => [
  ...commonWidths(release),
  lineWidth([...picksOf(release), release.quality, ...flagsOf(release), ...release.customFormats, release.edition, release.releaseGroup, release.languages.join(', '), release.isRepack && 'Repack']),
]

export const seriesWidths = (release: SeriesRelease): number[] => [
  ...commonWidths(release),
  lineWidth([...picksOf(release), ...flagsOf(release), release.releaseGroup, release.isRepack && 'Repack']),
  longest([textWidth(release.episodesLabel ?? ''), lineWidth([release.numbering !== 'tvdb' && release.numbering]), lineWidth([release.held && 'Held for review'])]),
  textWidth(release.quality),
  textWidth(release.languages.join(', ')),
  lineWidth(release.customFormats),
]

const measured = new WeakMap<object, readonly number[]>()

/** For each column, the index of the row with the widest text: the first one on a tie. */
export function widestRows<R extends object>(releases: readonly R[], widths: (release: R) => readonly number[]): number[] {
  const widest: { width: number; index: number }[] = []
  releases.forEach((release, index) => {
    const row = measured.get(release) ?? widths(release)
    measured.set(release, row)
    row.forEach((width, column) => {
      if (widest[column] === undefined || width > widest[column].width) widest[column] = { width, index }
    })
  })
  return [...new Set(widest.map((w) => w.index))]
}

/** The rows always mounted at the bottom: about as many as the frame shows. */
const LAST = 10

/** Each row's key. An indexer can list a release twice: two rows with one key would leave copies behind while scrolling. */
export function rowKeys(releases: readonly { indexerId: number; guid: string }[]): string[] {
  const seen = new Map<string, number>()
  return releases.map((release) => {
    const key = releaseKey(release)
    const before = seen.get(key) ?? 0
    seen.set(key, before + 1)
    return before === 0 ? key : `${key}#${before}`
  })
}

/**
 * The indexes to mount, in order: the rows near the visible part, the `kept` ones, the first (Tab enters the
 * table by it), the last ones (Shift+Tab does too; with their heights known, the bottom is where the scrollbar says), and the row in use with the one before and after, so that Tab goes on from it even after it was
 * scrolled away.
 */
export function mountedRows(near: readonly number[], count: number, kept: readonly number[], used: number): number[] {
  if (count <= ALL_MOUNTED) return Array.from({ length: count }, (_, index) => index)
  const mounted = new Set([...near, ...kept, 0, ...Array.from({ length: LAST }, (_, i) => count - 1 - i), ...(used < 0 ? [] : [used - 1, used, used + 1])])
  return [...mounted].filter((index) => index >= 0 && index < count).sort((a, b) => a - b)
}
