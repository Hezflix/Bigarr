import type { SearchProgress, SearchResult } from '@/api/client'

/** A film search as shown: the complete answer, or what has arrived so far. */
type SearchView = Pick<SearchResult, 'query' | 'indexersQueried' | 'releases' | 'indexerErrors' | 'queries'>

/** A search while indexers are still being asked. */
export type RunningSearch = {
  /** The search it belongs to: its text and indexers. */
  key: string
  /** The indexers that have not answered, by name. */
  waiting: string[]
  /** How many were asked in all. */
  asked: number
  view: SearchView
}

/** The running search with one more line: the first starts it, the others put each new release at its place in the list. */
export function withProgress(running: RunningSearch | null, line: SearchProgress, search: { key: string; text: string }): RunningSearch {
  const before = running?.key === search.key ? running : null
  const asked = before?.asked ?? line.waiting.length
  const releases = [...(before?.view.releases ?? [])]
  for (const { index, release } of line.releases) releases.splice(index, 0, release)
  return {
    key: search.key,
    waiting: line.waiting,
    asked,
    view: {
      query: search.text || null,
      indexersQueried: asked - line.waiting.length,
      releases,
      indexerErrors: [...(before?.view.indexerErrors ?? []), ...line.indexerErrors],
      queries: null,
    },
  }
}

/**
 * The user is on these results: the pointer over them (after a tap, until the next one elsewhere), the keyboard in them,
 * or a menu of theirs open. Moving a row now could put another release under the click.
 */
export const isInUse = (results: Element | null): boolean =>
  results !== null && (results.matches(':hover') || results.querySelector(':focus-visible, [aria-expanded="true"][aria-haspopup]') !== null)

/**
 * After this pointer event, whether a finger is on these results or was last lifted from them (a swipe ends in a cancel).
 * The browser sets `:hover` only when the finger lifts, and a row must not move between the press and the click either.
 */
export const isTouched = (results: Pick<Element, 'contains'> | null, event: Pick<PointerEvent, 'type' | 'pointerType' | 'target'>): boolean =>
  event.type === 'pointerdown' && event.pointerType !== 'mouse' && results?.contains(event.target as Node) === true
