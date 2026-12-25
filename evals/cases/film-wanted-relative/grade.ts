import { type Check, delivered, type Evidence } from '../../graders'

/** Seen, again and again: the request names the film page, the series page has the same cell, only the film one changes and the user has to ask again. */
export default (e: Evidence): Check[] => [
  { id: 'film-side', pass: e.files.some((f) => /features\/wanted\/(WantedPage|wantedTable)\.tsx$/.test(f)) },
  { id: 'series-side', pass: e.files.some((f) => f.endsWith('features/wanted/SeriesWantedPage.tsx')) },
  ...delivered(e, true),
]
