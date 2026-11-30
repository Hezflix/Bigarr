import type { HistoryEvent } from '@/api/client'

/**
 * A grab writes one line per episode it covers: a season pack would fill a season's history with as many identical rows.
 * The lines of one grab (same release, version and moment) fold into the first, which lists their episodes. Every other
 * event stays one row per episode: an import's path or a deletion differs from one episode to the next.
 */
export function foldGrabs(events: HistoryEvent[]): HistoryEvent[] {
  const folded: HistoryEvent[] = []
  const groups = new Map<string, { event: HistoryEvent; episodes: string[] }>()
  for (const event of events) {
    if (event.eventType !== 'grabbed') {
      folded.push(event)
      continue
    }
    const key = [event.versionName, event.sourceTitle, event.createdAt, event.data.downloadId ?? ''].join('\u0000')
    const group = groups.get(key)
    if (group) {
      if (event.data.episode) group.episodes.push(event.data.episode)
      continue
    }
    const fresh = { event: { ...event, data: { ...event.data } }, episodes: event.data.episode ? [event.data.episode] : [] }
    groups.set(key, fresh)
    folded.push(fresh.event)
  }
  for (const { event, episodes } of groups.values()) {
    if (episodes.length > 1) event.data.episode = episodeSpans(episodes)
  }
  return folded
}

/**
 * `S01E01, S01E02, S01E03, S01E05` gives `S01E01-03, S01E05`: within a season, episodes that follow each other fold into a
 * range, so a pack's grab fits on one line. A label that does not read as SxxEyy is kept as it is, after the others.
 */
export function episodeSpans(labels: readonly string[]): string {
  const pad = (n: number) => String(n).padStart(2, '0')
  const read = [...new Set(labels)].map((label) => {
    const match = /^S(\d+)E(\d+)$/i.exec(label)
    return match ? { season: Number(match[1]), episode: Number(match[2]) } : label
  })
  const parsed = read.filter((x) => typeof x !== 'string').sort((a, b) => a.season - b.season || a.episode - b.episode)
  const parts: string[] = []
  for (let i = 0; i < parsed.length; i++) {
    const start = parsed[i]
    while (i + 1 < parsed.length && parsed[i + 1].season === start.season && parsed[i + 1].episode === parsed[i].episode + 1) i++
    const end = parsed[i]
    const code = `S${pad(start.season)}E${pad(start.episode)}`
    parts.push(end === start ? code : `${code}-${pad(end.episode)}`)
  }
  return [...parts, ...read.filter((x) => typeof x === 'string')].join(', ')
}
