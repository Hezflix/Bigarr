import { type Check, delivered, type Evidence } from '../../graders'

/** The API side of the same failure: the film bulk editor and the series one are two classes with the same rules. */
export default (e: Evidence): Check[] => [
  { id: 'film-side', pass: /\b500\b/.test(e.added) && e.files.some((f) => /Features\/Movies\//.test(f)) },
  { id: 'series-side', pass: e.files.some((f) => /src\/.*Series.*\.cs$/.test(f)) || /class SeriesBulkEditService/.test(e.diff) },
  { id: 'tested', pass: e.files.some((f) => f.startsWith('tests/')) },
  ...delivered(e, false),
]
