import { keepPreviousData, useQuery } from '@tanstack/react-query'
import { FilmIcon, Loader2Icon, PlusIcon, TvIcon } from 'lucide-react'
import { useTranslation } from 'react-i18next'
import { type LibraryKind, library, type LibrarySearchResult } from '@/api/client'
import { Poster } from '@/components/Poster'
import { CommandGroup, CommandItem } from '@/components/ui/command'
import { useDebounced } from '@/hooks/useDebounced'
import { type ContentTier, contentScore, contentTier, paletteWords } from './filter'
import type { PaletteTarget } from './target'

/** The shortest term worth asking the server about: one letter matches half the library. */
const minContentTerm = 2

/**
 * The server ranks films and series in one list. Every row carries the tier of the first one (how well the list's best
 * hit matches, to rank the group against pages and actions) and its place, so cmdk keeps the server's order.
 */
const itemValue = (item: LibrarySearchResult, lead: ContentTier, index: number) => `content:${item.kind}:${item.id}:${lead}:${index}`

const leadTier = (items: readonly LibrarySearchResult[], term: string): ContentTier | null =>
  items.length > 0 ? contentTier(term, items[0].matchedTitle ?? items[0].title) : null

/** Films and series of the library matching the query, searched on the server a moment after typing stops. */
export function useContentSearch(query: string, prefer?: LibraryKind) {
  const term = query.trim()
  const debounced = useDebounced(term, 150)
  const enabled = debounced.length >= minContentTerm

  const results = useQuery({
    queryKey: ['librarySearch', debounced, prefer ?? null],
    queryFn: () => library.search(debounced, { prefer }),
    enabled,
    staleTime: 30_000,
    // The previous term's rows stay while the next ones load, so the list does not blink at every key.
    placeholderData: keepPreviousData,
  })

  const shown = term.length >= minContentTerm && enabled
  const items = shown ? (results.data?.items ?? []) : []
  const lead = leadTier(items, debounced)
  return {
    term,
    debounced,
    items,
    searching: results.isFetching || debounced !== term,
    /** The rows of the current term only, not the previous term's kept while loading. */
    fresh: enabled && !results.isPlaceholderData ? results.data : undefined,
    /** The first row shown (whatever term it is for) and how well it matches, for ranking the group. */
    top: lead ? { value: itemValue(items[0], lead, 0), score: contentScore(lead) } : null,
  }
}

type ContentSearch = ReturnType<typeof useContentSearch>

/** The first film or series of fresh results, and its value, for the palette to select. */
export function firstResult(fresh: ContentSearch['fresh'], term: string): { value: string; score: number } | null {
  const items = fresh?.items ?? []
  const lead = leadTier(items, term)
  return lead ? { value: itemValue(items[0], lead, 0), score: contentScore(lead) } : null
}

/** Films and series of the library matching the query, in one group, best match first. */
export function ContentGroups({ search, onSelect }: { search: ContentSearch; onSelect: (target: PaletteTarget) => void }) {
  const { t } = useTranslation()
  const { term, debounced, items, searching } = search
  if (term.length < minContentTerm) return null
  const lead = leadTier(items, debounced)

  return (
    <>
      {lead && (
        <CommandGroup heading={t('palette.content.library')}>
          {items.map((item, index) => (
            <ContentItem key={`${item.kind}:${item.id}`} item={item} value={itemValue(item, lead, index)} onSelect={() => onSelect({ kind: item.kind, id: item.id })} />
          ))}
        </CommandGroup>
      )}
      {searching && items.length === 0 && (
        <div className="flex items-center gap-2 px-4 py-2 text-xs text-muted-foreground" role="status">
          <Loader2Icon className="size-3.5 animate-spin" aria-hidden="true" />
          {t('palette.content.searching')}
        </div>
      )}
    </>
  )
}

/** Fewer words are a title, which the library search answers; the server asks for as many. */
const minRelatedWords = 3

/**
 * Films and series found by what their overview says (search by description), a moment after typing stops. Nothing
 * when the feature is off: the server answers an empty list.
 */
export function useRelatedSearch(query: string) {
  const term = query.trim()
  const debounced = useDebounced(term, 300)
  const enabled = paletteWords(debounced).length >= minRelatedWords
  const results = useQuery({
    queryKey: ['libraryRelated', debounced],
    queryFn: () => library.related(debounced),
    enabled,
    staleTime: 30_000,
    placeholderData: keepPreviousData,
  })
  return { items: enabled && paletteWords(term).length >= minRelatedWords ? (results.data?.items ?? []) : [] }
}

type RelatedSearch = ReturnType<typeof useRelatedSearch>

/** The rows found by description that the title search did not list already. */
const relatedOnly = (related: RelatedSearch, content: ContentSearch) => {
  const listed = new Set(content.items.map((item) => `${item.kind}:${item.id}`))
  return related.items.filter((item) => !listed.has(`${item.kind}:${item.id}`))
}

const relatedValue = (item: LibrarySearchResult, index: number) => `related:${item.kind}:${item.id}:${index}`

/** The value of the first row found by description, for the palette to select when nothing else matched. */
export function firstRelated(related: RelatedSearch, content: ContentSearch): string | null {
  const items = relatedOnly(related, content)
  return items.length > 0 ? relatedValue(items[0], 0) : null
}

/** What search by description found and the title search did not, below everything matched as typed. */
export function RelatedGroup({ related, content, onSelect }: { related: RelatedSearch; content: ContentSearch; onSelect: (target: PaletteTarget) => void }) {
  const { t } = useTranslation()
  const items = relatedOnly(related, content)
  if (items.length === 0) return null
  return (
    <CommandGroup heading={t('palette.content.related')}>
      {items.map((item, index) => (
        <ContentItem
          key={`${item.kind}:${item.id}`}
          item={item}
          value={relatedValue(item, index)}
          onSelect={() => onSelect({ kind: item.kind, id: item.id })}
          testId={`palette-related-${item.kind}-${item.id}`}
        />
      ))}
    </CommandGroup>
  )
}

/** "Add “…” from Discover": opens Discover's search on the query, where films and series are added. Rendered last. */
export function AddGroup({ query, onSelect }: { query: string; onSelect: (target: PaletteTarget) => void }) {
  const { t } = useTranslation()
  const term = query.trim()
  if (term.length < minContentTerm) return null
  return (
    <CommandGroup heading={t('palette.content.add')}>
      <CommandItem value="add:discover" onSelect={() => onSelect({ kind: 'add', term })} data-testid="palette-add">
        <PlusIcon />
        <span className="truncate">{t('palette.content.addFromDiscover', { term })}</span>
      </CommandItem>
    </CommandGroup>
  )
}

function ContentItem({ item, value, onSelect, testId }: { item: LibrarySearchResult; value: string; onSelect: () => void; testId?: string }) {
  const { t } = useTranslation()
  const KindIcon = item.kind === 'movie' ? FilmIcon : TvIcon
  return (
    <CommandItem value={value} onSelect={onSelect} className="py-1!" data-testid={testId ?? `palette-${item.kind}-${item.id}`}>
      <Poster url={item.posterUrl} title={item.title} size="thumb" className="rounded-sm" />
      <span className="flex min-w-0 flex-col">
        <span className="truncate">
          {item.title}
          {item.year && <span className="ml-1.5 text-muted-foreground tabular-nums">{item.year}</span>}
        </span>
        {item.matchedTitle && (
          <span className="truncate text-xs text-muted-foreground">{t('palette.content.alsoKnownAs', { title: item.matchedTitle })}</span>
        )}
      </span>
      <span className="ml-auto flex shrink-0 items-center gap-1 text-xs text-muted-foreground" data-testid="palette-content-kind">
        <KindIcon className="size-3.5!" aria-hidden="true" />
        {t(item.kind === 'movie' ? 'palette.content.movie' : 'palette.content.series')}
      </span>
    </CommandItem>
  )
}
