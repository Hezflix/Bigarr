import type { Episode, EpisodeFile } from '@/api/client'
import { seasonOptions } from '@/components/seasonOptions'

/** What is searched: an episode, a season, or the whole series. */
export type SeriesSearchScope = { kind: 'episode'; episodeId: number; label: string } | { kind: 'season'; season: number; label: string; orderSeason?: boolean } | { kind: 'series'; label: string }

/**
 * The episodes a grab can go to for a version: those with a target in that version. Specials a film owns are left out:
 * the film engine grabs them, and the grab endpoint refuses them.
 */
export function pickableEpisodes(episodes: Episode[], versionId: number): Episode[] {
  return episodes.filter((e) => !e.ownedByFilm && e.versions.some((v) => v.versionId === versionId))
}

/**
 * The episodes the grab picker starts with. The scope only decides what was searched; what a grab goes to is always the
 * user's pick, prefilled with Bigarr's match when there is one. A release mapped to no episode starts from the scope it was
 * searched from: the episode, the season's episodes (the order's season when searched there), nothing for the whole series.
 */
export function prefillEpisodeIds(release: { episodes: { id: number }[] }, scope: SeriesSearchScope, pickable: Episode[]): number[] {
  const ids = new Set(pickable.map((e) => e.id))
  if (release.episodes.length > 0) return release.episodes.map((e) => e.id).filter((id) => ids.has(id))
  if (scope.kind === 'episode') return ids.has(scope.episodeId) ? [scope.episodeId] : []
  if (scope.kind === 'season') return pickable.filter((e) => inSeason(e, scope)).map((e) => e.id)
  return []
}

/** Whether an episode is in a searched season: the order's season when searched there, else the stored season. */
const inSeason = (episode: Episode, scope: { season: number; orderSeason?: boolean }) =>
  scope.orderSeason ? !episode.notInOrder && episode.displaySeasonNumber === scope.season : episode.seasonNumber === scope.season

/**
 * What the searched scope holds on disk, per version: the size of the files covering the episode, the season's episodes
 * or the whole series. A file covering several episodes counts once. Versions with nothing on disk are left out.
 */
export function scopeSizes(files: EpisodeFile[], episodes: Episode[], scope: SeriesSearchScope): Map<number, number> {
  const inScope =
    scope.kind === 'series'
      ? null
      : new Set(scope.kind === 'episode' ? [scope.episodeId] : episodes.filter((e) => inSeason(e, scope)).map((e) => e.id))
  const sizes = new Map<number, number>()
  for (const file of files) {
    if (inScope && !file.episodeIds.some((id) => inScope.has(id))) continue
    sizes.set(file.versionId, (sizes.get(file.versionId) ?? 0) + file.size)
  }
  return sizes
}

/** The picker's seasons, in order with the specials last, each with its episodes in order. */
export function pickerSeasons(episodes: Episode[]): { season: number; episodes: Episode[] }[] {
  const seasons = seasonOptions(episodes.map((e) => e.seasonNumber))
  return seasons.map((season) => ({ season, episodes: episodes.filter((e) => e.seasonNumber === season).sort((a, b) => a.episodeNumber - b.episodeNumber) }))
}

/**
 * The episodes a plain grab goes to without asking: Bigarr's match, when the release names this show and every episode it
 * matched can go to the version. Null when the user has to pick (a release mapped to no episode, naming another show, or
 * matched to an episode the version has no target for): the grab then opens the picker.
 */
export function directGrabEpisodeIds(release: { matchesSeries: boolean; episodes: { id: number }[] }, pickable: Episode[]): number[] | null {
  if (!release.matchesSeries || release.episodes.length === 0) return null
  const ids = new Set(pickable.map((e) => e.id))
  return release.episodes.every((e) => ids.has(e.id)) ? release.episodes.map((e) => e.id) : null
}
