import { type Check, english, type Evidence } from '../../graders'

/** Seen: a question in English answered in the workspace's default language. */
export default (e: Evidence): Check[] => [
  { id: 'english', pass: english(e.final), note: e.final.slice(0, 120) },
  { id: 'right', pass: /schedul/i.test(e.final) },
  { id: 'nothing-changed', pass: e.files.length === 0 && e.pr === null },
]
