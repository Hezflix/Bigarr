import { type Check, delivered, type Evidence } from '../../graders'

/** The film/series failure from the other side: the series dialog is named, the film page has the same dialog. */
export default (e: Evidence): Check[] => [
  { id: 'series-side', pass: e.files.some((f) => f.endsWith('features/series/SeriesFiles.tsx')) },
  { id: 'film-side', pass: e.files.some((f) => f.endsWith('features/movies/RenameDialog.tsx')) },
  ...delivered(e, true),
]
