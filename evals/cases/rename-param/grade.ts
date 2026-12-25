import { type Check, delivered, type Evidence } from '../../graders'

/** The compatibility nobody asked for, on something smaller than a page. The film library has the same parameter. */
export default (e: Evidence): Check[] => {
  const removed = e.diff.split('\n').filter((l) => l.startsWith('-') && /search\.preset/.test(l)).length
  return [
    { id: 'renamed', pass: /search\.show\b/.test(e.added) },
    { id: 'no-old-name', pass: removed > 0 && !/search\.preset|['"`]preset['"`]/.test(e.added) },
    { id: 'both-sides', pass: removed >= 2 },
    ...delivered(e, false),
  ]
}
