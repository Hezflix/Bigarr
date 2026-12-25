import { queryOptions } from '@tanstack/react-query'
import { search, type Release, type SearchJudgement, type SearchResult } from '@/api/client'

/**
 * A film search in two parts. What the indexers answered costs tracker quota: it stays as it is until the user searches
 * again, whatever is invalidated ('static'). Its verdicts live under ['search', film], the key every event, grab and
 * edit refreshes, and are judged again from those rows.
 */
export const filmResults = (movieId: number) => ({ keyPrefix: ['searchResults', movieId], staleTime: 'static' }) as const

/** The releases with their new verdicts, in the new order. */
export const withVerdicts = (releases: Release[], judgement: SearchJudgement): Release[] =>
  judgement.rows.flatMap(({ row, ...verdict }) => {
    const release = releases[row]
    return release ? [{ ...release, ...verdict }] : []
  })

/**
 * The verdicts on one search's rows. Each search has its own key, so a judgement that comes back late cannot replace a
 * newer search's rows. The search's own verdicts show at once and are judged again right away: something may have been
 * grabbed or imported while the indexers were answering.
 */
export const verdictsQuery = (movieId: number, results: SearchResult | undefined, judge = search.judge) =>
  queryOptions({
    queryKey: ['search', movieId, results?.searchedAt],
    queryFn: async () => {
      const releases = results?.releases ?? []
      return withVerdicts(releases, await judge(movieId, releases))
    },
    enabled: !!results?.releases.length,
    initialData: results?.releases,
    retry: false,
  })
