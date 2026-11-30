/** What a file on disk is said to be. The edition is a film's only. */
export type FileFacts = { releaseGroup: string | null; edition?: string | null; qualityId: number; languages: string[] }

/**
 * What several files share. A field left undefined differs between them: the edit keeps each file's own value unless
 * the user sets one.
 */
export type SharedFileFacts = { releaseGroup?: string | null; qualityId?: number; languages?: string[] }

/** What the edit sends. A field left out stays as each file has it; a blank text clears it. */
export type FileFactsChange = { releaseGroup?: string; edition?: string; qualityId?: number; languages?: string[] }

const sameList = (a: readonly string[], b: readonly string[]) => a.length === b.length && a.every((value, i) => value === b[i])

/** The facts every file agrees on; the others are left undefined. The order of the languages counts, as on the server. */
export function sharedFacts(files: readonly FileFacts[]): SharedFileFacts {
  const [first, ...rest] = files
  if (!first) return {}
  const group = first.releaseGroup ?? null
  return {
    releaseGroup: rest.every((f) => (f.releaseGroup ?? null) === group) ? group : undefined,
    qualityId: rest.every((f) => f.qualityId === first.qualityId) ? first.qualityId : undefined,
    languages: rest.every((f) => sameList(f.languages, first.languages)) ? first.languages : undefined,
  }
}

/**
 * Only what the user changed from what the files share: a field still on "keep" or back to the common value is left
 * out, so the server touches nothing else. A blank release group is no change where they all had none, nor where
 * they differ: there the blank box reads "keep each file's value".
 */
export function changedFacts(shared: SharedFileFacts, current: SharedFileFacts): FileFactsChange {
  const change: FileFactsChange = {}
  if (current.releaseGroup !== undefined) {
    const group = current.releaseGroup?.trim() ?? ''
    if (shared.releaseGroup === undefined ? group !== '' : group !== (shared.releaseGroup ?? '')) change.releaseGroup = group
  }
  if (current.qualityId !== undefined && current.qualityId !== shared.qualityId) change.qualityId = current.qualityId
  if (current.languages !== undefined && (shared.languages === undefined || !sameList(current.languages, shared.languages))) change.languages = current.languages
  return change
}
